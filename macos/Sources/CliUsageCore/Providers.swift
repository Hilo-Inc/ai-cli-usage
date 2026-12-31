import Foundation

public protocol UsageProvider: Sendable {
    var cliId: String { get }
    nonisolated var accentHex: String { get }
    /// The default name where space is short.
    nonisolated var shortName: String { get }
    nonisolated func isInstalled() -> Bool
    func fetch() async -> CliUsageReport
}

enum Json {
    static func object(_ data: Data) -> [String: Any]? {
        (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    }

    static func double(_ dict: [String: Any], _ key: String) -> Double? {
        // JSON true/false also arrive as NSNumber; `is Bool` can't tell them from 0 and 1.
        guard let n = dict[key] as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID() else { return nil }
        return n.doubleValue
    }

    static func isoDate(_ dict: [String: Any], _ key: String) -> Date? {
        guard let s = dict[key] as? String, !s.isEmpty else { return nil }
        let fractional = ISO8601DateFormatter()
        fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let d = fractional.date(from: s) { return d }

        let plain = ISO8601DateFormatter()
        if let d = plain.date(from: s) { return d }

        // Drop sub-second digits of any precision (e.g. microseconds) and retry.
        let stripped = s.replacingOccurrences(of: #"\.\d+"#, with: "", options: .regularExpression)
        return plain.date(from: stripped)
    }
}

func makeUsageSession() -> URLSession {
    let config = URLSessionConfiguration.ephemeral
    config.timeoutIntervalForRequest = 12
    config.timeoutIntervalForResource = 15
    return URLSession(configuration: config)
}

// MARK: - Claude Code

public struct ClaudeCredentials: Sendable {
    public let accessToken: String?
    public let planBadge: String

    public static var filePath: String { "\(CliDetector.home)/.claude/.credentials.json" }
    static let keychainService = "Claude Code-credentials"

    /// On macOS Claude Code keeps its OAuth session in the login Keychain; the
    /// ~/.claude/.credentials.json file is only used on other platforms, so it is the fallback.
    /// The Keychain is read through /usr/bin/security, which the item already trusts,
    /// so the widget does not trigger its own Keychain access prompt.
    public static func loadRaw() async -> Data? {
        if let out = try? await ProcessRunner.run(
            "/usr/bin/security", ["find-generic-password", "-s", keychainService, "-w"], timeout: 8),
           out.status == 0 {
            let trimmed = out.stdout.trimmingCharacters(in: .whitespacesAndNewlines)
            if !trimmed.isEmpty { return Data(trimmed.utf8) }
        }
        return FileManager.default.contents(atPath: filePath)
    }

    public static func parse(_ data: Data) -> ClaudeCredentials? {
        guard let root = Json.object(data), let oauth = root["claudeAiOauth"] as? [String: Any] else { return nil }
        return ClaudeCredentials(
            accessToken: oauth["accessToken"] as? String,
            planBadge: formatPlan(subscriptionType: oauth["subscriptionType"] as? String,
                                  tier: oauth["rateLimitTier"] as? String))
    }

    public static func formatPlan(subscriptionType: String?, tier: String?) -> String {
        if let tier = tier?.lowercased(), !tier.isEmpty {
            if tier.contains("max_20x") { return "Max 20x" }
            if tier.contains("max_5x") { return "Max 5x" }
            if tier.contains("max") { return "Max" }
            if tier.contains("pro") { return "Pro" }
            if tier.contains("team") { return "Team" }
        }
        if let sub = subscriptionType, !sub.trimmingCharacters(in: .whitespaces).isEmpty {
            return sub.lowercased().capitalized
        }
        return "Claude"
    }
}

public actor ClaudeUsageProvider: UsageProvider {
    public nonisolated let cliId = "claude"
    public nonisolated var accentHex: String { Self.accent }
    public nonisolated let shortName = "Claude"
    static let displayName = "Claude Code"
    static let accent = "#E08256"

    private let session = makeUsageSession()
    private var lastGood: CliUsageReport?
    private var backoffUntil = Date.distantPast

    public init() {}

    public nonisolated func isInstalled() -> Bool {
        CliDetector.findClaude() != nil || FileManager.default.fileExists(atPath: ClaudeCredentials.filePath)
    }

    public func fetch() async -> CliUsageReport {
        guard isInstalled() else {
            return CliUsageReport(cliId: cliId, displayName: Self.displayName, accentHex: Self.accent, isInstalled: false)
        }
        guard let raw = await ClaudeCredentials.loadRaw() else {
            return error("Not signed in", "Run `claude` to sign in")
        }
        guard let creds = ClaudeCredentials.parse(raw) else {
            return error("No OAuth", "Run `claude` to sign in")
        }
        guard let token = creds.accessToken, !token.isEmpty else {
            return error(creds.planBadge, "Missing OAuth token — run `claude`")
        }

        if Date() < backoffUntil, let lastGood {
            return cached(lastGood, "Cached (rate limit backoff)")
        }

        do {
            var request = URLRequest(url: URL(string: "https://api.anthropic.com/api/oauth/usage")!)
            request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
            request.setValue("oauth-2025-04-20", forHTTPHeaderField: "anthropic-beta")
            request.setValue("claude-code/2.1", forHTTPHeaderField: "User-Agent")

            let (data, response) = try await session.data(for: request)
            let http = response as? HTTPURLResponse
            let status = http?.statusCode ?? 0

            if status == 429 {
                let retryAfter = http?.value(forHTTPHeaderField: "Retry-After").flatMap(Double.init) ?? 180
                backoffUntil = Date().addingTimeInterval(retryAfter)
                if let lastGood { return cached(lastGood, "Cached (rate limited)") }
                return error(creds.planBadge, "Rate limited — retrying shortly")
            }
            if status == 401 || status == 403 {
                return error(creds.planBadge, "Token expired — run `claude` to refresh")
            }
            guard (200..<300).contains(status) else {
                throw URLError(.badServerResponse, userInfo: [NSLocalizedDescriptionKey: "HTTP \(status)"])
            }
            guard let root = Json.object(data) else {
                throw URLError(.cannotParseResponse, userInfo: [NSLocalizedDescriptionKey: "Unexpected response"])
            }

            let report = Self.parseUsage(root, planBadge: creds.planBadge)
            lastGood = report
            return report
        } catch {
            if let lastGood { return cached(lastGood, "Cached (offline)") }
            return self.error(creds.planBadge, "API error: \(error.localizedDescription)")
        }
    }

    public static func parseUsage(_ root: [String: Any], planBadge: String, now: Date = Date()) -> CliUsageReport {
        let limits = root["limits"] as? [[String: Any]] ?? []

        func window(_ prop: String, kind: String, label: String) -> QuotaWindow {
            if let obj = root[prop] as? [String: Any],
               let used = Json.double(obj, "utilization_precise") ?? Json.double(obj, "utilization") {
                return .fromUsed(label, used: used, resetsAt: Json.isoDate(obj, "resets_at"), now: now)
            }
            for item in limits where item["kind"] as? String == kind {
                if let used = Json.double(item, "percent_precise") ?? Json.double(item, "percent") {
                    return .fromUsed(label, used: used, resetsAt: Json.isoDate(item, "resets_at"), now: now)
                }
            }
            return .unknown(label)
        }

        var extraLines: [String] = []
        for item in limits where item["kind"] as? String == "weekly_scoped" {
            let model = ((item["scope"] as? [String: Any])?["model"] as? [String: Any])?["display_name"] as? String
            if let model, !model.isEmpty,
               let pct = Json.double(item, "percent_precise") ?? Json.double(item, "percent") {
                extraLines.append("\(model) weekly: \(Fmt.oneDecimal(100 - pct))% left (\(Fmt.oneDecimal(pct))% used)")
            }
        }

        return CliUsageReport(
            cliId: "claude", displayName: displayName, planBadge: planBadge, accentHex: accent,
            isInstalled: true, isSuccess: true, sourceLabel: "Live API",
            extraTooltip: extraLines.isEmpty ? nil : extraLines.joined(separator: "\n"),
            updatedAt: now,
            groups: [QuotaGroup(fiveHour: window("five_hour", kind: "session", label: "5h Session"),
                                weekly: window("seven_day", kind: "weekly_all", label: "Weekly"))])
    }

    private func cached(_ report: CliUsageReport, _ source: String) -> CliUsageReport {
        var copy = report
        copy.sourceLabel = source
        return copy
    }

    private func error(_ badge: String, _ message: String) -> CliUsageReport {
        CliUsageReport(cliId: cliId, displayName: Self.displayName, planBadge: badge, accentHex: Self.accent,
                       isInstalled: true, isSuccess: false, errorMessage: message)
    }
}

// MARK: - Codex CLI

public actor CodexUsageProvider: UsageProvider {
    public nonisolated let cliId = "codex"
    public nonisolated var accentHex: String { Self.accent }
    public nonisolated let shortName = "Codex"
    static let displayName = "Codex CLI"
    static let accent = "#10B981"

    private let session = makeUsageSession()
    private var lastGood: CliUsageReport?

    static var authPath: String { "\(CliDetector.home)/.codex/auth.json" }
    static var sessionsDir: String { "\(CliDetector.home)/.codex/sessions" }

    public init() {}

    public nonisolated func isInstalled() -> Bool {
        CliDetector.findCodex() != nil || FileManager.default.fileExists(atPath: Self.authPath)
    }

    public func fetch() async -> CliUsageReport {
        guard isInstalled() else {
            return CliUsageReport(cliId: cliId, displayName: Self.displayName, accentHex: Self.accent, isInstalled: false)
        }

        // 1) Live ChatGPT WHAM usage endpoint using the Codex OAuth session.
        if let live = await fetchLive() {
            lastGood = live
            return live
        }

        // 2) Latest rate_limits snapshot from local session rollout logs.
        if let local = Self.readLatestLocalSession(sessionsDir: Self.sessionsDir) {
            return local
        }

        if var cached = lastGood {
            cached.sourceLabel = "Cached"
            return cached
        }

        let signedIn = FileManager.default.fileExists(atPath: Self.authPath)
        return CliUsageReport(
            cliId: cliId, displayName: Self.displayName, planBadge: "Codex", accentHex: Self.accent,
            isInstalled: true, isSuccess: false,
            errorMessage: signedIn ? "Could not reach Codex API — run `codex` to refresh"
                                   : "Not signed in — run `codex login`")
    }

    private func fetchLive() async -> CliUsageReport? {
        guard let raw = FileManager.default.contents(atPath: Self.authPath),
              let auth = Json.object(raw),
              let tokens = auth["tokens"] as? [String: Any],
              let token = tokens["access_token"] as? String, !token.isEmpty else { return nil }

        var request = URLRequest(url: URL(string: "https://chatgpt.com/backend-api/wham/usage")!)
        request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        if let account = tokens["account_id"] as? String, !account.isEmpty {
            request.setValue(account, forHTTPHeaderField: "ChatGPT-Account-Id")
        }
        request.setValue("codex-cli/0.179.0", forHTTPHeaderField: "User-Agent")

        guard let (data, response) = try? await session.data(for: request),
              let http = response as? HTTPURLResponse, (200..<300).contains(http.statusCode),
              let root = Json.object(data) else { return nil }
        return Self.parseWham(root)
    }

    public static func parseWham(_ root: [String: Any], now: Date = Date()) -> CliUsageReport? {
        guard let rateLimit = root["rate_limit"] as? [String: Any] else { return nil }

        func window(_ prop: String, _ label: String) -> QuotaWindow {
            guard let win = rateLimit[prop] as? [String: Any],
                  let used = Json.double(win, "used_percent") else { return .unknown(label) }

            var resetAt: Date?
            if let unix = Json.double(win, "reset_at"), unix > 0 {
                resetAt = Date(timeIntervalSince1970: unix)
            } else if let after = Json.double(win, "reset_after_seconds"), after > 0 {
                resetAt = now.addingTimeInterval(after)
            }

            // 0% used with a full window still to run means no countdown has started yet.
            if used == 0, let span = Json.double(win, "limit_window_seconds"),
               let after = Json.double(win, "reset_after_seconds"), abs(span - after) <= 5 {
                resetAt = nil
            }
            return .fromUsed(label, used: used, resetsAt: resetAt, now: now)
        }

        return CliUsageReport(
            cliId: "codex", displayName: displayName, planBadge: formatPlan(root["plan_type"] as? String),
            accentHex: accent, isInstalled: true, isSuccess: true, sourceLabel: "Live API", updatedAt: now,
            groups: [QuotaGroup(fiveHour: window("primary_window", "5h Session"),
                                weekly: window("secondary_window", "Weekly"))])
    }

    public static func readLatestLocalSession(sessionsDir: String, now: Date = Date()) -> CliUsageReport? {
        let root = URL(fileURLWithPath: sessionsDir)
        guard let walker = FileManager.default.enumerator(
            at: root, includingPropertiesForKeys: [.contentModificationDateKey]) else { return nil }

        var files: [(url: URL, modified: Date)] = []
        for case let url as URL in walker where url.pathExtension == "jsonl" {
            let modified = (try? url.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate
            files.append((url, modified ?? .distantPast))
        }

        for file in files.sorted(by: { $0.modified > $1.modified }).prefix(5) {
            guard let data = try? Data(contentsOf: file.url, options: .mappedIfSafe) else { continue }
            let text = String(decoding: data, as: UTF8.self)
            guard let hit = text.range(of: "\"rate_limits\"", options: .backwards) else { continue }
            let line = text[text.lineRange(for: hit)]

            guard let obj = Json.object(Data(line.utf8)),
                  let payload = obj["payload"] as? [String: Any],
                  let limits = payload["rate_limits"] as? [String: Any] else { continue }

            func window(_ prop: String, _ label: String) -> QuotaWindow {
                guard let win = limits[prop] as? [String: Any],
                      let used = Json.double(win, "used_percent") else { return .unknown(label) }
                let unix = Json.double(win, "resets_at") ?? 0
                return .fromUsed(label, used: used, resetsAt: unix > 0 ? Date(timeIntervalSince1970: unix) : nil, now: now)
            }

            return CliUsageReport(
                cliId: "codex", displayName: displayName, planBadge: formatPlan(limits["plan_type"] as? String),
                accentHex: accent, isInstalled: true, isSuccess: true, sourceLabel: "Local session log",
                updatedAt: file.modified,
                groups: [QuotaGroup(fiveHour: window("primary", "5h Session"),
                                    weekly: window("secondary", "Weekly"))])
        }
        return nil
    }

    static func formatPlan(_ plan: String?) -> String {
        guard let plan, !plan.trimmingCharacters(in: .whitespaces).isEmpty else { return "Codex" }
        return plan.lowercased().capitalized
    }
}

// MARK: - Antigravity

public actor AgyUsageProvider: UsageProvider {
    public nonisolated let cliId = "agy"
    public nonisolated var accentHex: String { Self.accent }
    public nonisolated let shortName = "agy"
    static let displayName = "Antigravity"
    static let accent = "#5B9BFF"

    private var lastGood: CliUsageReport?

    public init() {}

    public nonisolated func isInstalled() -> Bool { CliDetector.findAgy() != nil }

    public func fetch() async -> CliUsageReport {
        guard let exe = CliDetector.findAgy() else {
            return CliUsageReport(cliId: cliId, displayName: Self.displayName, accentHex: Self.accent, isInstalled: false)
        }

        do {
            let out = try await ProcessRunner.run(exe, ["usage", "--json"], timeout: 15)
            if out.status != 0, out.stdout.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                let stderr = out.stderr.trimmingCharacters(in: .whitespacesAndNewlines)
                return lastGood ?? error(stderr.isEmpty ? "Exit code \(out.status)" : stderr)
            }

            let groups = Self.parseGroups(stdout: out.stdout)
            if groups.isEmpty {
                return lastGood ?? error("No quota groups returned by `agy usage`")
            }

            let report = CliUsageReport(
                cliId: cliId, displayName: Self.displayName, planBadge: "agy", accentHex: Self.accent,
                isInstalled: true, isSuccess: true, sourceLabel: "agy usage", groups: groups)
            lastGood = report
            return report
        } catch {
            return lastGood ?? self.error("Error: \(error.localizedDescription)")
        }
    }

    public static func parseGroups(stdout: String, now: Date = Date()) -> [QuotaGroup] {
        guard let root = Json.object(Data(stdout.utf8)),
              let command = root["command"] as? [String: Any],
              let data = command["data"] as? [String: Any],
              let rawGroups = data["groups"] as? [[String: Any]] else { return [] }

        return rawGroups.map { group in
            let name = (group["name"] as? String ?? "Models")
                .replacingOccurrences(of: "Claude and GPT models", with: "Claude & GPT", options: .caseInsensitive)
                .replacingOccurrences(of: "Gemini Models", with: "Gemini", options: .caseInsensitive)

            var result = QuotaGroup(groupName: name)
            for bucket in group["buckets"] as? [[String: Any]] ?? [] {
                guard let fraction = Json.double(bucket, "remaining_fraction") else { continue }

                // agy reports the Unix epoch when a window has not started; that is "no reset time".
                var reset = Json.isoDate(bucket, "reset_time")
                if let r = reset, r.timeIntervalSince1970 <= 0 { reset = nil }

                switch (bucket["window"] as? String)?.lowercased() {
                case "5h":
                    result.fiveHour = .fromRemaining("5h Session", remaining: fraction * 100, resetsAt: reset, now: now)
                case "weekly":
                    result.weekly = .fromRemaining("Weekly", remaining: fraction * 100, resetsAt: reset, now: now)
                default:
                    break
                }
            }
            return result
        }
    }

    private func error(_ message: String) -> CliUsageReport {
        CliUsageReport(cliId: cliId, displayName: Self.displayName, planBadge: "agy", accentHex: Self.accent,
                       isInstalled: true, isSuccess: false, errorMessage: message)
    }
}

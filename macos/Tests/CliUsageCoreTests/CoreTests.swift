import XCTest
@testable import CliUsageCore

final class CoreTests: XCTestCase {
    private let now = Date(timeIntervalSince1970: 1_800_000_000)

    private func json(_ text: String) -> [String: Any] {
        (try! JSONSerialization.jsonObject(with: Data(text.utf8))) as! [String: Any]
    }

    func testCountdownFormatting() {
        func countdown(_ seconds: TimeInterval) -> String {
            QuotaWindow.fromUsed("x", used: 40, resetsAt: now.addingTimeInterval(seconds), now: now).resetCountdown(now: now)
        }
        XCTAssertEqual(countdown(4 * 86400 + 20 * 3600 + 120), "4d 20h")
        XCTAssertEqual(countdown(2 * 86400 + 60), "2d")
        XCTAssertEqual(countdown(3 * 3600 + 5 * 60), "3h 5m")
        XCTAssertEqual(countdown(3600), "1h")
        XCTAssertEqual(countdown(61), "2m")
        XCTAssertEqual(countdown(10), "1m")
        XCTAssertEqual(QuotaWindow.unknown("x").resetCountdown(now: now), "—")
        XCTAssertEqual(QuotaWindow.fromUsed("x", used: 0, resetsAt: nil, now: now).resetCountdown(now: now), "Full")
        XCTAssertEqual(QuotaWindow.fromUsed("x", used: 30, resetsAt: nil, now: now).resetCountdown(now: now), "—")
    }

    func testExpiredWindowRollsOver() {
        let past = now.addingTimeInterval(-60)
        XCTAssertEqual(QuotaWindow.fromUsed("x", used: 80, resetsAt: past, now: now).remainingPercent, 100)
        XCTAssertEqual(QuotaWindow.fromRemaining("x", remaining: 12, resetsAt: past, now: now).remainingPercent, 100)
        XCTAssertEqual(QuotaWindow.fromUsed("x", used: 250, resetsAt: nil, now: now).remainingPercent, 0)
    }

    func testResetLocalTime() {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "UTC")!
        let noon = calendar.date(from: DateComponents(year: 2027, month: 1, day: 4, hour: 12))!
        func text(_ offset: TimeInterval) -> String {
            QuotaWindow.fromUsed("x", used: 10, resetsAt: noon.addingTimeInterval(offset), now: noon)
                .resetLocalTime(now: noon, calendar: calendar)
        }
        XCTAssertEqual(text(3 * 3600 + 45 * 60), "Resets today at 3:45 PM")
        XCTAssertEqual(text(20 * 3600), "Resets tomorrow at 8:00 AM")
        XCTAssertEqual(text(3 * 86400), "Resets Thu, Jan 7 at 12:00 PM")
    }

    func testClaudeUsageDirectWindows() {
        let root = json("""
        {"five_hour": {"utilization": 23.0, "resets_at": "2027-01-15T12:30:00.123456+00:00"},
         "seven_day": {"utilization_precise": 61.25, "utilization": 61, "resets_at": "2027-01-18T08:00:00Z"}}
        """)
        let report = ClaudeUsageProvider.parseUsage(root, planBadge: "Max 5x", now: now)
        XCTAssertTrue(report.isSuccess)
        XCTAssertEqual(report.planBadge, "Max 5x")
        XCTAssertEqual(report.groups.count, 1)
        XCTAssertEqual(report.groups[0].fiveHour.remainingPercent, 77)
        XCTAssertNotNil(report.groups[0].fiveHour.resetsAt, "microsecond timestamps must parse")
        XCTAssertEqual(report.groups[0].weekly.usedPercent, 61.25)
    }

    func testClaudeUsageLimitsFallbackAndScopedTooltip() {
        let root = json("""
        {"limits": [
          {"kind": "session", "percent": 10, "resets_at": "2027-01-15T12:30:00Z"},
          {"kind": "weekly_all", "percent_precise": 42.5},
          {"kind": "weekly_scoped", "percent": 30, "scope": {"model": {"display_name": "Opus"}}}
        ]}
        """)
        let report = ClaudeUsageProvider.parseUsage(root, planBadge: "Pro", now: now)
        XCTAssertEqual(report.groups[0].fiveHour.remainingPercent, 90)
        XCTAssertEqual(report.groups[0].weekly.remainingPercent, 57.5)
        XCTAssertEqual(report.extraTooltip, "Opus weekly: 70% left (30% used)")
    }

    func testClaudeUsageMissingDataIsUnknown() {
        let report = ClaudeUsageProvider.parseUsage([:], planBadge: "Pro", now: now)
        XCTAssertFalse(report.groups[0].fiveHour.isKnown)
        XCTAssertFalse(report.groups[0].weekly.isKnown)
    }

    func testClaudeCredentialsAndPlan() {
        let creds = ClaudeCredentials.parse(Data("""
        {"claudeAiOauth": {"accessToken": "tok", "subscriptionType": "max", "rateLimitTier": "default_claude_max_20x"}}
        """.utf8))
        XCTAssertEqual(creds?.accessToken, "tok")
        XCTAssertEqual(creds?.planBadge, "Max 20x")
        XCTAssertNil(ClaudeCredentials.parse(Data("{}".utf8)))
        XCTAssertEqual(ClaudeCredentials.formatPlan(subscriptionType: "enterprise", tier: nil), "Enterprise")
        XCTAssertEqual(ClaudeCredentials.formatPlan(subscriptionType: nil, tier: nil), "Claude")
    }

    func testCodexWham() {
        let resetAt = Int(now.timeIntervalSince1970) + 7200
        let root = json("""
        {"plan_type": "plus", "rate_limit": {
          "primary_window": {"used_percent": 35, "reset_at": \(resetAt), "limit_window_seconds": 18000, "reset_after_seconds": 7200},
          "secondary_window": {"used_percent": 0, "limit_window_seconds": 604800, "reset_after_seconds": 604800}}}
        """)
        let report = CodexUsageProvider.parseWham(root, now: now)
        XCTAssertEqual(report?.planBadge, "Plus")
        XCTAssertEqual(report?.groups[0].fiveHour.remainingPercent, 65)
        XCTAssertEqual(report?.groups[0].fiveHour.resetCountdown(now: now), "2h")
        XCTAssertNil(report?.groups[0].weekly.resetsAt, "an untouched full window has no countdown")
        XCTAssertEqual(report?.groups[0].weekly.resetCountdown(now: now), "Full")
        XCTAssertNil(CodexUsageProvider.parseWham(["plan_type": "plus"], now: now))
    }

    func testCodexLocalSessionLog() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("codex-test-\(UUID().uuidString)")
        let nested = dir.appendingPathComponent("2027/01/04")
        try FileManager.default.createDirectory(at: nested, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }

        let resetAt = Int(now.timeIntervalSince1970) + 600
        let log = """
        {"type":"event","payload":{"rate_limits":{"plan_type":"pro","primary":{"used_percent":5},"secondary":{"used_percent":1}}}}
        {"type":"event","payload":{"text":"hello"}}
        {"type":"event","payload":{"rate_limits":{"plan_type":"pro","primary":{"used_percent":50,"resets_at":\(resetAt)},"secondary":{"used_percent":20}}}}
        {"type":"event","payload":{"text":"bye"}}

        """
        try log.write(to: nested.appendingPathComponent("rollout.jsonl"), atomically: true, encoding: .utf8)

        let report = CodexUsageProvider.readLatestLocalSession(sessionsDir: dir.path, now: now)
        XCTAssertEqual(report?.sourceLabel, "Local session log")
        XCTAssertEqual(report?.planBadge, "Pro")
        XCTAssertEqual(report?.groups[0].fiveHour.remainingPercent, 50, "the last snapshot in the file wins")
        XCTAssertEqual(report?.groups[0].weekly.remainingPercent, 80)
        XCTAssertNil(CodexUsageProvider.readLatestLocalSession(sessionsDir: dir.path + "-missing", now: now))
    }

    func testAgyGroups() {
        let stdout = """
        {"status":"SUCCESS","command":{"name":"usage","data":{"groups":[
          {"name":"Gemini Models","buckets":[
            {"id":"gemini-weekly","window":"weekly","remaining_fraction":0.8918946385383606,"reset_time":"2030-01-04T12:16:18Z"},
            {"id":"gemini-5h","window":"5h","remaining_fraction":1,"reset_time":"2030-01-01T20:56:06Z"}]},
          {"name":"Claude and GPT models","buckets":[
            {"id":"3p-weekly","window":"weekly","remaining_fraction":1,"reset_time":"1970-01-01T00:00:00Z"},
            {"id":"3p-5h","window":"5h","remaining_fraction":1,"reset_time":"1970-01-01T00:00:00Z"}]}]}}}
        """
        let groups = AgyUsageProvider.parseGroups(stdout: stdout, now: now)
        XCTAssertEqual(groups.map(\.groupName), ["Gemini", "Claude & GPT"])
        XCTAssertEqual(groups[0].weekly.remainingPercent, 89.18946385383606, accuracy: 0.0001)
        XCTAssertEqual(groups[0].fiveHour.remainingPercent, 100)
        XCTAssertNil(groups[1].weekly.resetsAt, "epoch reset time means the window has not started")
        XCTAssertEqual(groups[1].weekly.resetCountdown(now: now), "Full")
        XCTAssertTrue(AgyUsageProvider.parseGroups(stdout: "not json", now: now).isEmpty)
    }

    func testSettingsRoundTripUsesWindowsSchema() throws {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("settings-\(UUID().uuidString).json")
        defer { try? FileManager.default.removeItem(at: url) }

        var settings = WidgetSettings()
        settings.left = 120
        settings.top = 48
        settings.pinMode = .desktop
        settings.themeId = "nord"
        settings.refreshIntervalSeconds = 300
        SettingsService.save(settings, to: url)

        let raw = try String(contentsOf: url, encoding: .utf8)
        XCTAssertTrue(raw.contains("\"PinMode\" : 2"))
        XCTAssertTrue(raw.contains("\"ThemeId\" : \"nord\""))
        XCTAssertEqual(SettingsService.load(from: url), settings)
    }

    func testSettingsToleratesPartialAndCorruptFiles() throws {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("settings-\(UUID().uuidString).json")
        defer { try? FileManager.default.removeItem(at: url) }

        try #"{"RefreshIntervalSeconds": 5, "IsCollapsed": true, "PinMode": 9}"#.write(to: url, atomically: true, encoding: .utf8)
        let partial = SettingsService.load(from: url)
        XCTAssertEqual(partial.refreshIntervalSeconds, 180)
        XCTAssertTrue(partial.isCollapsed)
        XCTAssertEqual(partial.pinMode, .float)
        XCTAssertEqual(partial.themeId, "glass")

        try "{ nope".write(to: url, atomically: true, encoding: .utf8)
        XCTAssertEqual(SettingsService.load(from: url), WidgetSettings())
    }

    func testOldSettingsFileKeepsDefaults() throws {
        // Includes a key written by 1.2.0's removed Menu Bar layout, which must be ignored.
        let settings = try JSONDecoder().decode(
            WidgetSettings.self, from: Data(#"{ "IsCollapsed": true, "ShowTaskbarPanel": true }"#.utf8))
        XCTAssertTrue(settings.isCollapsed)
        XCTAssertTrue(settings.isVisible("claude"))
        XCTAssertNil(settings.label(for: "claude"))
    }

    func testLabelsAndVisibilitySurviveSaving() throws {
        var settings = WidgetSettings()
        settings.setLabel(" Work ", for: "claude")
        settings.setVisible(false, for: "codex")

        let data = try JSONEncoder().encode(settings)
        let raw = String(decoding: data, as: UTF8.self)
        XCTAssertTrue(raw.contains(#""CliLabels":{"claude":"Work"}"#), raw)
        XCTAssertTrue(raw.contains(#""HiddenClis":["codex"]"#), raw)

        let loaded = try JSONDecoder().decode(WidgetSettings.self, from: data)
        XCTAssertEqual(loaded.label(for: "claude"), "Work")
        XCTAssertFalse(loaded.isVisible("codex"))
        XCTAssertTrue(loaded.isVisible("claude"))
    }

    func testNullLabelsAndVisibilityMeanDefaults() throws {
        let settings = try JSONDecoder().decode(
            WidgetSettings.self, from: Data(#"{ "CliLabels": null, "HiddenClis": null }"#.utf8))
        XCTAssertNil(settings.label(for: "claude"))
        XCTAssertTrue(settings.isVisible("claude"))
    }

    func testBlankLabelRestoresDefault() {
        var settings = WidgetSettings()
        settings.setLabel("Work", for: "claude")
        settings.setLabel("  ", for: "claude")
        XCTAssertNil(settings.label(for: "claude"))
    }

    func testHiddenTwiceShowsAgainAtOnce() {
        var settings = WidgetSettings()
        settings.setVisible(false, for: "codex")
        settings.setVisible(false, for: "codex")
        settings.setVisible(true, for: "codex")
        XCTAssertTrue(settings.isVisible("codex"))
    }

    func testThemesAndHex() {
        XCTAssertEqual(WidgetThemes.all.map(\.id), ["glass", "frost", "tokyo", "cyberpunk", "forest", "ocean", "sunset", "nord"])
        XCTAssertEqual(WidgetThemes.byId("NORD").name, "Nord")
        XCTAssertEqual(WidgetThemes.byId("missing").id, "glass")
        XCTAssertFalse(WidgetThemes.byId("frost").isDark)
        XCTAssertEqual(WidgetThemes.byId("frost").dangerBar, "#DC2626")
        XCTAssertEqual(WidgetThemes.byId("glass").dangerBar, "#EF4444")

        let opaque = RGBA(hex: "#FF8000")
        XCTAssertEqual(opaque.red, 1)
        XCTAssertEqual(opaque.green, 128.0 / 255, accuracy: 0.0001)
        XCTAssertEqual(opaque.alpha, 1)
        let translucent = RGBA(hex: "#80FFFFFF")
        XCTAssertEqual(translucent.alpha, 128.0 / 255, accuracy: 0.0001)
        XCTAssertEqual(translucent.blue, 1)
    }

    func testNumberFormatting() {
        XCTAssertEqual(Fmt.oneDecimal(89.19), "89.2")
        XCTAssertEqual(Fmt.oneDecimal(100), "100")
        XCTAssertEqual(Fmt.whole(89.5), "90")
    }
}

import Foundation

public enum BurnLevel: Sendable {
    /// Not being used, or not enough data to say.
    case none
    /// Lasts comfortably past the reset.
    case calm
    /// Lasts until the reset, but not by much.
    case close
    /// Runs out before the reset.
    case willRunOut
}

public struct BurnReading: Equatable, Sendable {
    public var level: BurnLevel
    /// Seconds until the session is empty at the current pace.
    public var timeToEmpty: TimeInterval?

    public init(level: BurnLevel = .none, timeToEmpty: TimeInterval? = nil) {
        self.level = level
        self.timeToEmpty = timeToEmpty
    }
}

/// Works out how fast each session quota is being used, from successive usage reports.
public final class BurnRateTracker {
    private static let sessionLength: TimeInterval = 5 * 3600
    private static let recentPeriod: TimeInterval = 30 * 60
    private static let minimumSpan: TimeInterval = 10 * 60
    private static let newSessionThreshold: TimeInterval = 10 * 60
    private static let closeRatio = 1.5

    private struct Sample {
        let at: Date
        let used: Double
        let resetsAt: Date?
    }

    private var history: [String: [Sample]] = [:]

    public init() {}

    public func record(_ report: CliUsageReport) {
        guard report.isSuccess else { return }

        for group in report.groups {
            let window = group.fiveHour
            guard window.isKnown else { continue }

            let key = Self.key(report.cliId, group)
            var samples = history[key] ?? []
            let sample = Sample(at: report.updatedAt, used: window.usedPercent, resetsAt: window.resetsAt)

            if let last = samples.last {
                // Providers hand back their last good report, with its old timestamp, when a refresh fails.
                if sample.at <= last.at { continue }
                if Self.isNewSession(last, sample) { samples.removeAll() }
            }

            samples.append(sample)
            samples.removeAll { $0.at < sample.at.addingTimeInterval(-Self.recentPeriod) }
            history[key] = samples
        }
    }

    public func evaluate(cliId: String, group: QuotaGroup, now: Date) -> BurnReading {
        let window = group.fiveHour
        guard window.isKnown, window.remainingPercent > 0,
              let resetsAt = window.resetsAt, resetsAt > now else { return BurnReading() }

        guard let ratePerHour = recentRate(Self.key(cliId, group), now: now)
                ?? Self.sessionAverageRate(window, resetsAt: resetsAt, now: now),
              ratePerHour > 0 else { return BurnReading() }

        let hoursToEmpty = window.remainingPercent / ratePerHour
        let ratio = hoursToEmpty / (resetsAt.timeIntervalSince(now) / 3600)
        if ratio > Self.closeRatio { return BurnReading(level: .calm) }
        return BurnReading(level: ratio < 1 ? .willRunOut : .close, timeToEmpty: hoursToEmpty * 3600)
    }

    private func recentRate(_ key: String, now: Date) -> Double? {
        guard let samples = history[key] else { return nil }
        let recent = samples.filter { $0.at >= now.addingTimeInterval(-Self.recentPeriod) }
        guard recent.count >= 2, let first = recent.first, let last = recent.last else { return nil }

        let span = last.at.timeIntervalSince(first.at)
        return span >= Self.minimumSpan ? (last.used - first.used) / (span / 3600) : nil
    }

    private static func sessionAverageRate(_ window: QuotaWindow, resetsAt: Date, now: Date) -> Double? {
        let elapsed = now.timeIntervalSince(resetsAt.addingTimeInterval(-sessionLength))
        return elapsed >= minimumSpan ? window.usedPercent / (elapsed / 3600) : nil
    }

    private static func isNewSession(_ previous: Sample, _ next: Sample) -> Bool {
        if next.used < previous.used { return true }
        if let before = previous.resetsAt, let after = next.resetsAt {
            return abs(after.timeIntervalSince(before)) > newSessionThreshold
        }
        return false
    }

    private static func key(_ cliId: String, _ group: QuotaGroup) -> String {
        "\(cliId)\u{1F}\(group.groupName ?? "")"
    }
}

/// What the taskbar panel (Windows) or menu bar panel (macOS) shows for one CLI.
public struct PanelGauge: Equatable, Sendable {
    public var cliId: String
    public var shortName: String
    public var accentHex: String
    /// Percent of the session left, or nil when there is no data.
    public var sessionLeft: Double?
    public var burn: BurnReading
    /// Percent of the week left in the pool with the least, or nil when there is no data.
    public var weeklyLeft: Double?
    public var isStale: Bool
    public var tooltip: String
    public var showUsed: Bool

    /// From here down, the week counts when choosing the most urgent CLI.
    private static let lowWeek = 15.0

    public init(cliId: String, shortName: String, accentHex: String, sessionLeft: Double?,
                burn: BurnReading = BurnReading(), weeklyLeft: Double?, isStale: Bool = false,
                tooltip: String = "", showUsed: Bool = false) {
        self.cliId = cliId
        self.shortName = shortName
        self.accentHex = accentHex
        self.sessionLeft = sessionLeft
        self.burn = burn
        self.weeklyLeft = weeklyLeft
        self.isStale = isStale
        self.tooltip = tooltip
        self.showUsed = showUsed
    }

    /// The session percentage as shown: left or used, as chosen in the settings.
    public var sessionShown: Double? { showUsed ? sessionLeft.map { 100 - $0 } : sessionLeft }
    public var weeklyShown: Double? { showUsed ? weeklyLeft.map { 100 - $0 } : weeklyLeft }

    public var speedText: String {
        switch burn.level {
        case .none: return ""
        case .calm: return "›"
        case .close: return "››"
        case .willRunOut: return "››› \(Self.formatDuration(burn.timeToEmpty ?? 0))"
        }
    }

    public static func from(_ report: CliUsageReport, tracker: BurnRateTracker, refreshStartedAt: Date,
                            now: Date, showUsed: Bool = false, label: String? = nil) -> PanelGauge {
        let shortName = label ?? report.shortName
        let fullName = label ?? report.displayName

        guard report.isSuccess else {
            return PanelGauge(cliId: report.cliId, shortName: shortName, accentHex: report.accentHex,
                              sessionLeft: nil, weeklyLeft: nil,
                              tooltip: "\(fullName): \(report.errorMessage ?? "Unable to fetch usage")")
        }

        // The pool that runs out first before its reset, otherwise the one with the least session left.
        let chosen = report.groups
            .filter(\.fiveHour.isKnown)
            .map { (pool: $0, burn: tracker.evaluate(cliId: report.cliId, group: $0, now: now)) }
            .min { a, b in
                let (ta, tb) = (timeUntilRunningOut(a.burn), timeUntilRunningOut(b.burn))
                return ta != tb ? ta < tb : a.pool.fiveHour.remainingPercent < b.pool.fiveHour.remainingPercent
            }
        let weekly = report.groups.filter(\.weekly.isKnown).map(\.weekly.remainingPercent).min()

        return PanelGauge(
            cliId: report.cliId, shortName: shortName, accentHex: report.accentHex,
            sessionLeft: chosen?.pool.fiveHour.remainingPercent, burn: chosen?.burn ?? BurnReading(),
            weeklyLeft: weekly, isStale: report.updatedAt < refreshStartedAt,
            tooltip: buildTooltip(report, title: fullName, tracker: tracker, now: now, showUsed: showUsed),
            showUsed: showUsed)
    }

    /// The CLI closest to running out, for when only one fits.
    public static func mostUrgent(_ gauges: [PanelGauge]) -> PanelGauge? {
        func lowestLimit(_ gauge: PanelGauge) -> Double {
            let week = gauge.weeklyLeft.flatMap { $0 <= lowWeek ? $0 : nil } ?? .greatestFiniteMagnitude
            return min(gauge.sessionLeft ?? .greatestFiniteMagnitude, week)
        }
        return gauges.min { a, b in
            let (ta, tb) = (timeUntilRunningOut(a.burn), timeUntilRunningOut(b.burn))
            return ta != tb ? ta < tb : lowestLimit(a) < lowestLimit(b)
        }
    }

    private static func timeUntilRunningOut(_ burn: BurnReading) -> TimeInterval {
        burn.level == .willRunOut ? (burn.timeToEmpty ?? .greatestFiniteMagnitude) : .greatestFiniteMagnitude
    }

    private static func buildTooltip(_ report: CliUsageReport, title: String, tracker: BurnRateTracker,
                                     now: Date, showUsed: Bool) -> String {
        func describe(_ label: String, _ window: QuotaWindow) -> String {
            guard window.isKnown else { return "\(label): no data" }
            let amount = showUsed ? "\(Fmt.oneDecimal(window.usedPercent))% used"
                                  : "\(Fmt.oneDecimal(window.remainingPercent))% left"
            return "\(label): \(amount) · \(window.resetLocalTime(now: now))"
        }

        var lines = [title]
        for group in report.groups {
            if let name = group.groupName, !name.trimmingCharacters(in: .whitespaces).isEmpty {
                lines += ["", name]
            }
            lines.append(describe("Session", group.fiveHour))
            let burn = tracker.evaluate(cliId: report.cliId, group: group, now: now)
            if burn.level == .willRunOut, let timeToEmpty = burn.timeToEmpty {
                lines.append("Runs out in about \(formatDuration(timeToEmpty)) at this pace")
            }
            lines.append(describe("Weekly", group.weekly))
        }

        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "h:mm a"
        lines += ["", "Updated \(formatter.string(from: report.updatedAt))"]
        return lines.joined(separator: "\n")
    }

    static func formatDuration(_ seconds: TimeInterval) -> String {
        let total = max(1, Int((seconds / 60).rounded()))
        let (hours, minutes) = (total / 60, total % 60)
        if hours == 0 { return "\(minutes)m" }
        return minutes == 0 ? "\(hours)h" : "\(hours)h \(minutes)m"
    }
}

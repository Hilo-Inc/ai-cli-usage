import Foundation

public struct QuotaWindow: Equatable, Sendable {
    public var label: String
    public var remainingPercent: Double
    public var resetsAt: Date?
    public var isKnown: Bool

    public var usedPercent: Double { min(max(100.0 - remainingPercent, 0.0), 100.0) }

    public static func fromUsed(_ label: String, used: Double, resetsAt: Date?, now: Date = Date()) -> QuotaWindow {
        // A window whose reset time has already passed has rolled over.
        let effectiveUsed = (resetsAt.map { $0 <= now } ?? false) ? 0.0 : used
        let clamped = min(max(effectiveUsed, 0.0), 100.0)
        return QuotaWindow(label: label, remainingPercent: 100.0 - clamped, resetsAt: resetsAt, isKnown: true)
    }

    public static func fromRemaining(_ label: String, remaining: Double, resetsAt: Date?, now: Date = Date()) -> QuotaWindow {
        let effective = (resetsAt.map { $0 <= now } ?? false) ? 100.0 : remaining
        return QuotaWindow(label: label, remainingPercent: min(max(effective, 0.0), 100.0), resetsAt: resetsAt, isKnown: true)
    }

    public static func unknown(_ label: String) -> QuotaWindow {
        QuotaWindow(label: label, remainingPercent: 0, resetsAt: nil, isKnown: false)
    }

    public func resetCountdown(now: Date = Date()) -> String {
        guard isKnown else { return "—" }
        guard let resetsAt else { return remainingPercent >= 99.5 ? "Full" : "—" }

        let delta = resetsAt.timeIntervalSince(now)
        if delta <= 0 { return "Resets soon" }

        let totalMinutes = Int(delta / 60)
        let days = totalMinutes / (24 * 60)
        let hours = (totalMinutes / 60) % 24
        let minutes = totalMinutes % 60

        if days >= 1 { return hours > 0 ? "\(days)d \(hours)h" : "\(days)d" }
        if hours >= 1 { return minutes > 0 ? "\(hours)h \(minutes)m" : "\(hours)h" }
        return "\(max(1, Int((delta / 60).rounded(.up))))m"
    }

    public func resetLocalTime(now: Date = Date(), calendar: Calendar = .current) -> String {
        guard let resetsAt else {
            return remainingPercent >= 99.5 ? "No active window (100% available)" : "Reset time unavailable"
        }

        let time = Self.formatter("h:mm a", calendar).string(from: resetsAt)
        let today = calendar.startOfDay(for: now)
        let resetDay = calendar.startOfDay(for: resetsAt)
        if resetDay == today { return "Resets today at \(time)" }
        if let tomorrow = calendar.date(byAdding: .day, value: 1, to: today), resetDay == tomorrow {
            return "Resets tomorrow at \(time)"
        }
        return "Resets \(Self.formatter("EEE, MMM d", calendar).string(from: resetsAt)) at \(time)"
    }

    private static func formatter(_ format: String, _ calendar: Calendar) -> DateFormatter {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.calendar = calendar
        f.timeZone = calendar.timeZone
        f.dateFormat = format
        return f
    }
}

public struct QuotaGroup: Equatable, Sendable {
    public var groupName: String?
    public var fiveHour: QuotaWindow
    public var weekly: QuotaWindow

    public init(groupName: String? = nil,
                fiveHour: QuotaWindow = .unknown("5h Session"),
                weekly: QuotaWindow = .unknown("Weekly")) {
        self.groupName = groupName
        self.fiveHour = fiveHour
        self.weekly = weekly
    }
}

public struct CliUsageReport: Equatable, Sendable, Identifiable {
    public var cliId: String
    public var displayName: String
    public var planBadge: String
    public var accentHex: String
    public var isInstalled: Bool
    public var isSuccess: Bool
    public var sourceLabel: String
    public var errorMessage: String?
    public var extraTooltip: String?
    public var updatedAt: Date
    public var groups: [QuotaGroup]

    public var id: String { cliId }

    public init(cliId: String, displayName: String, planBadge: String = "", accentHex: String,
                isInstalled: Bool, isSuccess: Bool = false, sourceLabel: String = "",
                errorMessage: String? = nil, extraTooltip: String? = nil,
                updatedAt: Date = Date(), groups: [QuotaGroup] = []) {
        self.cliId = cliId
        self.displayName = displayName
        self.planBadge = planBadge
        self.accentHex = accentHex
        self.isInstalled = isInstalled
        self.isSuccess = isSuccess
        self.sourceLabel = sourceLabel
        self.errorMessage = errorMessage
        self.extraTooltip = extraTooltip
        self.updatedAt = updatedAt
        self.groups = groups
    }

    /// The default name where space is short.
    public var shortName: String {
        switch cliId {
        case "claude": return "Claude"
        case "codex": return "Codex"
        case "agy": return "agy"
        default: return displayName
        }
    }
}

public enum Fmt {
    /// Mirrors the .NET "0.#" format: one decimal place, dropped when zero.
    public static func oneDecimal(_ value: Double) -> String {
        let s = String(format: "%.1f", value)
        return s.hasSuffix(".0") ? String(s.dropLast(2)) : s
    }

    public static func whole(_ value: Double) -> String {
        String(Int(value.rounded()))
    }
}

import AppKit
import CliUsageCore
import Combine
import ServiceManagement

enum LoginItem {
    /// Login items can only be registered for a real .app bundle, not a bare `swift run` binary.
    static var isAvailable: Bool { Bundle.main.bundleURL.pathExtension == "app" }

    static var isEnabled: Bool { isAvailable && SMAppService.mainApp.status == .enabled }

    static func setEnabled(_ enabled: Bool) {
        guard isAvailable else { return }
        do {
            if enabled {
                try SMAppService.mainApp.register()
            } else {
                try SMAppService.mainApp.unregister()
            }
        } catch {
            NSLog("CliUsageWidget: could not update login item: \(error.localizedDescription)")
        }
    }
}

@MainActor
final class WidgetStore: ObservableObject {
    static let refreshIntervals: [(seconds: Int, short: String, long: String)] = [
        (60, "1m", "Every 1 minute"), (180, "3m", "Every 3 minutes"),
        (300, "5m", "Every 5 minutes"), (600, "10m", "Every 10 minutes"),
    ]

    @Published var settings: WidgetSettings {
        didSet { if persists, settings != oldValue { SettingsService.save(settings) } }
    }
    @Published private(set) var reports: [CliUsageReport] = []
    @Published private(set) var hasLoaded = false
    @Published private(set) var isRefreshing = false
    @Published private(set) var lastRefreshedAt: Date?
    @Published var isSettingsOpen = false
    @Published private(set) var autoStartEnabled = LoginItem.isEnabled
    /// Ticks every 30s so reset countdowns stay current between refreshes.
    @Published private(set) var now = Date()

    var onResetPosition: (() -> Void)?
    var onHide: (() -> Void)?
    var onReveal: (() -> Void)?

    var theme: WidgetTheme { WidgetThemes.byId(settings.themeId) }

    private let persists: Bool
    private let providers: [UsageProvider] = [ClaudeUsageProvider(), CodexUsageProvider(), AgyUsageProvider()]
    private let burnRates = BurnRateTracker()
    private var lastRefreshStartedAt = Date.distantPast
    private var refreshTimer: Timer?
    private var countdownTimer: Timer?

    init(settings: WidgetSettings, persists: Bool = true) {
        self.settings = settings
        self.persists = persists
    }

    /// Fixed sample data for `--snapshot` renders; no network or CLI access.
    func loadDemo(_ demo: [CliUsageReport]) {
        reports = demo
        demo.forEach(burnRates.record)
        hasLoaded = true
        lastRefreshedAt = Date()
    }

    func start() {
        scheduleRefreshTimer()
        let countdown = Timer(timeInterval: 30, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.now = Date() }
        }
        RunLoop.main.add(countdown, forMode: .common)
        countdownTimer = countdown
        Task { await refresh() }
    }

    private func scheduleRefreshTimer() {
        refreshTimer?.invalidate()
        let timer = Timer(timeInterval: TimeInterval(settings.refreshIntervalSeconds), repeats: true) { [weak self] _ in
            Task { @MainActor in await self?.refresh() }
        }
        RunLoop.main.add(timer, forMode: .common)
        refreshTimer = timer
    }

    func refresh() async {
        guard !isRefreshing else { return }
        isRefreshing = true
        defer { isRefreshing = false }
        let startedAt = Date()

        let results = await withTaskGroup(of: (Int, CliUsageReport).self) { group -> [CliUsageReport] in
            for (index, provider) in providers.enumerated() {
                group.addTask { (index, await provider.fetch()) }
            }
            var collected: [(Int, CliUsageReport)] = []
            for await item in group { collected.append(item) }
            return collected.sorted { $0.0 < $1.0 }.map(\.1)
        }

        let installed = results.filter(\.isInstalled)
        installed.forEach(burnRates.record)
        lastRefreshStartedAt = startedAt
        reports = installed
        hasLoaded = true
        lastRefreshedAt = Date()
        now = Date()
    }

    /// What the menu bar panel shows for each CLI the user has not hidden.
    func gauges(now: Date = Date()) -> [PanelGauge] {
        visibleReports.map {
            PanelGauge.from($0, tracker: burnRates, refreshStartedAt: lastRefreshStartedAt, now: now,
                            showUsed: settings.showUsedInsteadOfRemaining, label: settings.label(for: $0.cliId))
        }
    }

    // MARK: Names & visibility

    var visibleReports: [CliUsageReport] { reports.filter { settings.isVisible($0.cliId) } }

    func fullName(_ report: CliUsageReport) -> String { settings.label(for: report.cliId) ?? report.displayName }
    func shortName(_ report: CliUsageReport) -> String { settings.label(for: report.cliId) ?? report.shortName }

    func setLabel(_ label: String, for cliId: String) { settings.setLabel(label, for: cliId) }
    func toggleVisible(_ cliId: String) { settings.setVisible(!settings.isVisible(cliId), for: cliId) }

    // MARK: Actions

    func toggleShowUsed() { settings.showUsedInsteadOfRemaining.toggle() }
    func setShowUsed(_ value: Bool) { settings.showUsedInsteadOfRemaining = value }
    func setCollapsed(_ value: Bool) { settings.isCollapsed = value }

    /// Cards or Compact: the floating widget is the whole display, without the menu bar panel.
    func chooseFloatingLayout(collapsed: Bool) {
        settings.isCollapsed = collapsed
        setMenuBarPanel(false)
    }

    func setMenuBarPanel(_ on: Bool) {
        guard settings.showTaskbarPanel != on else { return }
        settings.showTaskbarPanel = on
        // Otherwise nothing of the widget's usage display would be left on screen.
        if !on { onReveal?() }
    }

    func toggleCollapsed() {
        isSettingsOpen = false
        settings.isCollapsed.toggle()
    }

    func setPinMode(_ mode: WidgetPinMode) { settings.pinMode = mode }

    func cyclePinMode() {
        switch settings.pinMode {
        case .float: settings.pinMode = .topMost
        case .topMost: settings.pinMode = .desktop
        case .desktop: settings.pinMode = .float
        }
    }

    func setRefreshInterval(_ seconds: Int) {
        guard settings.refreshIntervalSeconds != seconds else { return }
        settings.refreshIntervalSeconds = seconds
        scheduleRefreshTimer()
    }

    func setTheme(_ id: String) { settings.themeId = WidgetThemes.byId(id).id }

    func toggleAutoStart() {
        LoginItem.setEnabled(!autoStartEnabled)
        autoStartEnabled = LoginItem.isEnabled
    }

    func resetPosition() { onResetPosition?() }
    func hide() { onHide?() }

    // MARK: Derived text

    var emptyMessage: String {
        reports.isEmpty ? "No supported AI CLIs detected (claude, codex, agy)."
                        : "All CLIs are hidden. Show one again in Settings (⚙)."
    }

    var footerText: String {
        if isRefreshing { return "Refreshing usage…" }
        let minutes = max(1, settings.refreshIntervalSeconds / 60)
        guard let lastRefreshedAt else { return hasLoaded ? "Auto \(minutes)m" : "Loading installed CLIs…" }
        let formatter = DateFormatter()
        formatter.dateFormat = "h:mm a"
        return "Updated \(formatter.string(from: lastRefreshedAt)) · Auto \(minutes)m"
    }

    var menuBarSummary: String {
        let parts = visibleReports.compactMap { report -> String? in
            guard report.isSuccess, let group = report.groups.first else { return nil }
            return "\(shortName(report)) \(Fmt.whole(group.fiveHour.remainingPercent))%/\(Fmt.whole(group.weekly.remainingPercent))%"
        }
        return parts.isEmpty ? "CLI Usage Widget" : parts.joined(separator: " · ")
    }
}

enum DemoData {
    static func reports(now: Date = Date()) -> [CliUsageReport] {
        func used(_ label: String, _ pct: Double, _ hours: Double) -> QuotaWindow {
            .fromUsed(label, used: pct, resetsAt: now.addingTimeInterval(hours * 3600), now: now)
        }
        return [
            CliUsageReport(cliId: "claude", displayName: "Claude Code", planBadge: "Max 5x", accentHex: "#E08256",
                           isInstalled: true, isSuccess: true, sourceLabel: "Live API",
                           groups: [QuotaGroup(fiveHour: used("5h Session", 22, 3.4), weekly: used("Weekly", 71, 52))]),
            CliUsageReport(cliId: "codex", displayName: "Codex CLI", planBadge: "Plus", accentHex: "#10B981",
                           isInstalled: true, isSuccess: true, sourceLabel: "Live API",
                           groups: [QuotaGroup(fiveHour: used("5h Session", 91, 1.2), weekly: used("Weekly", 40, 100))]),
            CliUsageReport(cliId: "agy", displayName: "Antigravity", planBadge: "agy", accentHex: "#5B9BFF",
                           isInstalled: true, isSuccess: true, sourceLabel: "agy usage",
                           groups: [
                               QuotaGroup(groupName: "Gemini", fiveHour: used("5h Session", 0, 4.9), weekly: used("Weekly", 11, 116)),
                               QuotaGroup(groupName: "Claude & GPT",
                                          fiveHour: .fromRemaining("5h Session", remaining: 100, resetsAt: nil),
                                          weekly: .fromRemaining("Weekly", remaining: 100, resetsAt: nil)),
                           ]),
        ]
    }
}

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

/// A CLI whose sessions can be listed. `exePath` is nil when its program was not found.
struct SessionCli: Identifiable, Equatable {
    let id: String
    let name: String
    let accentHex: String
    let exePath: String?
}

@MainActor
final class WidgetStore: ObservableObject {
    static let sessionPageSize = 30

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
    @Published var isSettingsOpen = false {
        didSet {
            guard isSettingsOpen != oldValue else { return }
            if isSettingsOpen {
                iTermInstalled = Self.findITerm()
            } else {
                reloadSessions() // CLIs may have been renamed, hidden or shown
            }
        }
    }

    // Sessions view. Nothing is read from disk until it is opened.
    @Published private(set) var isSessionsOpen = false
    /// Nil until the first read finishes.
    @Published private(set) var sessionPage: SessionPage?
    @Published private(set) var sessionClis: [SessionCli] = []
    @Published private(set) var sessionFilter: String?
    @Published private(set) var sessionErrors: [String: String] = [:]
    /// Sessions resumed in the last two seconds, to stop a double click opening two terminals.
    @Published private(set) var justLaunched: Set<String> = []
    @Published private(set) var iTermInstalled = WidgetStore.findITerm()
    @Published private(set) var autoStartEnabled = LoginItem.isEnabled
    /// Ticks every 30s so reset countdowns stay current between refreshes.
    @Published private(set) var now = Date()

    var onResetPosition: (() -> Void)?
    var onHide: (() -> Void)?

    var theme: WidgetTheme { WidgetThemes.byId(settings.themeId) }

    private let persists: Bool
    private let providers: [UsageProvider] = [ClaudeUsageProvider(), CodexUsageProvider(), AgyUsageProvider()]
    private let sessionService: SessionService
    private var sessionCount = WidgetStore.sessionPageSize
    private var latestSessionLoad = 0
    private var refreshTimer: Timer?
    private var countdownTimer: Timer?

    init(settings: WidgetSettings, persists: Bool = true, sessions: SessionService = .standard()) {
        self.settings = settings
        self.persists = persists
        self.sessionService = sessions
    }

    /// Fixed sample data for `--snapshot` renders; no network or CLI access.
    func loadDemo(_ demo: [CliUsageReport]) {
        reports = demo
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

        let results = await withTaskGroup(of: (Int, CliUsageReport).self) { group -> [CliUsageReport] in
            for (index, provider) in providers.enumerated() {
                group.addTask { (index, await provider.fetch()) }
            }
            var collected: [(Int, CliUsageReport)] = []
            for await item in group { collected.append(item) }
            return collected.sorted { $0.0 < $1.0 }.map(\.1)
        }

        reports = results.filter(\.isInstalled)
        hasLoaded = true
        lastRefreshedAt = Date()
        now = Date()
    }

    // MARK: Names & visibility

    var visibleReports: [CliUsageReport] { reports.filter { settings.isVisible($0.cliId) } }

    func fullName(_ report: CliUsageReport) -> String { settings.label(for: report.cliId) ?? report.displayName }
    func shortName(_ report: CliUsageReport) -> String { settings.label(for: report.cliId) ?? report.shortName }

    func setLabel(_ label: String, for cliId: String) { settings.setLabel(label, for: cliId) }
    func toggleVisible(_ cliId: String) { settings.setVisible(!settings.isVisible(cliId), for: cliId) }

    // MARK: Sessions

    func showUsage() {
        isSessionsOpen = false
        isSettingsOpen = false
    }

    func showSessions() {
        isSessionsOpen = true
        if isSettingsOpen {
            isSettingsOpen = false // reloads
        } else {
            reloadSessions()
        }
    }

    /// Does nothing unless Sessions is the open view, so usage alone never reads sessions.
    func reloadSessions() {
        guard isSessionsOpen else { return }
        sessionClis = providers
            .filter { settings.isVisible($0.cliId) && $0.isInstalled() }
            .map { SessionCli(id: $0.cliId, name: settings.label(for: $0.cliId) ?? $0.shortName,
                              accentHex: $0.accentHex, exePath: TerminalLauncher.findCli($0.cliId)) }
        if !sessionClis.contains(where: { $0.id == sessionFilter }) { sessionFilter = nil }

        latestSessionLoad += 1
        let load = latestSessionLoad
        let cliIds = sessionClis.map(\.id).filter { sessionFilter == nil || $0 == sessionFilter }
        let count = sessionCount
        let service = sessionService
        Task {
            let page = await Task.detached(priority: .userInitiated) { service.load(cliIds: cliIds, count: count) }.value
            // A slow read must not replace the list of a filter chosen since.
            guard load == latestSessionLoad else { return }
            sessionPage = page
            now = Date()
        }
    }

    func setSessionFilter(_ cliId: String?) {
        sessionFilter = cliId
        sessionCount = Self.sessionPageSize
        reloadSessions()
    }

    func showMoreSessions() {
        sessionCount += Self.sessionPageSize
        reloadSessions()
    }

    /// The loaded sessions of CLIs that are still shown; hiding a CLI takes effect before the next read.
    var sessionRows: [(session: SavedSession, cli: SessionCli)] {
        (sessionPage?.sessions ?? []).compactMap { session in
            sessionClis.first { $0.id == session.cliId }.map { (session, $0) }
        }
    }

    var sessionWarning: String? {
        let names = sessionClis.filter { sessionPage?.unreadableClis.contains($0.id) == true }.map(\.name)
        return names.isEmpty ? nil : "Couldn't read sessions from \(names.joined(separator: ", "))."
    }

    var sessionStatus: String {
        guard let page = sessionPage else { return "Finding sessions…" }
        let count = sessionRows.count
        if page.hasMore { return "\(count) most recent" }
        return count == 1 ? "1 session" : "\(count) sessions"
    }

    func resume(_ session: SavedSession) {
        guard !justLaunched.contains(session.id) else { return }
        justLaunched.insert(session.id)
        do {
            guard let cliPath = TerminalLauncher.findCli(session.cliId) else {
                throw TerminalLaunchError(message: "The CLI's program was not found.")
            }
            try TerminalLauncher.launch(session: session, cliPath: cliPath, terminal: terminalChoice)
            sessionErrors[session.id] = nil
        } catch {
            sessionErrors[session.id] = "Couldn't open the terminal: \(error.localizedDescription)"
        }
        Task {
            try? await Task.sleep(nanoseconds: 2_000_000_000)
            justLaunched.remove(session.id)
        }
    }

    /// Fixed sample sessions for `--snapshot` renders; nothing is read from disk.
    func loadDemoSessions(_ page: SessionPage) {
        isSessionsOpen = true
        sessionClis = DemoData.reports().map {
            SessionCli(id: $0.cliId, name: shortName($0), accentHex: $0.accentHex, exePath: "/usr/local/bin/\($0.cliId)")
        }.filter { settings.isVisible($0.id) }
        sessionPage = page
    }

    // MARK: Terminal

    private static func findITerm() -> Bool {
        NSWorkspace.shared.urlForApplication(withBundleIdentifier: TerminalChoice.iTerm.bundleId) != nil
    }

    var terminals: [TerminalChoice] { TerminalLauncher.available(iTermInstalled: iTermInstalled) }
    var terminalChoice: TerminalChoice { TerminalLauncher.resolve(saved: settings.terminal, iTermInstalled: iTermInstalled) }
    func setTerminal(_ choice: TerminalChoice) { settings.terminal = choice.rawValue }

    // MARK: Actions

    func toggleShowUsed() { settings.showUsedInsteadOfRemaining.toggle() }
    func setShowUsed(_ value: Bool) { settings.showUsedInsteadOfRemaining = value }
    func setCollapsed(_ value: Bool) { settings.isCollapsed = value }

    /// From Sessions the button always leads to the compact strip.
    func toggleCollapsed() {
        settings.isCollapsed = isSessionsOpen || !settings.isCollapsed
        showUsage()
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
        if isSessionsOpen { return sessionStatus }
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
    static func sessions(now: Date = Date()) -> SessionPage {
        func session(_ cli: String, _ n: Int, _ title: String, _ request: String?, _ folder: String?, _ hours: Double,
                     exists: Bool = true) -> SavedSession {
            SavedSession(cliId: cli, id: String(format: "00000000-0000-4000-8000-%012d", n), title: title,
                         lastRequest: request, folder: folder, lastActive: now.addingTimeInterval(-hours * 3600),
                         folderExists: exists)
        }
        return SessionPage(sessions: [
            session("claude", 1, "Recipe app onboarding screens", "Make the skip button easier to reach on small phones", "/Users/sam/dev/recipe-app", 0.4),
            session("codex", 2, "Fix login form validation", "Now add a test for the empty password case and run the whole suite again", "/Users/sam/dev/web-store", 2.2),
            session("agy", 3, "Compare two charting libraries for…", "Which one has the smaller bundle?", "/Users/sam/dev/dashboard", 26),
            session("claude", 4, "Weekly report script", nil, "/Users/sam/dev/old-reports", 80, exists: false),
            session("claude", 5, "Tidy up the release notes", "Shorten the second paragraph", "/Users/sam/dev/recipe-app", 130),
        ], unreadableClis: [], hasMore: true)
    }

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

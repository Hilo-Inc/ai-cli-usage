import AppKit
import CliUsageCore
import Combine

private final class ClosureMenuItem: NSMenuItem {
    private let handler: () -> Void

    init(_ title: String, checked: Bool = false, enabled: Bool = true, key: String = "", handler: @escaping () -> Void) {
        self.handler = handler
        super.init(title: title, action: #selector(fire), keyEquivalent: key)
        target = self
        state = checked ? .on : .off
        isEnabled = enabled
    }

    required init(coder: NSCoder) { fatalError("init(coder:) is not supported") }

    @objc private func fire() { handler() }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private static let wakeNotification = Notification.Name("com.hilo-inc.CliUsageWidget.wake")

    private var store: WidgetStore!
    private var panelController: WidgetPanelController!
    private var statusItem: NSStatusItem?
    private let menu = NSMenu()
    private var cancellables = Set<AnyCancellable>()
    private var eventMonitor: Any?

    /// Index into `MenuBarGauges.densities`; past the end means "plain icon".
    private var densityIndex = 0
    private var drawnStatus: StatusContent?
    private var fitCheck: DispatchWorkItem?

    private struct StatusContent: Equatable {
        var panel: Bool
        var hasLoaded: Bool
        var densityIndex: Int
        var themeId: String
        var gauges: [PanelGauge]
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        if let snapshot = SnapshotRequest(arguments: CommandLine.arguments) {
            runSnapshot(snapshot)
            return
        }

        if anotherInstanceIsRunning() {
            DistributedNotificationCenter.default().postNotificationName(
                Self.wakeNotification, object: nil, userInfo: nil, deliverImmediately: true)
            NSApp.terminate(nil)
            return
        }
        DistributedNotificationCenter.default().addObserver(
            self, selector: #selector(wake), name: Self.wakeNotification, object: nil)

        store = WidgetStore(settings: SettingsService.load())
        panelController = WidgetPanelController(store: store)
        store.onHide = { [weak self] in self?.panelController.hide() }
        store.onResetPosition = { [weak self] in
            self?.panelController.snapToDefaultCorner()
            self?.panelController.reveal()
        }
        store.onReveal = { [weak self] in self?.panelController.reveal() }

        installStatusItem()
        installEventMonitor()

        panelController.restorePosition()
        // In the Menu Bar layout the floating widget starts hidden; clicking the menu bar panel shows it.
        if !store.settings.showTaskbarPanel { panelController.reveal() }
        store.start()
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        panelController?.reveal()
        return false
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    @objc private func wake() {
        panelController?.reveal()
    }

    private func anotherInstanceIsRunning() -> Bool {
        guard let bundleId = Bundle.main.bundleIdentifier else { return false }
        let me = ProcessInfo.processInfo.processIdentifier
        return NSRunningApplication.runningApplications(withBundleIdentifier: bundleId)
            .contains { $0.processIdentifier != me }
    }

    // MARK: Menu bar item

    private func installStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        menu.delegate = self
        menu.autoenablesItems = false
        item.button?.target = self
        item.button?.action = #selector(statusItemClicked)
        item.button?.sendAction(on: [.leftMouseUp, .rightMouseUp])
        statusItem = item

        // Any change to reports, settings or the countdown tick may change what the item shows.
        store.objectWillChange
            .sink { [weak self] _ in DispatchQueue.main.async { self?.updateStatusItem() } }
            .store(in: &cancellables)

        // Room in the menu bar changes with the display, the Space (fullscreen hides it) and wake;
        // start again from the roomiest form and let the fit check narrow it down.
        let center = NotificationCenter.default
        let workspace = NSWorkspace.shared.notificationCenter
        let retry: @Sendable (Notification) -> Void = { [weak self] _ in
            Task { @MainActor in self?.retryRoomiestDensity() }
        }
        _ = center.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main, using: retry)
        _ = workspace.addObserver(forName: NSWorkspace.activeSpaceDidChangeNotification, object: nil, queue: .main, using: retry)
        _ = workspace.addObserver(forName: NSWorkspace.screensDidWakeNotification, object: nil, queue: .main, using: retry)

        updateStatusItem()
    }

    private func retryRoomiestDensity() {
        guard densityIndex != 0 else { return }
        densityIndex = 0
        updateStatusItem()
    }

    private func updateStatusItem() {
        guard let item = statusItem, let button = item.button else { return }
        let panel = store.settings.showTaskbarPanel
        let content = StatusContent(panel: panel, hasLoaded: store.hasLoaded, densityIndex: densityIndex, themeId: store.theme.id,
                                    gauges: panel ? store.gauges() : [])

        // In the panel layout a click toggles the widget and a right-click opens the menu;
        // otherwise the item behaves like an ordinary menu bar menu.
        item.menu = panel ? nil : menu

        guard content != drawnStatus else { return }
        drawnStatus = content

        if panel, densityIndex < MenuBarGauges.densities.count, store.hasLoaded {
            button.image = MenuBarGauges.image(gauges: content.gauges, density: MenuBarGauges.densities[densityIndex],
                                               theme: store.theme)
            button.toolTip = content.gauges.map(\.tooltip).joined(separator: "\n\n")
                + "\n\nClick to show or hide the widget · right-click for the menu"
        } else {
            button.image = MenuBarGauges.icon()
            button.toolTip = store.menuBarSummary
        }

        if panel { scheduleFitCheck() }
    }

    /// macOS silently drops menu bar items that do not fit (crowded bar, camera notch).
    /// If that happened, fall back to a narrower form, ending at the plain icon.
    private func scheduleFitCheck() {
        fitCheck?.cancel()
        let work = DispatchWorkItem { [weak self] in
            Task { @MainActor in
                guard let self, self.store.settings.showTaskbarPanel,
                      self.densityIndex < MenuBarGauges.densities.count,
                      let window = self.statusItem?.button?.window,
                      !window.occlusionState.contains(.visible) else { return }
                self.densityIndex += 1
                self.updateStatusItem()
            }
        }
        fitCheck = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.8, execute: work)
    }

    @objc private func statusItemClicked() {
        TooltipController.shared.hide()
        let event = NSApp.currentEvent
        let wantsMenu = event?.type == .rightMouseUp || event?.modifierFlags.contains(.control) == true
        if wantsMenu {
            // Attaching the menu just for this click makes it open in the standard position.
            statusItem?.menu = menu
            statusItem?.button?.performClick(nil)
            statusItem?.menu = nil
        } else if panelController.isVisible {
            panelController.hide()
        } else {
            panelController.reveal()
        }
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        TooltipController.shared.hide()
        rebuild(menu)
    }

    private func rebuild(_ menu: NSMenu) {
        let settings = store.settings
        menu.removeAllItems()

        menu.addItem(ClosureMenuItem("Show / Bring to Front") { [weak self] in self?.panelController.reveal() })
        menu.addItem(ClosureMenuItem("Refresh Now", key: "r") { [weak self] in
            guard let store = self?.store else { return }
            Task { await store.refresh() }
        })
        menu.addItem(ClosureMenuItem("Settings & Themes…", key: ",") { [weak self] in
            self?.panelController.reveal()
            self?.store.isSettingsOpen = true
        })

        let themes = NSMenu()
        for theme in WidgetThemes.all {
            themes.addItem(ClosureMenuItem(theme.name, checked: theme.id == store.theme.id) { [weak self] in
                self?.store.setTheme(theme.id)
            })
        }
        menu.addItem(submenu("Theme", themes))

        menu.addItem(.separator())

        menu.addItem(ClosureMenuItem("Show % Used (instead of Remaining)", checked: settings.showUsedInsteadOfRemaining) { [weak self] in
            self?.store.toggleShowUsed()
        })
        menu.addItem(ClosureMenuItem("Compact Strip View", checked: settings.isCollapsed) { [weak self] in
            guard let store = self?.store else { return }
            store.setCollapsed(!store.settings.isCollapsed)
        })
        menu.addItem(ClosureMenuItem("Menu Bar Panel", checked: settings.showTaskbarPanel) { [weak self] in
            guard let store = self?.store else { return }
            store.setMenuBarPanel(!store.settings.showTaskbarPanel)
        })

        let pin = NSMenu()
        let pinModes: [(String, WidgetPinMode)] = [
            ("Float (Normal)", .float), ("Always on Top", .topMost), ("Pin to Desktop (Behind Windows)", .desktop),
        ]
        for (title, mode) in pinModes {
            pin.addItem(ClosureMenuItem(title, checked: settings.pinMode == mode) { [weak self] in
                self?.store.setPinMode(mode)
            })
        }
        menu.addItem(submenu("Window Pin Mode", pin))

        let intervals = NSMenu()
        for interval in WidgetStore.refreshIntervals {
            intervals.addItem(ClosureMenuItem(interval.long, checked: settings.refreshIntervalSeconds == interval.seconds) { [weak self] in
                self?.store.setRefreshInterval(interval.seconds)
            })
        }
        menu.addItem(submenu("Auto-Refresh Interval", intervals))

        menu.addItem(.separator())

        menu.addItem(ClosureMenuItem("Start at Login", checked: LoginItem.isEnabled, enabled: LoginItem.isAvailable) { [weak self] in
            self?.store.toggleAutoStart()
        })
        menu.addItem(ClosureMenuItem("Reset Position") { [weak self] in self?.store.resetPosition() })

        menu.addItem(.separator())
        menu.addItem(ClosureMenuItem("Quit CLI Usage Widget", key: "q") { NSApp.terminate(nil) })
    }

    private func submenu(_ title: String, _ menu: NSMenu) -> NSMenuItem {
        menu.autoenablesItems = false
        let item = NSMenuItem(title: title, action: nil, keyEquivalent: "")
        item.submenu = menu
        return item
    }

    /// Any click dismisses a tooltip; a right-click on the widget opens the same menu as the menu bar item.
    private func installEventMonitor() {
        eventMonitor = NSEvent.addLocalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] event in
            TooltipController.shared.hide()
            guard let self, event.type == .rightMouseDown, event.window === self.panelController.panel,
                  let view = self.panelController.panel.contentView else { return event }
            self.rebuild(self.menu)
            NSMenu.popUpContextMenu(self.menu, with: event, for: view)
            return nil
        }
    }

    // MARK: Snapshot rendering (development aid)

    private func runSnapshot(_ request: SnapshotRequest) {
        var settings = WidgetSettings()
        settings.themeId = request.themeId
        settings.isCollapsed = request.view == "compact"
        settings.showUsedInsteadOfRemaining = request.showUsed

        settings.showTaskbarPanel = request.view == "menubar"
        for (cliId, name) in request.renames { settings.setLabel(name, for: cliId) }
        for cliId in request.hidden { settings.setVisible(false, for: cliId) }

        store = WidgetStore(settings: settings, persists: false)
        store.isSettingsOpen = request.view == "settings"
        panelController = WidgetPanelController(store: store, preview: true)

        Task {
            if request.live {
                await store.refresh()
            } else {
                store.loadDemo(DemoData.reports())
            }
            // Give SwiftUI a moment to lay out and report the content height.
            try? await Task.sleep(nanoseconds: 400_000_000)
            do {
                if request.view == "menubar" {
                    let density = MenuBarGauges.densities[min(max(request.density, 0), MenuBarGauges.densities.count - 1)]
                    let image = MenuBarGauges.image(gauges: store.gauges(), density: density, theme: store.theme)
                    try MenuBarGauges.writePreview(image, dark: !request.lightBar, to: URL(fileURLWithPath: request.path))
                    print("Wrote \(request.path)")
                    exit(0)
                }
                try panelController.writeSnapshot(to: URL(fileURLWithPath: request.path))
                print("Wrote \(request.path)")
                exit(0)
            } catch {
                FileHandle.standardError.write(Data("Snapshot failed: \(error.localizedDescription)\n".utf8))
                exit(1)
            }
        }
    }
}

/// `--snapshot out.png [--view cards|compact|settings|menubar] [--theme <id>] [--used] [--live]`
/// renders the widget to a PNG without showing it, for checking layout and themes.
/// Sample data is used unless `--live` is passed, which queries the installed CLIs.
/// For `--view menubar`, `--density 0|1|2` picks the form and `--light-bar` a light menu bar.
/// `--rename <cli>=<name>` and `--hide <cli>` (both repeatable) preview custom names and hidden CLIs.
struct SnapshotRequest {
    let path: String
    var view = "cards"
    var themeId = WidgetThemes.defaultThemeId
    var showUsed = false
    var live = false
    var density = 0
    var lightBar = false
    var renames: [(String, String)] = []
    var hidden: [String] = []

    init?(arguments: [String]) {
        guard let flag = arguments.firstIndex(of: "--snapshot"), flag + 1 < arguments.count else { return nil }
        path = arguments[flag + 1]
        func value(after name: String) -> String? {
            guard let i = arguments.firstIndex(of: name), i + 1 < arguments.count else { return nil }
            return arguments[i + 1]
        }
        view = value(after: "--view") ?? view
        themeId = value(after: "--theme") ?? themeId
        showUsed = arguments.contains("--used")
        live = arguments.contains("--live")
        density = value(after: "--density").flatMap(Int.init) ?? 0
        lightBar = arguments.contains("--light-bar")
        for (index, argument) in arguments.enumerated() where index + 1 < arguments.count {
            let next = arguments[index + 1]
            if argument == "--hide" { hidden.append(next) }
            if argument == "--rename", let split = next.firstIndex(of: "=") {
                renames.append((String(next[..<split]), String(next[next.index(after: split)...])))
            }
        }
    }
}

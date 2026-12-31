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

        installStatusItem()
        installEventMonitor()

        panelController.restorePosition()
        panelController.reveal()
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
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = Self.statusIcon()
        item.button?.toolTip = "CLI Usage Widget"
        menu.delegate = self
        menu.autoenablesItems = false
        item.menu = menu
        statusItem = item

        // Reports, custom names and hidden CLIs all change the tooltip summary.
        store.objectWillChange
            .sink { [weak self] _ in
                DispatchQueue.main.async { self?.statusItem?.button?.toolTip = self?.store.menuBarSummary }
            }
            .store(in: &cancellables)
    }

    /// Three mini quota bars in the Claude / Codex / Antigravity accent colors.
    private static func statusIcon() -> NSImage {
        let bars: [(y: CGFloat, fraction: CGFloat, hex: String)] = [
            (11.5, 0.80, "#E08256"), (7.25, 0.94, "#10B981"), (3, 0.96, "#5B9BFF"),
        ]
        return NSImage(size: NSSize(width: 18, height: 18), flipped: false) { _ in
            for bar in bars {
                let track = NSRect(x: 2, y: bar.y, width: 14, height: 3)
                NSColor.gray.withAlphaComponent(0.35).setFill()
                NSBezierPath(roundedRect: track, xRadius: 1.5, yRadius: 1.5).fill()
                NSColor(hex: bar.hex).setFill()
                let fill = NSRect(x: track.minX, y: track.minY, width: track.width * bar.fraction, height: track.height)
                NSBezierPath(roundedRect: fill, xRadius: 1.5, yRadius: 1.5).fill()
            }
            return true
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
        menu.addItem(ClosureMenuItem("Sessions…") { [weak self] in
            self?.panelController.reveal()
            self?.store.showSessions()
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

        for (cliId, name) in request.renames { settings.setLabel(name, for: cliId) }
        for cliId in request.hidden { settings.setVisible(false, for: cliId) }

        store = WidgetStore(settings: settings, persists: false)
        store.isSettingsOpen = request.view == "settings"
        if request.view == "sessions" && !request.live { store.loadDemoSessions(DemoData.sessions()) }
        panelController = WidgetPanelController(store: store, preview: true)

        Task {
            if request.live {
                await store.refresh()
                if request.view == "sessions" {
                    store.showSessions()
                    try? await Task.sleep(nanoseconds: 1_500_000_000)
                }
            } else {
                store.loadDemo(DemoData.reports())
            }
            // Give SwiftUI a moment to lay out and report the content height.
            try? await Task.sleep(nanoseconds: 400_000_000)
            do {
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

/// `--snapshot out.png [--view cards|compact|settings|sessions] [--theme <id>] [--used] [--live]`
/// renders the widget to a PNG without showing it, for checking layout and themes.
/// Sample data is used unless `--live` is passed, which queries the installed CLIs.
/// `--rename <cli>=<name>` and `--hide <cli>` (both repeatable) preview custom names and hidden CLIs.
struct SnapshotRequest {
    let path: String
    var view = "cards"
    var themeId = WidgetThemes.defaultThemeId
    var showUsed = false
    var live = false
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
        for (index, argument) in arguments.enumerated() where index + 1 < arguments.count {
            let next = arguments[index + 1]
            if argument == "--hide" { hidden.append(next) }
            if argument == "--rename", let split = next.firstIndex(of: "=") {
                renames.append((String(next[..<split]), String(next[next.index(after: split)...])))
            }
        }
    }
}

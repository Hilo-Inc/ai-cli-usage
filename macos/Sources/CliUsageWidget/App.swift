import AppKit

@main
@MainActor
enum CliUsageWidgetApp {
    static func main() {
        let application = NSApplication.shared
        let delegate = AppDelegate()
        application.delegate = delegate
        // Menu bar accessory: no Dock icon and no entry in the Cmd+Tab switcher.
        application.setActivationPolicy(.accessory)
        application.run()
    }
}

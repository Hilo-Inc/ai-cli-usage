import Foundation

public enum WidgetPinMode: Int, Codable, Sendable {
    case float = 0
    case topMost = 1
    case desktop = 2
}

/// Same JSON shape as the Windows widget's settings.json.
public struct WidgetSettings: Codable, Equatable, Sendable {
    /// Distance of the widget's left edge from the left of the primary display.
    public var left: Double?
    /// Distance of the widget's top edge from the top of the primary display.
    public var top: Double?
    public var pinMode: WidgetPinMode = .float
    public var showUsedInsteadOfRemaining = false
    public var isCollapsed = false
    /// Named for the Windows taskbar panel; on macOS it turns on the menu bar panel.
    public var showTaskbarPanel = false
    public var refreshIntervalSeconds = 180
    public var themeId = WidgetThemes.defaultThemeId
    /// The user's own names for CLIs, by CLI id.
    public var cliLabels: [String: String] = [:]
    public var hiddenClis: [String] = []

    /// The user's own name for a CLI, or nil to use the default.
    public func label(for cliId: String) -> String? { cliLabels[cliId] }

    public mutating func setLabel(_ label: String, for cliId: String) {
        let trimmed = label.trimmingCharacters(in: .whitespacesAndNewlines)
        cliLabels[cliId] = trimmed.isEmpty ? nil : trimmed
    }

    public func isVisible(_ cliId: String) -> Bool { !hiddenClis.contains(cliId) }

    public mutating func setVisible(_ visible: Bool, for cliId: String) {
        hiddenClis.removeAll { $0 == cliId }
        if !visible { hiddenClis.append(cliId) }
    }

    enum CodingKeys: String, CodingKey {
        case left = "Left"
        case top = "Top"
        case pinMode = "PinMode"
        case showUsedInsteadOfRemaining = "ShowUsedInsteadOfRemaining"
        case isCollapsed = "IsCollapsed"
        case showTaskbarPanel = "ShowTaskbarPanel"
        case refreshIntervalSeconds = "RefreshIntervalSeconds"
        case themeId = "ThemeId"
        case cliLabels = "CliLabels"
        case hiddenClis = "HiddenClis"
    }

    public init() {}

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        left = try? c.decodeIfPresent(Double.self, forKey: .left)
        top = try? c.decodeIfPresent(Double.self, forKey: .top)
        pinMode = (try? c.decodeIfPresent(WidgetPinMode.self, forKey: .pinMode)) ?? .float
        showUsedInsteadOfRemaining = (try? c.decodeIfPresent(Bool.self, forKey: .showUsedInsteadOfRemaining)) ?? false
        isCollapsed = (try? c.decodeIfPresent(Bool.self, forKey: .isCollapsed)) ?? false
        showTaskbarPanel = (try? c.decodeIfPresent(Bool.self, forKey: .showTaskbarPanel)) ?? false
        let interval = (try? c.decodeIfPresent(Int.self, forKey: .refreshIntervalSeconds)) ?? 180
        refreshIntervalSeconds = interval < 30 ? 180 : interval
        themeId = (try? c.decodeIfPresent(String.self, forKey: .themeId)) ?? WidgetThemes.defaultThemeId
        cliLabels = (try? c.decodeIfPresent([String: String].self, forKey: .cliLabels)) ?? [:]
        hiddenClis = (try? c.decodeIfPresent([String].self, forKey: .hiddenClis)) ?? []
    }
}

public enum SettingsService {
    public static var settingsDirectory: URL {
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support")
        return base.appendingPathComponent("CliUsageWidget", isDirectory: true)
    }

    public static var settingsFile: URL { settingsDirectory.appendingPathComponent("settings.json") }

    public static func load(from url: URL = settingsFile) -> WidgetSettings {
        guard let data = try? Data(contentsOf: url),
              let parsed = try? JSONDecoder().decode(WidgetSettings.self, from: data) else {
            return WidgetSettings()
        }
        return parsed
    }

    public static func save(_ settings: WidgetSettings, to url: URL = settingsFile) {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        guard let data = try? encoder.encode(settings) else { return }
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? data.write(to: url, options: .atomic)
    }
}

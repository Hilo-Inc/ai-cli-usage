import Foundation

/// Colors are "#RRGGBB" or "#AARRGGBB" strings, identical to the Windows widget's theme table.
public struct WidgetTheme: Identifiable, Equatable, Sendable {
    public let id: String
    public let name: String
    public let description: String
    public var isDark = true
    public let border: String
    public let surfaceTop: String
    public let surfaceBottom: String
    public let cardBg: String
    public let cardBorder: String
    public let chipBg: String
    public let chipBorder: String
    public let divider: String
    public let track: String
    public let title: String
    public let primaryText: String
    public let secondaryText: String
    public let mutedText: String
    public let iconFg: String
    public let iconHoverBg: String
    public let iconPressedBg: String
    public let iconHoverFg: String
    public let pillBg: String
    public let pillBorder: String
    public let pillFg: String
    public let pillHoverBg: String
    public let pillPressedBg: String
    public let accentPrimary: String
    public let accentSecondary: String
    public let accentSurface: String
    public var warningBar = "#F59E0B"
    public var warningText = "#FBBF24"
    public var dangerBar = "#EF4444"
    public var dangerText = "#F87171"
    public var unknownBar = "#475569"
    public var unknownText = "#64748B"
    public var errorBoxBg = "#24EF4444"
    public var errorBoxBorder = "#44EF4444"
    public var errorBoxText = "#FCA5A5"
    public let tooltipBg: String
    public let tooltipFg: String
    public let tooltipBorder: String
    public let previewBg: String
    public let previewCard: String
    public let previewAccent1: String
    public let previewAccent2: String
}

public enum WidgetThemes {
    public static let defaultThemeId = "glass"

    public static let all: [WidgetTheme] = [
        WidgetTheme(
            id: "glass", name: "Glass", description: "Frosted dark acrylic", isDark: true, border: "#363C45",
            surfaceTop: "#9611131A", surfaceBottom: "#A8151923", cardBg: "#14FFFFFF", cardBorder: "#1EFFFFFF",
            chipBg: "#16FFFFFF", chipBorder: "#24FFFFFF", divider: "#16FFFFFF", track: "#22FFFFFF",
            title: "#F8FAFC", primaryText: "#F1F5F9", secondaryText: "#CBD5E1", mutedText: "#828CA0",
            iconFg: "#B4BDD0", iconHoverBg: "#24FFFFFF", iconPressedBg: "#36FFFFFF", iconHoverFg: "#FFFFFFFF",
            pillBg: "#18FFFFFF", pillBorder: "#26FFFFFF", pillFg: "#CBD5E1", pillHoverBg: "#2AFFFFFF",
            pillPressedBg: "#38FFFFFF", accentPrimary: "#60A5FA", accentSecondary: "#34D399",
            accentSurface: "#2C60A5FA", tooltipBg: "#F21A1D27", tooltipFg: "#F1F5F9", tooltipBorder: "#33FFFFFF",
            previewBg: "#181C26", previewCard: "#2A3040", previewAccent1: "#60A5FA", previewAccent2: "#34D399"),
        WidgetTheme(
            id: "frost", name: "Frost", description: "Light frosted glass", isDark: false, border: "#CBD5E1",
            surfaceTop: "#62F4F8FF", surfaceBottom: "#76E4EDF8", cardBg: "#4CFFFFFF", cardBorder: "#260F172A",
            chipBg: "#58FFFFFF", chipBorder: "#240F172A", divider: "#1F0F172A", track: "#1E0F172A",
            title: "#0F172A", primaryText: "#0F172A", secondaryText: "#1E293B", mutedText: "#475569",
            iconFg: "#334155", iconHoverBg: "#180F172A", iconPressedBg: "#280F172A", iconHoverFg: "#0F172A",
            pillBg: "#58FFFFFF", pillBorder: "#280F172A", pillFg: "#0F172A", pillHoverBg: "#8CFFFFFF",
            pillPressedBg: "#240F172A", accentPrimary: "#2563EB", accentSecondary: "#059669",
            accentSurface: "#242563EB", warningBar: "#D97706", warningText: "#B45309", dangerBar: "#DC2626",
            dangerText: "#B91C1C", unknownBar: "#94A3B8", unknownText: "#64748B", errorBoxBg: "#1EDC2626",
            errorBoxBorder: "#44DC2626", errorBoxText: "#991B1B", tooltipBg: "#F5FFFFFF", tooltipFg: "#0F172A",
            tooltipBorder: "#330F172A", previewBg: "#E9F0FA", previewCard: "#FFFFFF", previewAccent1: "#2563EB",
            previewAccent2: "#059669"),
        WidgetTheme(
            id: "tokyo", name: "Tokyo Night", description: "Indigo storm & neon", isDark: true,
            border: "#414868", surfaceTop: "#EA1A1B26", surfaceBottom: "#F216161E", cardBg: "#CC24283B",
            cardBorder: "#4A567C", chipBg: "#CC24283B", chipBorder: "#414868", divider: "#3B4261",
            track: "#2F3549", title: "#C0CAF5", primaryText: "#C0CAF5", secondaryText: "#A9B1D6",
            mutedText: "#737AA2", iconFg: "#9AA5CE", iconHoverBg: "#2E7AA2F7", iconPressedBg: "#447AA2F7",
            iconHoverFg: "#C0CAF5", pillBg: "#267AA2F7", pillBorder: "#4D7AA2F7", pillFg: "#C0CAF5",
            pillHoverBg: "#3D7AA2F7", pillPressedBg: "#557AA2F7", accentPrimary: "#7AA2F7",
            accentSecondary: "#BB9AF7", accentSurface: "#337AA2F7", warningBar: "#E0AF68",
            warningText: "#E0AF68", dangerBar: "#F7768E", dangerText: "#F7768E", tooltipBg: "#F51A1B26",
            tooltipFg: "#C0CAF5", tooltipBorder: "#414868", previewBg: "#1A1B26", previewCard: "#24283B",
            previewAccent1: "#7AA2F7", previewAccent2: "#BB9AF7"),
        WidgetTheme(
            id: "cyberpunk", name: "Cyberpunk", description: "Synthwave neon grid", isDark: true,
            border: "#FF2A85", surfaceTop: "#ED0E0717", surfaceBottom: "#F4170B28", cardBg: "#BB1B102E",
            cardBorder: "#66FF2A85", chipBg: "#CC1E1233", chipBorder: "#5500F0FF", divider: "#38FF2A85",
            track: "#302348", title: "#00F0FF", primaryText: "#FDF2FF", secondaryText: "#E2C6F5",
            mutedText: "#9B7AB8", iconFg: "#D98EFF", iconHoverBg: "#30FF2A85", iconPressedBg: "#48FF2A85",
            iconHoverFg: "#00F0FF", pillBg: "#28FF2A85", pillBorder: "#77FF2A85", pillFg: "#FFE4F2",
            pillHoverBg: "#44FF2A85", pillPressedBg: "#5EFF2A85", accentPrimary: "#00F0FF",
            accentSecondary: "#FF2A85", accentSurface: "#3000F0FF", warningBar: "#FCEE0A",
            warningText: "#FCEE0A", dangerBar: "#FF2A85", dangerText: "#FF5CA8", errorBoxBg: "#2EFF2A85",
            errorBoxBorder: "#77FF2A85", errorBoxText: "#FF99C8", tooltipBg: "#F5120820", tooltipFg: "#FDF2FF",
            tooltipBorder: "#88FF2A85", previewBg: "#0E0717", previewCard: "#1E1133", previewAccent1: "#00F0FF",
            previewAccent2: "#FF2A85"),
        WidgetTheme(
            id: "forest", name: "Forest", description: "Deep pine & moss", isDark: true, border: "#2F5442",
            surfaceTop: "#E80E1B15", surfaceBottom: "#F20A1410", cardBg: "#B8162820", cardBorder: "#4434D399",
            chipBg: "#C4182B22", chipBorder: "#3C34D399", divider: "#2834D399", track: "#243B30",
            title: "#ECFDF5", primaryText: "#E2F7EC", secondaryText: "#B8DEC9", mutedText: "#77A38C",
            iconFg: "#95C4AB", iconHoverBg: "#2834D399", iconPressedBg: "#4034D399", iconHoverFg: "#ECFDF5",
            pillBg: "#2234D399", pillBorder: "#4434D399", pillFg: "#D1FAE5", pillHoverBg: "#3634D399",
            pillPressedBg: "#4E34D399", accentPrimary: "#34D399", accentSecondary: "#A3E635",
            accentSurface: "#2D34D399", warningBar: "#FBBF24", warningText: "#FCD34D", dangerBar: "#F87171",
            dangerText: "#FCA5A5", tooltipBg: "#F50D1A14", tooltipFg: "#ECFDF5", tooltipBorder: "#4434D399",
            previewBg: "#0E1B15", previewCard: "#172B21", previewAccent1: "#34D399", previewAccent2: "#A3E635"),
        WidgetTheme(
            id: "ocean", name: "Ocean", description: "Abyssal teal & aqua", isDark: true, border: "#1E5570",
            surfaceTop: "#E4081A28", surfaceBottom: "#F005121E", cardBg: "#B50F293D", cardBorder: "#4438BDF8",
            chipBg: "#C4112E44", chipBorder: "#3C38BDF8", divider: "#2638BDF8", track: "#1B3B52",
            title: "#F0F9FF", primaryText: "#E0F2FE", secondaryText: "#BAE6FD", mutedText: "#6EA4BF",
            iconFg: "#8DC7E3", iconHoverBg: "#2838BDF8", iconPressedBg: "#4038BDF8", iconHoverFg: "#F0F9FF",
            pillBg: "#2238BDF8", pillBorder: "#4838BDF8", pillFg: "#E0F2FE", pillHoverBg: "#3638BDF8",
            pillPressedBg: "#4E38BDF8", accentPrimary: "#38BDF8", accentSecondary: "#2DD4BF",
            accentSurface: "#2E38BDF8", tooltipBg: "#F5081A28", tooltipFg: "#F0F9FF", tooltipBorder: "#4438BDF8",
            previewBg: "#081A28", previewCard: "#102C40", previewAccent1: "#38BDF8", previewAccent2: "#2DD4BF"),
        WidgetTheme(
            id: "sunset", name: "Sunset", description: "Warm dusk & coral", isDark: true, border: "#6B384A",
            surfaceTop: "#EA201321", surfaceBottom: "#F22A161E", cardBg: "#BC341D2A", cardBorder: "#44FB923C",
            chipBg: "#C438202D", chipBorder: "#3CFB923C", divider: "#28FB923C", track: "#472736",
            title: "#FFF7ED", primaryText: "#FFEDD5", secondaryText: "#F7C9B6", mutedText: "#B3848F",
            iconFg: "#DBA8A8", iconHoverBg: "#28FB923C", iconPressedBg: "#42FB923C", iconHoverFg: "#FFF7ED",
            pillBg: "#24FB923C", pillBorder: "#48FB923C", pillFg: "#FFEDD5", pillHoverBg: "#38FB923C",
            pillPressedBg: "#4EFB923C", accentPrimary: "#FB923C", accentSecondary: "#F472B6",
            accentSurface: "#30FB923C", tooltipBg: "#F5221321", tooltipFg: "#FFF7ED", tooltipBorder: "#48FB923C",
            previewBg: "#201321", previewCard: "#361E2B", previewAccent1: "#FB923C", previewAccent2: "#F472B6"),
        WidgetTheme(
            id: "nord", name: "Nord", description: "Arctic polar night", isDark: true, border: "#4C566A",
            surfaceTop: "#EC2E3440", surfaceBottom: "#F4242933", cardBg: "#CC3B4252", cardBorder: "#4C566A",
            chipBg: "#CC3B4252", chipBorder: "#4C566A", divider: "#434C5E", track: "#434C5E", title: "#ECEFF4",
            primaryText: "#E5E9F0", secondaryText: "#D8DEE9", mutedText: "#8C98AD", iconFg: "#B4BFCE",
            iconHoverBg: "#2C88C0D0", iconPressedBg: "#4488C0D0", iconHoverFg: "#ECEFF4", pillBg: "#2688C0D0",
            pillBorder: "#4888C0D0", pillFg: "#ECEFF4", pillHoverBg: "#3A88C0D0", pillPressedBg: "#5088C0D0",
            accentPrimary: "#88C0D0", accentSecondary: "#A3BE8C", accentSurface: "#3088C0D0",
            warningBar: "#EBCB8B", warningText: "#EBCB8B", dangerBar: "#BF616A", dangerText: "#D08770",
            tooltipBg: "#F52E3440", tooltipFg: "#ECEFF4", tooltipBorder: "#4C566A", previewBg: "#2E3440",
            previewCard: "#3B4252", previewAccent1: "#88C0D0", previewAccent2: "#A3BE8C"),
    ]

    public static func byId(_ id: String?) -> WidgetTheme {
        guard let id, let match = all.first(where: { $0.id.caseInsensitiveCompare(id) == .orderedSame }) else {
            return all[0]
        }
        return match
    }
}

public struct RGBA: Equatable, Sendable {
    public let red, green, blue, alpha: Double

    public init(hex: String) {
        var digits = hex.trimmingCharacters(in: .whitespaces)
        if digits.hasPrefix("#") { digits.removeFirst() }
        let value = UInt64(digits, radix: 16) ?? 0
        let hasAlpha = digits.count == 8
        alpha = hasAlpha ? Double((value >> 24) & 0xFF) / 255 : 1
        red = Double((value >> 16) & 0xFF) / 255
        green = Double((value >> 8) & 0xFF) / 255
        blue = Double(value & 0xFF) / 255
    }
}

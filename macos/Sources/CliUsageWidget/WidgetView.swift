import CliUsageCore
import SwiftUI

struct WidgetView: View {
    static let width: CGFloat = 344
    static let cornerRadius: CGFloat = 14

    @ObservedObject var store: WidgetStore
    var onHeightChange: (CGFloat) -> Void = { _ in }

    var body: some View {
        let theme = store.theme
        let shape = RoundedRectangle(cornerRadius: Self.cornerRadius, style: .continuous)

        VStack(alignment: .leading, spacing: 0) {
            HeaderView(store: store).padding(.bottom, 8)

            if store.isSettingsOpen {
                SettingsPanelView(store: store)
            } else if store.isSessionsOpen {
                SessionsView(store: store)
            } else if store.settings.isCollapsed {
                CompactStripView(store: store).padding(.bottom, 4)
            } else {
                CardsView(store: store)
            }

            FooterView(store: store).padding(.horizontal, 2).padding(.top, 6)
        }
        .padding(EdgeInsets(top: 11, leading: 14, bottom: 10, trailing: 14))
        .frame(width: Self.width, alignment: .leading)
        .background(LinearGradient(colors: [Color(hex: theme.surfaceTop), Color(hex: theme.surfaceBottom)],
                                   startPoint: .topLeading, endPoint: .bottomTrailing))
        .clipShape(shape)
        .overlay(shape.strokeBorder(Color(hex: theme.border), lineWidth: 1))
        .fixedSize(horizontal: false, vertical: true)
        .background(GeometryReader { proxy in
            Color.clear.preference(key: HeightKey.self, value: proxy.size.height)
        })
        .onPreferenceChange(HeightKey.self, perform: onHeightChange)
        .frame(maxHeight: .infinity, alignment: .top)
    }
}

private struct HeightKey: PreferenceKey {
    static var defaultValue: CGFloat = 0
    static func reduce(value: inout CGFloat, nextValue: () -> CGFloat) { value = max(value, nextValue()) }
}

// MARK: - Header & footer

private struct HeaderView: View {
    @ObservedObject var store: WidgetStore

    var body: some View {
        let theme = store.theme
        let settings = store.settings

        HStack(spacing: 0) {
            VStack(alignment: .leading, spacing: 2) {
                Capsule().fill(Color(hex: "#E08256")).frame(width: 12, height: 2.5)
                Capsule().fill(Color(hex: "#10B981")).frame(width: 15, height: 2.5)
                Capsule().fill(Color(hex: "#5B9BFF")).frame(width: 14, height: 2.5)
            }
            .padding(.trailing, 9)

            HeaderTab(title: "Usage", isActive: !store.isSessionsOpen, theme: theme, tip: "Usage of each CLI",
                      action: store.showUsage)
                .padding(.trailing, 9)
            HeaderTab(title: "Sessions", isActive: store.isSessionsOpen, theme: theme,
                      tip: "Saved sessions you can resume", action: store.showSessions)

            Spacer(minLength: 4)

            if store.isSessionsOpen {
                IconButton(symbol: "arrow.clockwise", theme: theme, tip: "Find sessions again",
                           action: store.reloadSessions)
            } else {
                PillButton(title: settings.showUsedInsteadOfRemaining ? "Used" : "Left", theme: theme,
                           tip: settings.showUsedInsteadOfRemaining
                               ? "Showing % used — click to show % remaining"
                               : "Showing % remaining — click to show % used",
                           action: store.toggleShowUsed)
                    .padding(.trailing, 3)

                IconButton(symbol: "arrow.clockwise", theme: theme, tip: "Refresh now", disabled: store.isRefreshing) {
                    Task { await store.refresh() }
                }
            }

            switch settings.pinMode {
            case .float:
                IconButton(symbol: "pin", theme: theme, tip: "Float mode (click to switch to Always on Top)",
                           action: store.cyclePinMode)
            case .topMost:
                IconButton(symbol: "pin.fill", theme: theme, tint: Color(hex: theme.accentPrimary),
                           tip: "Always on Top (click to switch to Pin to Desktop)", action: store.cyclePinMode)
            case .desktop:
                IconButton(symbol: "menubar.dock.rectangle", theme: theme, tint: Color(hex: theme.accentSecondary),
                           tip: "Pinned to Desktop (click to switch to Float)", action: store.cyclePinMode)
            }

            IconButton(symbol: "gearshape", theme: theme,
                       tint: store.isSettingsOpen ? Color(hex: theme.accentPrimary) : nil,
                       tip: store.isSettingsOpen ? "Close Settings" : "Settings & Themes") {
                store.isSettingsOpen.toggle()
            }

            let canExpand = settings.isCollapsed && !store.isSessionsOpen
            IconButton(symbol: canExpand ? "chevron.down" : "chevron.up", theme: theme,
                       tip: canExpand ? "Expand cards" : "Collapse to compact strip",
                       action: store.toggleCollapsed)

            IconButton(symbol: "xmark", theme: theme, tip: "Hide (reopen from the menu bar icon)", action: store.hide)
        }
    }
}

/// "Usage" and "Sessions" in the header; the open view's name is the bright one.
private struct HeaderTab: View {
    let title: String
    let isActive: Bool
    let theme: WidgetTheme
    let tip: String
    let action: () -> Void

    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            Text(title)
                .font(.system(size: 13, weight: .semibold))
                .foregroundColor(Color(hex: isActive ? theme.title : (hovering ? theme.secondaryText : theme.mutedText)))
                .fixedSize()
                .frame(height: 26)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHoverAlways { hovering = $0 }
        .tip(isActive ? nil : tip, theme: theme)
        .accessibilityAddTraits(isActive ? .isSelected : [])
    }
}

private struct FooterView: View {
    @ObservedObject var store: WidgetStore
    @State private var hovering = false

    var body: some View {
        let theme = store.theme
        let (label, color): (String, String) = {
            switch store.settings.pinMode {
            case .float: return ("Float", theme.mutedText)
            case .topMost: return ("On Top", theme.accentPrimary)
            case .desktop: return ("Desktop", theme.accentSecondary)
            }
        }()

        HStack {
            Text(store.footerText)
                .font(.system(size: 10.5))
                .foregroundColor(Color(hex: theme.mutedText))
                .lineLimit(1)
            Spacer()
            Button(action: store.cyclePinMode) {
                Text(label)
                    .font(.system(size: 10.5))
                    .foregroundColor(Color(hex: color))
                    .opacity(hovering ? 0.75 : 1)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .onHoverAlways { hovering = $0 }
            .tip("Click to cycle pin mode (Float / On Top / Desktop)", theme: theme)
        }
    }
}

// MARK: - Buttons

struct IconButton: View {
    let symbol: String
    let theme: WidgetTheme
    var tint: Color?
    let tip: String
    var disabled = false
    let action: () -> Void

    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 11.5, weight: .medium))
                .frame(width: 24, height: 26)
                .contentShape(Rectangle())
        }
        .buttonStyle(SurfaceButtonStyle(
            hovering: hovering, radius: 6,
            foreground: tint ?? Color(hex: hovering ? theme.iconHoverFg : theme.iconFg),
            background: .clear, hoverBackground: Color(hex: theme.iconHoverBg),
            pressedBackground: Color(hex: theme.iconPressedBg), border: nil))
        .opacity(disabled ? 0.45 : 1)
        .disabled(disabled)
        .onHoverAlways { hovering = $0 }
        .tip(tip, theme: theme)
    }
}

/// Rounded header pill ("Left"/"Used", "Done").
struct PillButton: View {
    let title: String
    let theme: WidgetTheme
    var tip: String?
    var height: CGFloat = 22
    var fontSize: CGFloat = 10.5
    let action: () -> Void

    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            Text(title)
                .font(.system(size: fontSize, weight: .semibold))
                .padding(.horizontal, 8)
                .frame(height: height)
                .contentShape(Rectangle())
        }
        .buttonStyle(SurfaceButtonStyle(
            hovering: hovering, radius: height / 2,
            foreground: Color(hex: hovering ? theme.iconHoverFg : theme.pillFg),
            background: Color(hex: theme.pillBg), hoverBackground: Color(hex: theme.pillHoverBg),
            pressedBackground: Color(hex: theme.pillPressedBg), border: Color(hex: theme.pillBorder)))
        .onHoverAlways { hovering = $0 }
        .tip(tip, theme: theme)
    }
}

/// Squarer option pill used in the settings panel; highlighted when it is the active choice.
struct OptionPill: View {
    let title: String
    let isActive: Bool
    let theme: WidgetTheme
    var tip: String?
    var disabled = false
    var minWidth: CGFloat?
    let action: () -> Void

    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            Text(title)
                .font(.system(size: 10.5, weight: isActive ? .semibold : .medium))
                .padding(.horizontal, 8)
                .padding(.vertical, 3.5)
                .frame(minWidth: minWidth)
                .contentShape(Rectangle())
        }
        .buttonStyle(SurfaceButtonStyle(
            hovering: hovering, radius: 7,
            foreground: Color(hex: isActive ? theme.primaryText : (hovering ? theme.iconHoverFg : theme.pillFg)),
            background: Color(hex: isActive ? theme.accentSurface : theme.pillBg),
            hoverBackground: Color(hex: isActive ? theme.accentSurface : theme.pillHoverBg),
            pressedBackground: Color(hex: theme.pillPressedBg),
            border: Color(hex: isActive ? theme.accentPrimary : theme.pillBorder)))
        .opacity(disabled ? 0.5 : 1)
        .disabled(disabled)
        .onHoverAlways { hovering = $0 }
        .tip(tip, theme: theme)
    }
}

private struct SurfaceButtonStyle: ButtonStyle {
    let hovering: Bool
    let radius: CGFloat
    let foreground: Color
    let background: Color
    let hoverBackground: Color
    let pressedBackground: Color
    let border: Color?

    func makeBody(configuration: Configuration) -> some View {
        let shape = RoundedRectangle(cornerRadius: radius, style: .continuous)
        configuration.label
            .foregroundColor(foreground)
            .background(shape.fill(configuration.isPressed ? pressedBackground : (hovering ? hoverBackground : background)))
            .overlay(shape.strokeBorder(border ?? .clear, lineWidth: border == nil ? 0 : 1))
    }
}

// MARK: - Cards

struct CardSurface<Content: View>: View {
    let theme: WidgetTheme
    var insets = EdgeInsets(top: 9, leading: 12, bottom: 10, trailing: 12)
    @ViewBuilder var content: Content

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 10, style: .continuous)
        content
            .padding(insets)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(shape.fill(Color(hex: theme.cardBg)))
            .overlay(shape.strokeBorder(Color(hex: theme.cardBorder), lineWidth: 1))
    }
}

private struct CardsView: View {
    @ObservedObject var store: WidgetStore

    var body: some View {
        let theme = store.theme
        VStack(spacing: 8) {
            if !store.hasLoaded {
                CardSurface(theme: theme, insets: EdgeInsets(top: 16, leading: 14, bottom: 16, trailing: 14)) {
                    Text("Checking installed CLIs…")
                        .font(.system(size: 12))
                        .foregroundColor(Color(hex: theme.mutedText))
                        .frame(maxWidth: .infinity)
                }
            } else if store.visibleReports.isEmpty {
                CardSurface(theme: theme, insets: EdgeInsets(top: 14, leading: 14, bottom: 14, trailing: 14)) {
                    Text(store.emptyMessage)
                        .font(.system(size: 11.5))
                        .foregroundColor(Color(hex: theme.mutedText))
                        .fixedSize(horizontal: false, vertical: true)
                }
            } else {
                ForEach(store.visibleReports) { report in
                    CliCard(report: report, name: store.fullName(report), theme: theme,
                            showUsed: store.settings.showUsedInsteadOfRemaining, now: store.now)
                }
            }
        }
    }
}

private struct CliCard: View {
    let report: CliUsageReport
    let name: String
    let theme: WidgetTheme
    let showUsed: Bool
    let now: Date

    var body: some View {
        let accent = Color(hex: report.accentHex)

        CardSurface(theme: theme) {
            VStack(alignment: .leading, spacing: 0) {
                HStack(spacing: 0) {
                    Circle().fill(accent).frame(width: 7.5, height: 7.5).padding(.trailing, 7)
                    Text(name)
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundColor(Color(hex: theme.title))
                        .lineLimit(1)
                    if !report.planBadge.isEmpty {
                        Text(report.planBadge)
                            .font(.system(size: 10, weight: .semibold))
                            .foregroundColor(accent)
                            .padding(.horizontal, 5.5)
                            .padding(.vertical, 1.5)
                            .background(RoundedRectangle(cornerRadius: 4, style: .continuous).fill(accent.opacity(0.15)))
                            .padding(.leading, 7)
                    }
                    Spacer(minLength: 6)
                    Text(report.sourceLabel)
                        .font(.system(size: 10))
                        .foregroundColor(Color(hex: theme.mutedText))
                        .lineLimit(1)
                }
                .padding(.bottom, 7)

                if !report.isSuccess {
                    let box = RoundedRectangle(cornerRadius: 6, style: .continuous)
                    Text(report.errorMessage ?? "Unable to fetch usage")
                        .font(.system(size: 11))
                        .foregroundColor(Color(hex: theme.errorBoxText))
                        .fixedSize(horizontal: false, vertical: true)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 5)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(box.fill(Color(hex: theme.errorBoxBg)))
                        .overlay(box.strokeBorder(Color(hex: theme.errorBoxBorder), lineWidth: 1))
                } else {
                    ForEach(Array(report.groups.enumerated()), id: \.offset) { index, group in
                        if index > 0 {
                            Rectangle().fill(Color(hex: theme.divider)).frame(height: 1)
                                .padding(.top, 7).padding(.bottom, 6)
                        }
                        if let name = group.groupName, !name.isEmpty {
                            Text(name.uppercased())
                                .font(.system(size: 9.5, weight: .semibold))
                                .foregroundColor(Color(hex: theme.mutedText))
                                .padding(.bottom, 5)
                        }
                        QuotaRow(window: group.fiveHour, accent: accent, extraTooltip: nil,
                                 theme: theme, showUsed: showUsed, now: now)
                            .padding(.bottom, 7)
                        QuotaRow(window: group.weekly, accent: accent, extraTooltip: report.extraTooltip,
                                 theme: theme, showUsed: showUsed, now: now)
                    }
                }
            }
        }
    }
}

private struct QuotaRow: View {
    let window: QuotaWindow
    let accent: Color
    let extraTooltip: String?
    let theme: WidgetTheme
    let showUsed: Bool
    let now: Date

    private var barColor: Color {
        if !window.isKnown { return Color(hex: theme.unknownBar) }
        if window.remainingPercent <= 15 { return Color(hex: theme.dangerBar) }
        if window.remainingPercent <= 35 { return Color(hex: theme.warningBar) }
        return accent
    }

    private var percentColor: Color {
        if !window.isKnown { return Color(hex: theme.unknownText) }
        if window.remainingPercent <= 15 { return Color(hex: theme.dangerText) }
        if window.remainingPercent <= 35 { return Color(hex: theme.warningText) }
        return Color(hex: theme.primaryText)
    }

    private var tooltip: String {
        guard window.isKnown else { return "\(window.label)\nData unavailable" }
        var text = "\(window.label)\n\(Fmt.oneDecimal(window.remainingPercent))% remaining · "
            + "\(Fmt.oneDecimal(window.usedPercent))% used\n\(window.resetLocalTime(now: now))"
        if let extraTooltip, !extraTooltip.isEmpty { text += "\n" + extraTooltip }
        return text
    }

    var body: some View {
        let displayed = showUsed ? window.usedPercent : window.remainingPercent
        let fraction = window.isKnown ? min(max(displayed / 100, 0), 1) : 0

        VStack(spacing: 3.5) {
            HStack(spacing: 0) {
                Text(window.label)
                    .font(.system(size: 11.5))
                    .foregroundColor(Color(hex: theme.secondaryText))
                Spacer(minLength: 6)
                Text(window.resetCountdown(now: now))
                    .font(.system(size: 10.5))
                    .foregroundColor(Color(hex: theme.mutedText))
                    .padding(.trailing, 8)
                Text(window.isKnown ? "\(Fmt.whole(displayed))%" : "—")
                    .font(.system(size: 12, weight: .semibold))
                    .monospacedDigit()
                    .foregroundColor(percentColor)
                    .frame(width: 46, alignment: .trailing)
            }

            GeometryReader { proxy in
                ZStack(alignment: .leading) {
                    Capsule().fill(Color(hex: theme.track))
                    if fraction > 0.001 {
                        Capsule().fill(barColor).frame(width: max(5.5, proxy.size.width * fraction))
                    }
                }
            }
            .frame(height: 5.5)
        }
        .contentShape(Rectangle())
        .tip(tooltip, theme: theme)
    }
}

// MARK: - Compact strip

private struct CompactStripView: View {
    @ObservedObject var store: WidgetStore

    var body: some View {
        let theme = store.theme
        let showUsed = store.settings.showUsedInsteadOfRemaining

        if store.visibleReports.isEmpty {
            Text(store.hasLoaded ? store.emptyMessage : "Checking installed CLIs…")
                .fixedSize(horizontal: false, vertical: true)
                .font(.system(size: 11))
                .foregroundColor(Color(hex: theme.mutedText))
                .frame(maxWidth: .infinity, alignment: .leading)
        } else {
            FlowLayout(spacing: 6, lineSpacing: 4) {
                ForEach(store.visibleReports) { report in
                    CompactChip(report: report, fullName: store.fullName(report), shortName: store.shortName(report),
                                theme: theme, showUsed: showUsed)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}

private struct CompactChip: View {
    let report: CliUsageReport
    let fullName: String
    let shortName: String
    let theme: WidgetTheme
    let showUsed: Bool

    private func value(_ window: QuotaWindow) -> Double { showUsed ? window.usedPercent : window.remainingPercent }

    private var summary: (text: String, tooltip: String) {
        guard report.isSuccess,
              let worst5h = report.groups.map(\.fiveHour).min(by: { $0.remainingPercent < $1.remainingPercent }),
              let worstWeek = report.groups.map(\.weekly).min(by: { $0.remainingPercent < $1.remainingPercent }) else {
            return ("err", "\(fullName): \(report.errorMessage ?? "Error")")
        }

        var lines = ["\(fullName) (\(showUsed ? "% used" : "% left"))"]
        for group in report.groups {
            let prefix = (group.groupName?.isEmpty ?? true) ? "" : "\(group.groupName!): "
            lines.append("\(prefix)5h \(Fmt.oneDecimal(value(group.fiveHour)))% · Weekly \(Fmt.oneDecimal(value(group.weekly)))%")
        }
        return ("\(Fmt.whole(value(worst5h)))% / \(Fmt.whole(value(worstWeek)))%", lines.joined(separator: "\n"))
    }

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 7, style: .continuous)
        HStack(spacing: 0) {
            Circle().fill(Color(hex: report.accentHex)).frame(width: 6, height: 6).padding(.trailing, 5)
            Text(shortName + " ")
                .font(.system(size: 11))
                .foregroundColor(Color(hex: theme.secondaryText))
            Text(summary.text)
                .font(.system(size: 11, weight: .semibold))
                .monospacedDigit()
                .foregroundColor(Color(hex: theme.primaryText))
        }
        .padding(EdgeInsets(top: 4, leading: 7, bottom: 4, trailing: 8))
        .background(shape.fill(Color(hex: theme.chipBg)))
        .overlay(shape.strokeBorder(Color(hex: theme.chipBorder), lineWidth: 1))
        .tip(summary.tooltip, theme: theme)
    }
}

// MARK: - Settings panel

private struct SettingsPanelView: View {
    @ObservedObject var store: WidgetStore

    var body: some View {
        let theme = store.theme
        let settings = store.settings
        let themes = WidgetThemes.all

        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text("THEMES")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundColor(Color(hex: theme.mutedText))
                Spacer()
                PillButton(title: "Done", theme: theme, height: 20, fontSize: 10) { store.isSettingsOpen = false }
            }
            .padding(.horizontal, 2)
            .padding(.bottom, 6)

            VStack(spacing: 6) {
                ForEach(Array(stride(from: 0, to: themes.count, by: 2)), id: \.self) { start in
                    HStack(spacing: 6) {
                        ForEach(themes[start..<min(start + 2, themes.count)]) { candidate in
                            ThemeTile(candidate: candidate, current: theme) { store.setTheme(candidate.id) }
                        }
                    }
                }
            }
            .padding(.bottom, 8)

            CardSurface(theme: theme, insets: EdgeInsets(top: 9, leading: 11, bottom: 10, trailing: 11)) {
                VStack(spacing: 6) {
                    PrefRow(label: "Display", theme: theme) {
                        OptionPill(title: "% Left", isActive: !settings.showUsedInsteadOfRemaining, theme: theme) {
                            store.setShowUsed(false)
                        }
                        OptionPill(title: "% Used", isActive: settings.showUsedInsteadOfRemaining, theme: theme) {
                            store.setShowUsed(true)
                        }
                    }
                    PrefRow(label: "Layout", theme: theme) {
                        OptionPill(title: "Cards", isActive: !settings.isCollapsed, theme: theme) { store.setCollapsed(false) }
                        OptionPill(title: "Compact", isActive: settings.isCollapsed, theme: theme) { store.setCollapsed(true) }
                    }
                    PrefRow(label: "Pin Mode", theme: theme) {
                        OptionPill(title: "Float", isActive: settings.pinMode == .float, theme: theme) { store.setPinMode(.float) }
                        OptionPill(title: "On Top", isActive: settings.pinMode == .topMost, theme: theme) { store.setPinMode(.topMost) }
                        OptionPill(title: "Desktop", isActive: settings.pinMode == .desktop, theme: theme) { store.setPinMode(.desktop) }
                    }
                    PrefRow(label: "Refresh", theme: theme) {
                        ForEach(WidgetStore.refreshIntervals, id: \.seconds) { interval in
                            OptionPill(title: interval.short, isActive: settings.refreshIntervalSeconds == interval.seconds,
                                       theme: theme) { store.setRefreshInterval(interval.seconds) }
                        }
                    }

                    PrefRow(label: "Terminal", theme: theme) {
                        ForEach(store.terminals, id: \.self) { choice in
                            OptionPill(title: choice.rawValue, isActive: store.terminalChoice == choice, theme: theme,
                                       tip: "Resume sessions in \(choice.rawValue)") { store.setTerminal(choice) }
                        }
                    }

                    SettingsDivider(theme: theme)

                    ForEach(store.reports) { report in
                        let isVisible = settings.isVisible(report.cliId)
                        PrefRow(label: report.shortName, theme: theme) {
                            LabelField(cliId: report.cliId, initial: settings.label(for: report.cliId) ?? "",
                                       theme: theme, tip: "Your own name for \(report.displayName). Leave empty for the default.") {
                                store.setLabel($0, for: report.cliId)
                            }
                            OptionPill(title: isVisible ? "Visible" : "Hidden", isActive: isVisible, theme: theme,
                                       tip: isVisible ? "Hide \(report.shortName)" : "Show \(report.shortName)",
                                       minWidth: 58) { store.toggleVisible(report.cliId) }
                        }
                    }

                    if !store.reports.isEmpty { SettingsDivider(theme: theme) }

                    HStack {
                        OptionPill(title: "Start at Login: \(store.autoStartEnabled ? "On" : "Off")",
                                   isActive: store.autoStartEnabled, theme: theme,
                                   tip: LoginItem.isAvailable ? nil : "Available when running the packaged CliUsageWidget.app",
                                   disabled: !LoginItem.isAvailable, action: store.toggleAutoStart)
                        Spacer()
                        OptionPill(title: "Reset Pos", isActive: false, theme: theme,
                                   tip: "Snap widget back to the default screen corner", action: store.resetPosition)
                    }
                }
            }
        }
    }
}

private struct SettingsDivider: View {
    let theme: WidgetTheme

    var body: some View {
        Rectangle().fill(Color(hex: theme.divider)).frame(height: 1).padding(.top, 5).padding(.bottom, 1)
    }
}

/// Renames a CLI everywhere while typing. Empty means the default name.
private struct LabelField: View {
    static let maxLength = 20

    let cliId: String
    let theme: WidgetTheme
    let tip: String
    let onChange: (String) -> Void

    // Held locally so that trimming the saved value does not eat spaces as they are typed.
    @State private var text: String

    init(cliId: String, initial: String, theme: WidgetTheme, tip: String, onChange: @escaping (String) -> Void) {
        self.cliId = cliId
        self.theme = theme
        self.tip = tip
        self.onChange = onChange
        _text = State(initialValue: initial)
    }

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 6, style: .continuous)
        TextField("", text: $text, prompt: Text("Custom name").foregroundColor(Color(hex: theme.mutedText)))
            .textFieldStyle(.plain)
            .font(.system(size: 10.5))
            .foregroundColor(Color(hex: theme.primaryText))
            .padding(.horizontal, 7)
            .padding(.vertical, 3.5)
            .frame(width: 130)
            .background(shape.fill(Color(hex: theme.chipBg)))
            .overlay(shape.strokeBorder(Color(hex: theme.chipBorder), lineWidth: 1))
            .accessibilityLabel("Name for \(cliId)")
            .onChange(of: text) { value in
                if value.count > Self.maxLength {
                    text = String(value.prefix(Self.maxLength))
                } else {
                    onChange(value)
                }
            }
            .tip(tip, theme: theme)
    }
}

private struct PrefRow<Options: View>: View {
    let label: String
    let theme: WidgetTheme
    @ViewBuilder var options: Options

    var body: some View {
        HStack(spacing: 4) {
            Text(label)
                .font(.system(size: 11))
                .foregroundColor(Color(hex: theme.secondaryText))
                .frame(width: 60, alignment: .leading)
            Spacer(minLength: 0)
            options
        }
    }
}

private struct ThemeTile: View {
    let candidate: WidgetTheme
    let current: WidgetTheme
    let action: () -> Void

    @State private var hovering = false

    var body: some View {
        let isSelected = candidate.id == current.id
        let shape = RoundedRectangle(cornerRadius: 9, style: .continuous)
        let fill = isSelected ? current.accentSurface : (hovering ? current.pillHoverBg : current.cardBg)

        Button(action: action) {
            HStack(spacing: 0) {
                VStack(alignment: .leading, spacing: 2.5) {
                    Capsule().fill(Color(hex: candidate.previewAccent1)).frame(width: 17, height: 3)
                    Capsule().fill(Color(hex: candidate.previewAccent2)).frame(width: 20, height: 3)
                    Capsule().fill(Color(hex: candidate.previewCard)).frame(width: 21, height: 2.5)
                }
                .frame(width: 28, height: 22)
                .background(RoundedRectangle(cornerRadius: 5, style: .continuous).fill(Color(hex: candidate.previewBg)))
                .overlay(RoundedRectangle(cornerRadius: 5, style: .continuous)
                    .strokeBorder(Color(hex: candidate.border), lineWidth: 1))
                .padding(.trailing, 8)

                VStack(alignment: .leading, spacing: 1) {
                    Text(candidate.name)
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundColor(Color(hex: current.primaryText))
                    Text(candidate.description)
                        .font(.system(size: 9.5))
                        .foregroundColor(Color(hex: current.mutedText))
                }
                .lineLimit(1)

                Spacer(minLength: 2)

                if isSelected {
                    Image(systemName: "checkmark")
                        .font(.system(size: 9, weight: .bold))
                        .foregroundColor(Color(hex: current.accentPrimary))
                        .frame(maxHeight: .infinity, alignment: .top)
                        .padding(.top, 1)
                }
            }
            .padding(EdgeInsets(top: 7, leading: 8, bottom: 7, trailing: 8))
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(shape.fill(Color(hex: fill)))
            .overlay(shape.strokeBorder(Color(hex: isSelected ? current.accentPrimary : current.cardBorder),
                                        lineWidth: isSelected ? 1.5 : 1))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHoverAlways { hovering = $0 }
    }
}

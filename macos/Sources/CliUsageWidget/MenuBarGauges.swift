import AppKit
import CliUsageCore

/// Draws the usage gauges shown in the menu bar: for each CLI a line of text
/// ("Claude 62% / 80% ››") above a session bar and a weekly bar.
enum MenuBarGauges {
    struct Density: Equatable {
        let useDots: Bool
        let onlyMostUrgent: Bool
    }

    /// Roomiest first. When none fits, the plain icon is shown instead.
    static let densities = [
        Density(useDots: false, onlyMostUrgent: false),
        Density(useDots: true, onlyMostUrgent: false),
        Density(useDots: true, onlyMostUrgent: true),
    ]

    private static let height: CGFloat = 22
    private static let gaugeSpacing: CGFloat = 11
    private static let sideInset: CGFloat = 2
    private static let barHeight: CGFloat = 2.5
    private static let dotSize: CGFloat = 6

    private enum Tone { case neutral, muted, warning, danger }

    private struct Piece {
        let text: String
        let font: NSFont
        let tone: Tone
        let gapBefore: CGFloat
        var width: CGFloat { (text as NSString).size(withAttributes: [.font: font]).width.rounded(.up) }
    }

    private struct Layout {
        let gauge: PanelGauge
        let showsDot: Bool
        let pieces: [Piece]
        var width: CGFloat {
            (showsDot ? dotSize : 0) + pieces.reduce(0) { $0 + $1.gapBefore + $1.width }
        }
    }

    private static func tone(forLeft left: Double?) -> Tone {
        guard let left else { return .muted }
        if left <= 15 { return .danger }
        if left <= 35 { return .warning }
        return .neutral
    }

    private static func layout(_ gauge: PanelGauge, density: Density) -> Layout {
        let regular = NSFont.monospacedDigitSystemFont(ofSize: 9.5, weight: .regular)
        let strong = NSFont.monospacedDigitSystemFont(ofSize: 9.5, weight: .semibold)
        func percent(_ value: Double?) -> String { value.map { "\(Fmt.whole($0))%" } ?? "—" }

        var pieces: [Piece] = []
        if !density.useDots {
            pieces.append(Piece(text: gauge.shortName, font: regular, tone: .neutral, gapBefore: 0))
        }
        pieces.append(Piece(text: percent(gauge.sessionShown), font: strong, tone: tone(forLeft: gauge.sessionLeft), gapBefore: 4))
        pieces.append(Piece(text: "/", font: regular, tone: .muted, gapBefore: 2.5))
        pieces.append(Piece(text: percent(gauge.weeklyShown), font: strong, tone: tone(forLeft: gauge.weeklyLeft), gapBefore: 2.5))
        if !gauge.speedText.isEmpty {
            let speedTone: Tone = gauge.burn.level == .willRunOut ? .danger : (gauge.burn.level == .close ? .warning : .muted)
            pieces.append(Piece(text: gauge.speedText, font: strong, tone: speedTone, gapBefore: 4))
        }
        return Layout(gauge: gauge, showsDot: density.useDots, pieces: pieces)
    }

    /// The image for the menu bar item. Colors are resolved when it is drawn, so the text
    /// follows the menu bar's light or dark appearance rather than the widget theme.
    static func image(gauges: [PanelGauge], density: Density, theme: WidgetTheme) -> NSImage {
        var shown = gauges
        if density.onlyMostUrgent, let urgent = PanelGauge.mostUrgent(gauges) { shown = [urgent] }
        let layouts = shown.map { layout($0, density: density) }

        let contentWidth = layouts.reduce(0) { $0 + $1.width } + gaugeSpacing * CGFloat(max(0, layouts.count - 1))
        let size = NSSize(width: max(18, contentWidth + sideInset * 2), height: height)

        return NSImage(size: size, flipped: false) { _ in
            let isDark = NSAppearance.currentDrawing().bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
            // The theme's warning colors only suit the menu bar when both are light or both are dark.
            let colors = theme.isDark == isDark ? theme : WidgetThemes.byId(isDark ? "glass" : "frost")
            let neutral = NSColor(hex: isDark ? "#F5F5F5" : "#1B1B1B")

            func textColor(_ tone: Tone) -> NSColor {
                switch tone {
                case .neutral: return neutral
                case .muted: return neutral.withAlphaComponent(0.65)
                case .warning: return NSColor(hex: colors.warningText)
                case .danger: return NSColor(hex: colors.dangerText)
                }
            }
            func barColor(forLeft left: Double?, accent: String) -> NSColor {
                switch tone(forLeft: left) {
                case .muted: return NSColor(hex: colors.unknownBar)
                case .danger: return NSColor(hex: colors.dangerBar)
                case .warning: return NSColor(hex: colors.warningBar)
                case .neutral: return NSColor(hex: accent)
                }
            }
            func drawBar(x: CGFloat, y: CGFloat, width: CGFloat, percent: Double?, color: NSColor, alpha: CGFloat) {
                let track = NSRect(x: x, y: y, width: width, height: barHeight)
                neutral.withAlphaComponent(0.2 * alpha).setFill()
                NSBezierPath(roundedRect: track, xRadius: barHeight / 2, yRadius: barHeight / 2).fill()
                guard let percent, percent > 0 else { return }
                color.withAlphaComponent(color.alphaComponent * alpha).setFill()
                let fill = NSRect(x: x, y: y, width: max(2, width * min(percent, 100) / 100), height: barHeight)
                NSBezierPath(roundedRect: fill, xRadius: barHeight / 2, yRadius: barHeight / 2).fill()
            }

            if layouts.isEmpty {
                ("—" as NSString).draw(at: NSPoint(x: sideInset + 3, y: 5),
                                       withAttributes: [.font: NSFont.systemFont(ofSize: 11), .foregroundColor: neutral])
                return true
            }

            var x = sideInset
            for item in layouts {
                let gauge = item.gauge
                let alpha: CGFloat = gauge.isStale ? 0.55 : 1
                var cursor = x

                if item.showsDot {
                    NSColor(hex: gauge.accentHex).withAlphaComponent(alpha).setFill()
                    NSBezierPath(ovalIn: NSRect(x: cursor, y: 12.5, width: dotSize, height: dotSize)).fill()
                    cursor += dotSize
                }
                for piece in item.pieces {
                    cursor += piece.gapBefore
                    let color = textColor(piece.tone)
                    (piece.text as NSString).draw(at: NSPoint(x: cursor, y: 9.5), withAttributes: [
                        .font: piece.font, .foregroundColor: color.withAlphaComponent(color.alphaComponent * alpha),
                    ])
                    cursor += piece.width
                }

                drawBar(x: x, y: 6, width: item.width, percent: gauge.sessionShown,
                        color: barColor(forLeft: gauge.sessionLeft, accent: gauge.accentHex), alpha: alpha)
                drawBar(x: x, y: 2, width: item.width, percent: gauge.weeklyShown,
                        color: barColor(forLeft: gauge.weeklyLeft, accent: gauge.accentHex), alpha: alpha)

                x += item.width + gaugeSpacing
            }
            return true
        }
    }

    /// Three mini quota bars in the Claude / Codex / Antigravity accent colors.
    static func icon() -> NSImage {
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

    /// Renders a gauge image over a menu-bar-like backdrop, for `--snapshot --view menubar`.
    static func writePreview(_ image: NSImage, dark: Bool, to url: URL) throws {
        let scale: CGFloat = 3
        let size = NSSize(width: image.size.width + 16, height: image.size.height + 4)
        guard let rep = NSBitmapImageRep(
            bitmapDataPlanes: nil, pixelsWide: Int(size.width * scale), pixelsHigh: Int(size.height * scale),
            bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
            colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { throw CocoaError(.fileWriteUnknown) }
        rep.size = size

        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
        NSAppearance(named: dark ? .darkAqua : .aqua)?.performAsCurrentDrawingAppearance {
            NSColor(hex: dark ? "#2A2D36" : "#E4E7EC").setFill()
            NSRect(origin: .zero, size: size).fill()
            image.draw(in: NSRect(x: 8, y: 2, width: image.size.width, height: image.size.height))
        }
        NSGraphicsContext.restoreGraphicsState()

        guard let data = rep.representation(using: .png, properties: [:]) else { throw CocoaError(.fileWriteUnknown) }
        try data.write(to: url)
    }
}

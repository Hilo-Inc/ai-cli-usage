import AppKit
import CliUsageCore
import SwiftUI

extension Color {
    init(hex: String) {
        let c = RGBA(hex: hex)
        self.init(.sRGB, red: c.red, green: c.green, blue: c.blue, opacity: c.alpha)
    }
}

extension NSColor {
    convenience init(hex: String) {
        let c = RGBA(hex: hex)
        self.init(srgbRed: c.red, green: c.green, blue: c.blue, alpha: c.alpha)
    }
}

/// Mouse enter/exit tracking that keeps working while the widget's panel is not the key
/// window and the app is in the background, which is the widget's normal state.
struct HoverTracker: NSViewRepresentable {
    var onChange: (Bool) -> Void

    func makeNSView(context: Context) -> TrackingView {
        let view = TrackingView()
        view.onChange = onChange
        return view
    }

    func updateNSView(_ view: TrackingView, context: Context) {
        view.onChange = onChange
    }

    final class TrackingView: NSView {
        var onChange: ((Bool) -> Void)?
        private var inside = false

        // Purely an observer: never intercept clicks meant for the SwiftUI content underneath.
        override func hitTest(_ point: NSPoint) -> NSView? { nil }

        override func updateTrackingAreas() {
            super.updateTrackingAreas()
            trackingAreas.forEach(removeTrackingArea)
            addTrackingArea(NSTrackingArea(
                rect: .zero, options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
        }

        override func mouseEntered(with event: NSEvent) { set(true) }
        override func mouseExited(with event: NSEvent) { set(false) }

        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            if window == nil { set(false) }
        }

        private func set(_ value: Bool) {
            guard inside != value else { return }
            inside = value
            onChange?(value)
        }
    }
}

extension View {
    func onHoverAlways(_ action: @escaping (Bool) -> Void) -> some View {
        overlay(HoverTracker(onChange: action).allowsHitTesting(false))
    }

    func tip(_ text: String?, theme: WidgetTheme) -> some View {
        modifier(TooltipModifier(text: text, theme: theme))
    }
}

private struct TooltipModifier: ViewModifier {
    let text: String?
    let theme: WidgetTheme
    @State private var owner = UUID()

    func body(content: Content) -> some View {
        content.onHoverAlways { inside in
            if inside, let text, !text.isEmpty {
                TooltipController.shared.schedule(owner: owner, text: text, theme: theme)
            } else {
                TooltipController.shared.cancel(owner: owner)
            }
        }
    }
}

/// Themed tooltips. System tooltips neither follow the widget theme nor appear for
/// windows of a background accessory app.
@MainActor
final class TooltipController {
    static let shared = TooltipController()

    private var panel: NSPanel?
    private var pending: DispatchWorkItem?
    private var currentOwner: UUID?

    func schedule(owner: UUID, text: String, theme: WidgetTheme) {
        pending?.cancel()
        currentOwner = owner
        let work = DispatchWorkItem { [weak self] in
            Task { @MainActor in self?.show(text: text, theme: theme) }
        }
        pending = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.55, execute: work)
    }

    func cancel(owner: UUID) {
        guard currentOwner == owner else { return }
        hide()
    }

    func hide() {
        pending?.cancel()
        pending = nil
        currentOwner = nil
        panel?.orderOut(nil)
    }

    private func show(text: String, theme: WidgetTheme) {
        let panel = self.panel ?? makePanel()
        self.panel = panel

        let host = NSHostingView(rootView: TooltipBubble(text: text, theme: theme))
        let size = host.fittingSize
        panel.contentView = host

        let mouse = NSEvent.mouseLocation
        var origin = NSPoint(x: mouse.x + 12, y: mouse.y - 18 - size.height)
        if let screen = NSScreen.screens.first(where: { $0.frame.contains(mouse) })?.visibleFrame {
            origin.x = min(max(origin.x, screen.minX + 4), screen.maxX - size.width - 4)
            if origin.y < screen.minY + 4 { origin.y = mouse.y + 14 }
        }
        panel.setFrame(NSRect(origin: origin, size: size), display: true)
        panel.orderFrontRegardless()
    }

    private func makePanel() -> NSPanel {
        let panel = NSPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel],
                            backing: .buffered, defer: true)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.level = .popUpMenu
        panel.ignoresMouseEvents = true
        panel.hidesOnDeactivate = false
        panel.collectionBehavior = [.canJoinAllSpaces, .transient, .ignoresCycle]
        return panel
    }
}

private struct TooltipBubble: View {
    let text: String
    let theme: WidgetTheme

    var body: some View {
        Text(text)
            .font(.system(size: 11.5))
            .foregroundColor(Color(hex: theme.tooltipFg))
            .multilineTextAlignment(.leading)
            .fixedSize()
            .padding(.horizontal, 10)
            .padding(.vertical, 7)
            .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Color(hex: theme.tooltipBg)))
            .overlay(RoundedRectangle(cornerRadius: 7, style: .continuous)
                .strokeBorder(Color(hex: theme.tooltipBorder), lineWidth: 1))
    }
}

/// Wrapping row layout for the compact chips.
struct FlowLayout: Layout {
    var spacing: CGFloat = 6
    var lineSpacing: CGFloat = 4

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        arrange(width: proposal.width ?? .infinity, subviews: subviews).size
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let frames = arrange(width: bounds.width, subviews: subviews).frames
        for (subview, frame) in zip(subviews, frames) {
            subview.place(at: CGPoint(x: bounds.minX + frame.minX, y: bounds.minY + frame.minY),
                          proposal: ProposedViewSize(frame.size))
        }
    }

    private func arrange(width: CGFloat, subviews: Subviews) -> (size: CGSize, frames: [CGRect]) {
        var frames: [CGRect] = []
        var x: CGFloat = 0, y: CGFloat = 0, lineHeight: CGFloat = 0, maxX: CGFloat = 0
        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if x > 0, x + size.width > width {
                x = 0
                y += lineHeight + lineSpacing
                lineHeight = 0
            }
            frames.append(CGRect(origin: CGPoint(x: x, y: y), size: size))
            x += size.width + spacing
            lineHeight = max(lineHeight, size.height)
            maxX = max(maxX, x - spacing)
        }
        return (CGSize(width: maxX, height: y + lineHeight), frames)
    }
}

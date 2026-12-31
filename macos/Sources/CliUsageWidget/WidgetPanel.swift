import AppKit
import CliUsageCore
import Combine
import SwiftUI

private final class FloatingPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
}

private final class FirstMouseHostingView<Content: View>: NSHostingView<Content> {
    // The widget usually sits in the background; buttons should react to the first click.
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

@MainActor
final class WidgetPanelController: NSObject, NSWindowDelegate {
    let panel: NSPanel
    private let store: WidgetStore
    private let backdrop: NSView
    private var cancellables = Set<AnyCancellable>()
    private var isPlacing = false

    /// `preview` swaps the live blur for a flat backdrop so the widget can be rendered offscreen.
    init(store: WidgetStore, preview: Bool = false) {
        self.store = store

        let initial = NSRect(x: 0, y: 0, width: WidgetView.width, height: 220)
        panel = FloatingPanel(contentRect: initial, styleMask: [.borderless, .nonactivatingPanel],
                              backing: .buffered, defer: false)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.hidesOnDeactivate = false
        panel.isMovableByWindowBackground = true
        panel.becomesKeyOnlyIfNeeded = true
        panel.isReleasedWhenClosed = false
        panel.animationBehavior = .none
        panel.title = "CLI Usage Widget"

        if preview {
            let flat = NSView(frame: initial)
            flat.wantsLayer = true
            flat.layer?.cornerRadius = WidgetView.cornerRadius
            flat.layer?.cornerCurve = .continuous
            backdrop = flat
        } else {
            let blur = NSVisualEffectView(frame: initial)
            blur.blendingMode = .behindWindow
            blur.state = .active
            blur.maskImage = Self.roundedMask(radius: WidgetView.cornerRadius)
            backdrop = blur
        }

        super.init()

        let host = FirstMouseHostingView(rootView: WidgetView(store: store) { [weak self] height in
            self?.setContentHeight(height)
        })
        host.sizingOptions = []
        host.frame = backdrop.bounds
        host.autoresizingMask = [.width, .height]
        backdrop.addSubview(host)
        panel.contentView = backdrop
        panel.delegate = self

        store.$settings.map(\.pinMode).removeDuplicates()
            .sink { [weak self] mode in self?.applyPinMode(mode) }
            .store(in: &cancellables)
        store.$settings.map(\.themeId).removeDuplicates()
            .sink { [weak self] id in self?.applyTheme(WidgetThemes.byId(id)) }
            .store(in: &cancellables)
    }

    // MARK: Appearance

    private func applyTheme(_ theme: WidgetTheme) {
        panel.appearance = NSAppearance(named: theme.isDark ? .darkAqua : .aqua)
        if let blur = backdrop as? NSVisualEffectView {
            blur.material = theme.isDark ? .hudWindow : .popover
        } else {
            backdrop.layer?.backgroundColor = NSColor(hex: theme.previewBg).cgColor
        }
    }

    private static func roundedMask(radius: CGFloat) -> NSImage {
        let edge = radius * 2 + 1
        let image = NSImage(size: NSSize(width: edge, height: edge), flipped: false) { rect in
            NSColor.black.setFill()
            NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius).fill()
            return true
        }
        image.capInsets = NSEdgeInsets(top: radius, left: radius, bottom: radius, right: radius)
        image.resizingMode = .stretch
        return image
    }

    private func applyPinMode(_ mode: WidgetPinMode) {
        switch mode {
        case .float:
            panel.level = .normal
            panel.collectionBehavior = [.canJoinAllSpaces, .ignoresCycle]
        case .topMost:
            panel.level = .floating
            panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        case .desktop:
            // Just above the desktop icons: behind every app window, but still clickable.
            panel.level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopIconWindow)) + 1)
            panel.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle]
        }
        if panel.isVisible { panel.orderFrontRegardless() }
    }

    // MARK: Size & position

    private func setContentHeight(_ height: CGFloat) {
        guard height > 1 else { return }
        var frame = panel.frame
        guard abs(frame.height - height) > 0.5 else { return }
        // Grow and shrink downward so the top edge stays where the user put it.
        frame.origin.y = frame.maxY - height
        frame.size = NSSize(width: WidgetView.width, height: height)
        isPlacing = true
        panel.setFrame(frame, display: true)
        isPlacing = false
        panel.invalidateShadow()
    }

    /// Settings store the top-left corner measured from the top-left of the primary display,
    /// matching the Windows widget; AppKit measures from the bottom-left.
    private var primaryHeight: CGFloat { NSScreen.screens.first?.frame.height ?? 0 }

    func restorePosition() {
        if let left = store.settings.left, let top = store.settings.top {
            let topLeft = NSPoint(x: left, y: primaryHeight - top)
            // Require a grabbable part of the header to be on a connected display.
            let header = NSRect(x: topLeft.x + 40, y: topLeft.y - 40, width: WidgetView.width - 120, height: 30)
            if NSScreen.screens.contains(where: { $0.frame.intersects(header) }) {
                place(topLeft: topLeft)
                return
            }
        }
        snapToDefaultCorner()
    }

    func snapToDefaultCorner() {
        let visible = (NSScreen.main ?? NSScreen.screens.first)?.visibleFrame ?? .zero
        place(topLeft: NSPoint(x: visible.maxX - WidgetView.width - 18, y: visible.maxY - 18))
        savePosition()
    }

    private func place(topLeft: NSPoint) {
        isPlacing = true
        panel.setFrameTopLeftPoint(topLeft)
        isPlacing = false
    }

    private func savePosition() {
        let frame = panel.frame
        store.settings.left = Double(frame.minX)
        store.settings.top = Double(primaryHeight - frame.maxY)
    }

    func windowDidMove(_ notification: Notification) {
        guard !isPlacing else { return }
        savePosition()
    }

    // MARK: Visibility

    func reveal() {
        let wasHidden = !panel.isVisible
        panel.orderFrontRegardless()
        if wasHidden { store.reloadSessions() }
    }

    func hide() {
        TooltipController.shared.hide()
        panel.orderOut(nil)
    }

    /// Renders the widget's current state to a PNG without putting it on screen.
    func writeSnapshot(to url: URL) throws {
        backdrop.layoutSubtreeIfNeeded()
        guard let rep = backdrop.bitmapImageRepForCachingDisplay(in: backdrop.bounds) else {
            throw CocoaError(.fileWriteUnknown)
        }
        backdrop.cacheDisplay(in: backdrop.bounds, to: rep)
        guard let data = rep.representation(using: .png, properties: [:]) else {
            throw CocoaError(.fileWriteUnknown)
        }
        try data.write(to: url)
    }
}

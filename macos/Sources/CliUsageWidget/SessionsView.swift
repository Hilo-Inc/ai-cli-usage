import AppKit
import CliUsageCore
import SwiftUI

/// Lists saved sessions, newest first, each with a button that resumes it.
struct SessionsView: View {
    @ObservedObject var store: WidgetStore
    @State private var listHeight: CGFloat = 0

    /// The list scrolls inside the widget: at most 420 points high, less on a short screen.
    private var maxListHeight: CGFloat {
        let screen = (NSScreen.main ?? NSScreen.screens.first)?.visibleFrame.height ?? 800
        return min(max(screen - 200, 120), 420)
    }

    var body: some View {
        let theme = store.theme
        let rows = store.sessionRows

        VStack(alignment: .leading, spacing: 0) {
            if store.sessionClis.count > 1 {
                FlowLayout(spacing: 4, lineSpacing: 4) {
                    OptionPill(title: "All", isActive: store.sessionFilter == nil, theme: theme) {
                        store.setSessionFilter(nil)
                    }
                    ForEach(store.sessionClis) { cli in
                        OptionPill(title: cli.name, isActive: store.sessionFilter == cli.id, theme: theme) {
                            store.setSessionFilter(cli.id)
                        }
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.bottom, 7)
            }

            if let warning = store.sessionWarning {
                message(warning, color: theme.mutedText).padding(.bottom, 6)
            }

            if store.sessionPage == nil {
                message("Finding sessions…", color: theme.secondaryText)
            } else if rows.isEmpty {
                message("No saved sessions found.", color: theme.secondaryText)
            } else {
                ScrollView(.vertical) {
                    VStack(spacing: 6) {
                        ForEach(rows, id: \.session.id) { row in
                            SessionRow(session: row.session, cli: row.cli, store: store)
                        }
                        if store.sessionPage?.hasMore == true {
                            OptionPill(title: "Show more", isActive: false, theme: theme, action: store.showMoreSessions)
                                .padding(.top, 2)
                        }
                    }
                    .background(GeometryReader { proxy in
                        Color.clear.preference(key: ListHeightKey.self, value: proxy.size.height)
                    })
                }
                .onPreferenceChange(ListHeightKey.self) { listHeight = $0 }
                // A scroll view has no height of its own, so it takes its content's, up to the limit.
                .frame(height: min(max(listHeight, 1), maxListHeight))
                // A filter with a shorter list starts again at the top.
                .id(store.sessionFilter ?? "all")
            }
        }
    }

    private func message(_ text: String, color: String) -> some View {
        Text(text)
            .font(.system(size: 11.5))
            .foregroundColor(Color(hex: color))
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 2)
            .padding(.vertical, 4)
    }
}

private struct ListHeightKey: PreferenceKey {
    static var defaultValue: CGFloat = 0
    static func reduce(value: inout CGFloat, nextValue: () -> CGFloat) { value = max(value, nextValue()) }
}

private struct SessionRow: View {
    let session: SavedSession
    let cli: SessionCli
    @ObservedObject var store: WidgetStore

    /// Why the session can't be resumed, or nil when it can.
    private var problem: String? {
        guard let folder = session.folder else { return "This session's folder was not saved, so it can't be resumed." }
        if !session.folderExists { return "Folder not found: \(folder)" }
        if cli.exePath == nil { return "The \(cli.name) program was not found." }
        return nil
    }

    private var details: String {
        let formatter = DateFormatter()
        formatter.dateStyle = .short
        formatter.timeStyle = .short
        return [session.title, session.secondLine, session.folder, formatter.string(from: session.lastActive)]
            .compactMap { $0 }
            .map { Self.wrap($0, width: 60) }
            .joined(separator: "\n\n")
    }

    /// Tooltips do not wrap by themselves, and a last request can be 500 characters long.
    private static func wrap(_ text: String, width: Int) -> String {
        var lines: [String] = []
        var line = ""
        for word in text.split(separator: " ", omittingEmptySubsequences: true) {
            if !line.isEmpty, line.count + word.count + 1 > width {
                lines.append(line)
                line = ""
            }
            line += (line.isEmpty ? "" : " ") + word
        }
        if !line.isEmpty { lines.append(line) }
        return lines.joined(separator: "\n")
    }

    var body: some View {
        let theme = store.theme
        let error = store.sessionErrors[session.id]
        let shape = RoundedRectangle(cornerRadius: 8, style: .continuous)

        HStack(alignment: .top, spacing: 7) {
            Circle().fill(Color(hex: cli.accentHex)).frame(width: 7, height: 7).padding(.top, 4.5)

            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 8) {
                    Text(session.title)
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundColor(Color(hex: theme.primaryText))
                        .lineLimit(1)
                        .truncationMode(.tail)
                    Spacer(minLength: 0)
                    Text(SessionText.age(session.lastActive, now: store.now))
                        .font(.system(size: 10.5))
                        .foregroundColor(Color(hex: theme.mutedText))
                        .fixedSize()
                }

                if let second = error ?? session.secondLine {
                    Text(second)
                        .font(.system(size: 11))
                        .foregroundColor(Color(hex: error == nil ? theme.secondaryText : theme.dangerText))
                        .lineLimit(1)
                        .truncationMode(.tail)
                }

                HStack(spacing: 8) {
                    Text(session.folderName)
                        .font(.system(size: 10.5))
                        .foregroundColor(Color(hex: theme.mutedText))
                        .lineLimit(1)
                        .truncationMode(.middle)
                    Spacer(minLength: 0)
                    OptionPill(title: "Resume", isActive: false, theme: theme,
                               tip: problem ?? "Open this session in \(store.terminalChoice.rawValue)",
                               disabled: problem != nil || store.justLaunched.contains(session.id)) {
                        store.resume(session)
                    }
                    .accessibilityLabel("Resume \(session.title)")
                }
            }
        }
        .padding(EdgeInsets(top: 7, leading: 10, bottom: 7, trailing: 8))
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(shape.fill(Color(hex: theme.cardBg)))
        .overlay(shape.strokeBorder(Color(hex: theme.cardBorder), lineWidth: 1))
        .opacity(session.folderExists ? 1 : 0.55)
        .contentShape(Rectangle())
        .tip(details, theme: theme)
    }
}

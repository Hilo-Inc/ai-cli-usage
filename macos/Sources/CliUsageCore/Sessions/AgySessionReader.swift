import Foundation

/// Reads the Antigravity CLI's conversation list in ~/.gemini.
public struct AgySessionReader: SessionReader {
    public let cliId = "agy"
    private let geminiRoot: String

    public init(geminiRoot: String) {
        self.geminiRoot = geminiRoot
    }

    public func read(limit: Int) throws -> [SavedSession] {
        let path = "\(geminiRoot)/antigravity-cli/conversation_summaries.db"
        guard FileManager.default.fileExists(atPath: path) else { return [] }

        let database = try SQLiteDatabase(readOnly: path)
        // Older versions lack the column and only record the parent.
        let topLevel = try database.hasColumn(table: "conversation_summaries", column: "non_top_level")
            ? "non_top_level = 0"
            : "(parent_conversation_id IS NULL OR parent_conversation_id = '')"
        let rows = try database.query(
            "SELECT conversation_id, title, preview, last_modified_time, workspace_uris FROM conversation_summaries " +
            "WHERE app_data_dir = 'antigravity-cli' AND last_modified_time IS NOT NULL AND \(topLevel)")

        var sessions: [SavedSession] = []
        var anyTime = false
        for row in rows {
            guard let time = Self.parseTime(row[3]) else { continue }
            anyTime = true
            if let session = readSession(row, time: time) { sessions.append(session) }
        }
        // One bad row is skipped, but if all are bad the format has changed.
        if !rows.isEmpty && !anyTime { throw SQLiteError(description: "No conversation has a readable time.") }

        // Sorted here because the times are text and can have different offsets.
        return Array(sessions.sorted { $0.lastActive > $1.lastActive }.prefix(limit))
    }

    private func readSession(_ row: [String?], time: Date) -> SavedSession? {
        guard let id = row[0], SavedSession.isValidId(id) else { return nil }

        let workspaces = Self.workspaces(row[4])
        if workspaces.contains(where: isChromeExtension) { return nil }

        return SavedSession(
            cliId: cliId, id: id,
            title: SessionText.title(saved: row[1], openingPrompt: row[2]),
            lastRequest: SessionText.request(row[2]),
            folder: workspaces.first ?? nil,
            lastActive: time)
    }

    /// The user's Chrome extension starts these, and they are not useful to resume.
    private func isChromeExtension(_ workspace: String?) -> Bool {
        guard let workspace else { return false }
        return (workspace + "/").lowercased().hasPrefix("\(geminiRoot)/chrome-bridge/".lowercased())
    }

    /// One entry per URI, nil for those that are not local folders.
    private static func workspaces(_ json: String?) -> [String?] {
        guard let json, let list = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [Any] else { return [] }
        return list.map { item in
            guard let text = item as? String, let url = URL(string: text), url.isFileURL else { return nil }
            let path = url.path
            return path.isEmpty ? nil : path
        }
    }

    /// Text such as `2026-12-30 00:28:16.2446776+00:00`. A time without an offset is taken as UTC.
    static func parseTime(_ text: String?) -> Date? {
        guard let text else { return nil }
        let pattern = #"^(\d{4}-\d{2}-\d{2})[ T](\d{2}:\d{2}:\d{2})(\.\d+)?\s*(Z|[+-]\d{2}:?\d{2})?"#
        guard let regex = try? NSRegularExpression(pattern: pattern),
              let match = regex.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)) else { return nil }
        func group(_ index: Int) -> String? {
            Range(match.range(at: index), in: text).map { String(text[$0]) }
        }
        guard let day = group(1), let clock = group(2) else { return nil }

        var offset = group(4) ?? "Z"
        if offset.count == 5 { offset.insert(":", at: offset.index(offset.startIndex, offsetBy: 3)) }

        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime]
        guard let date = formatter.date(from: "\(day)T\(clock)\(offset)") else { return nil }
        return date.addingTimeInterval(group(3).flatMap { Double("0" + $0) } ?? 0)
    }
}

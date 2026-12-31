import Foundation

/// Reads the thread databases in ~/.codex.
public struct CodexSessionReader: SessionReader {
    public let cliId = "codex"
    private let codexRoot: String

    public init(codexRoot: String) {
        self.codexRoot = codexRoot
    }

    public func read(limit: Int) throws -> [SavedSession] {
        guard let statePath = newestDatabase(prefix: "state_") else { return [] }

        let state = try SQLiteDatabase(readOnly: statePath)
        // Sessions can still be listed and resumed without the history, so a failure is not an error.
        let history = newestDatabase(prefix: "thread_history_").flatMap { try? SQLiteDatabase(readOnly: $0) }
        let savedNames = readSavedNames()

        // Older versions lack these two columns.
        let name = try state.hasColumn(table: "threads", column: "name") ? "name" : "NULL"
        let userThreads = try state.hasColumn(table: "threads", column: "thread_source")
            ? "AND (thread_source IS NULL OR thread_source = 'user')" : ""

        var sessions: [SavedSession] = []
        try state.query(
            "SELECT id, updated_at, cwd, first_user_message, \(name) FROM threads " +
            "WHERE source = 'cli' AND archived = 0 \(userThreads) ORDER BY updated_at DESC"
        ) { row in
            guard let id = row[0], SavedSession.isValidId(id) else { return true }
            guard let seconds = row[1].flatMap(Double.init) else {
                throw SQLiteError(description: "A thread has no readable time.")
            }
            let folder = row[2].flatMap { $0.trimmingCharacters(in: .whitespaces).isEmpty ? nil : $0 }
            sessions.append(SavedSession(
                cliId: cliId, id: id,
                title: SessionText.title(saved: savedNames[id.lowercased()] ?? row[4], openingPrompt: row[3]),
                lastRequest: SessionText.request(Self.lastRequest(history, threadId: id)),
                folder: folder,
                lastActive: Date(timeIntervalSince1970: seconds)))
            return sessions.count < limit
        }
        return sessions
    }

    /// The number in the file name goes up when Codex changes its format.
    private func newestDatabase(prefix: String) -> String? {
        let names = (try? FileManager.default.contentsOfDirectory(atPath: codexRoot)) ?? []
        return names
            .compactMap { name -> (name: String, version: Int)? in
                guard name.hasPrefix(prefix), name.hasSuffix(".sqlite") else { return nil }
                let digits = name.dropFirst(prefix.count).dropLast(".sqlite".count)
                guard !digits.isEmpty, digits.allSatisfy({ $0.isASCII && $0.isNumber }),
                      let version = Int(digits) else { return nil }
                return (name, version)
            }
            .max { $0.version < $1.version }
            .map { "\(codexRoot)/\($0.name)" }
    }

    private static func lastRequest(_ history: SQLiteDatabase?, threadId: String) -> String? {
        guard let history else { return nil }
        var found: String?
        try? history.query(
            "SELECT item_json FROM thread_items WHERE thread_id = ? AND item_type = 'userMessage' " +
            "ORDER BY rollout_ordinal DESC", [threadId]
        ) { row in
            guard let json = row[0], let item = Json.object(Data(json.utf8)),
                  let content = item["content"] as? [Any] else { return true }
            let text = SessionJson.textParts(content).joined(separator: "\n")
            if text.allSatisfy(\.isWhitespace) { return true }
            found = text
            return false
        }
        return found
    }

    /// Names the user or Codex gave to threads, by lowercased id. A later line replaces an earlier one.
    private func readSavedNames() -> [String: String] {
        // No file means no saved names: titles come from the database.
        guard let data = FileManager.default.contents(atPath: "\(codexRoot)/session_index.jsonl") else { return [:] }
        var names: [String: String] = [:]
        for line in data.split(separator: UInt8(ascii: "\n")) {
            // Codex may be halfway through writing the last line.
            guard let entry = Json.object(Data(line)),
                  let id = entry["id"] as? String, UUID(uuidString: id) != nil,
                  let name = entry["thread_name"] as? String else { continue }
            names[id.lowercased()] = name
        }
        return names
    }
}

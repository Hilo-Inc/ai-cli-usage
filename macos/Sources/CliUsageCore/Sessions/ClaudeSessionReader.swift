import Foundation

/// Reads the transcripts in ~/.claude/projects. They can exceed 50 MB, so only
/// the start of each file and as much of its end as needed is read.
public struct ClaudeSessionReader: SessionReader {
    private static let edgeSize = 64 * 1024

    public let cliId = "claude"
    private let claudeRoot: String
    private let blockSize: Int
    private let maxScan: Int

    public init(claudeRoot: String, blockSize: Int = 256 * 1024, maxScan: Int = 16 * 1024 * 1024) {
        self.claudeRoot = claudeRoot
        self.blockSize = blockSize
        self.maxScan = maxScan
    }

    public func read(limit: Int) throws -> [SavedSession] {
        let projects = URL(fileURLWithPath: claudeRoot).appendingPathComponent("projects")
        let fm = FileManager.default
        // A folder that is missing, a broken link or unreadable simply has no sessions.
        let folders = (try? fm.contentsOfDirectory(at: projects, includingPropertiesForKeys: nil)) ?? []

        // Top level only: subfolders hold sub-agent runs.
        var files: [(url: URL, modified: Date)] = []
        for folder in folders {
            let entries = (try? fm.contentsOfDirectory(
                at: folder, includingPropertiesForKeys: [.contentModificationDateKey])) ?? []
            for url in entries where url.pathExtension == "jsonl" {
                if let modified = try? url.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate {
                    files.append((url, modified))
                }
            }
        }
        files.sort { $0.modified > $1.modified }

        var sessions: [SavedSession] = []
        for file in files {
            if sessions.count >= limit { break }
            if let session = readSession(file.url, modified: file.modified) { sessions.append(session) }
        }
        return sessions
    }

    private func readSession(_ url: URL, modified: Date) -> SavedSession? {
        let id = url.deletingPathExtension().lastPathComponent
        guard SavedSession.isValidId(id) else { return nil }

        // Claude may be writing to this file, or deleting it, right now.
        guard let handle = try? FileHandle(forReadingFrom: url) else { return nil }
        defer { try? handle.close() }

        do {
            let head = try readHead(handle)
            guard head.lazy.compactMap(\.entrypoint).first == "cli" else { return nil }

            let opening = head.lazy.compactMap(\.prompt).first
            var last: String?
            let marker = Data("\"user\"".utf8)
            try linesFromEnd(handle, limit: maxScan) { line in
                guard line.range(of: marker) != nil, let prompt = Self.parse(line)?.prompt else { return true }
                last = prompt
                return false
            }
            guard opening != nil || last != nil else { return nil }

            return SavedSession(
                cliId: cliId, id: id,
                title: SessionText.title(saved: try findTitle(handle), openingPrompt: opening ?? last),
                lastRequest: SessionText.request(last),
                folder: head.lazy.compactMap(\.cwd).first,
                lastActive: modified)
        } catch {
            return nil
        }
    }

    /// The first records, and more until one names the entrypoint: a pasted
    /// screenshot can make the first message several megabytes long.
    private func readHead(_ handle: FileHandle) throws -> [Record] {
        try handle.seek(toOffset: 0)
        var records: [Record] = []
        var found = false
        var read = 0
        var pending = Data()
        let newline = UInt8(ascii: "\n")

        while read < (found ? Self.edgeSize : maxScan) {
            guard let chunk = try handle.read(upToCount: Self.edgeSize), !chunk.isEmpty else {
                // End of file: what is left is the last line, whole or not.
                if let record = Self.parse(pending) { records.append(record) }
                break
            }
            pending.append(chunk)
            while read < (found ? Self.edgeSize : maxScan), let end = pending.firstIndex(of: newline) {
                let line = pending[pending.startIndex..<end]
                read += line.count + 1
                if let record = Self.parse(line) {
                    records.append(record)
                    found = found || record.entrypoint != nil
                }
                pending = Data(pending[pending.index(after: end)...])
            }
            // One line longer than the scan limit: give up on the rest of this file's start.
            if pending.count > maxScan { break }
        }
        return records
    }

    /// A name the user set, otherwise the latest one Claude generated.
    private func findTitle(_ handle: FileHandle) throws -> String? {
        var custom: String?
        var generated: String?
        try linesFromEnd(handle, limit: Self.edgeSize) { line in
            guard let record = Self.parse(line) else { return true }
            custom = record.customTitle
            if generated == nil { generated = record.aiTitle }
            return custom == nil
        }
        return custom ?? generated
    }

    /// Whole lines, last first, until `each` returns false. Lines stay bytes, so a block never splits a character.
    private func linesFromEnd(_ handle: FileHandle, limit: Int, each: (Data) -> Bool) throws {
        var position = Int(try handle.seekToEnd())
        let stop = max(0, position - limit)
        var rest = Data()
        let newline = UInt8(ascii: "\n")

        while position > stop {
            let size = min(blockSize, position - stop)
            position -= size
            try handle.seek(toOffset: UInt64(position))
            guard var buffer = try handle.read(upToCount: size), buffer.count == size else { return }
            buffer.append(rest)

            var end = buffer.count
            // The rest has no line break, so only the new block is searched.
            var index = buffer[0..<size].lastIndex(of: newline)
            while let found = index {
                if !each(Data(buffer[(found + 1)..<end])) { return }
                end = found
                index = found == 0 ? nil : buffer[0..<found].lastIndex(of: newline)
            }
            rest = Data(buffer[0..<end])
        }

        if position == 0 { _ = each(rest) }
    }

    private struct Record {
        var entrypoint: String?
        var cwd: String?
        var prompt: String?
        var customTitle: String?
        var aiTitle: String?
    }

    /// Nil for a line that is cut off, still being written, or not in the expected form.
    private static func parse(_ line: Data) -> Record? {
        guard !line.isEmpty, let root = Json.object(line) else { return nil }
        let type = root["type"] as? String
        return Record(
            entrypoint: root["entrypoint"] as? String,
            cwd: root["cwd"] as? String,
            prompt: type == "user" ? prompt(root) : nil,
            customTitle: type == "custom-title" ? root["customTitle"] as? String : nil,
            aiTitle: type == "ai-title" ? root["aiTitle"] as? String : nil)
    }

    /// What the user typed, or nil for tool results, summaries and system text.
    private static func prompt(_ root: [String: Any]) -> String? {
        for flag in ["isMeta", "isSidechain", "isCompactSummary"] where root[flag] as? Bool == true { return nil }
        guard let message = root["message"] as? [String: Any], let content = message["content"] else { return nil }

        let parts: [String]
        if let text = content as? String {
            parts = [text]
        } else if let list = content as? [Any] {
            parts = SessionJson.textParts(list)
        } else {
            return nil
        }
        let typed = parts.filter(isTyped)
        return typed.isEmpty ? nil : typed.joined(separator: "\n")
    }

    private static func isTyped(_ text: String) -> Bool {
        let start = text.drop(while: \.isWhitespace)
        return !start.isEmpty && !start.hasPrefix("<") && !start.hasPrefix("[Request interrupted")
    }
}

enum SessionJson {
    /// The text parts of a message's content list, leaving out images and the like.
    static func textParts(_ content: [Any]) -> [String] {
        content.compactMap { part in
            guard let part = part as? [String: Any], part["type"] as? String == "text" else { return nil }
            return part["text"] as? String
        }
    }
}

import Foundation

public struct SavedSession: Equatable, Sendable, Identifiable {
    public let cliId: String
    /// A UUID in its usual hyphenated form, exactly as the CLI saved it.
    public let id: String
    public let title: String
    public let lastRequest: String?
    public let folder: String?
    public let lastActive: Date
    /// Set by `SessionService`, so the main thread never touches the disk.
    public var folderExists = false

    public init(cliId: String, id: String, title: String, lastRequest: String?, folder: String?, lastActive: Date,
                folderExists: Bool = false) {
        self.cliId = cliId
        self.id = id
        self.title = title
        self.lastRequest = lastRequest
        self.folder = folder
        self.lastActive = lastActive
        self.folderExists = folderExists
    }

    /// The last request, or nil when it only repeats the title.
    public var secondLine: String? { lastRequest == title ? nil : lastRequest }

    /// The last part of the folder path, which is usually the project's name.
    public var folderName: String {
        guard let folder else { return "Unknown folder" }
        let name = (folder as NSString).lastPathComponent
        return name.isEmpty || name == "/" ? folder : name
    }

    /// Session ids end up on a command line, so anything that is not a plain UUID is refused.
    public static func isValidId(_ text: String?) -> Bool {
        guard let text, text.count == 36, UUID(uuidString: text) != nil else { return false }
        return text.allSatisfy { $0.isASCII && ($0.isHexDigit || $0 == "-") }
    }
}

public protocol SessionReader: Sendable {
    var cliId: String { get }

    /// The newest `limit` sessions, newest first. Empty when the CLI has no data.
    /// Throws when its data cannot be read.
    func read(limit: Int) throws -> [SavedSession]
}

public struct SessionPage: Equatable, Sendable {
    public let sessions: [SavedSession]
    public let unreadableClis: [String]
    public let hasMore: Bool

    public init(sessions: [SavedSession], unreadableClis: [String] = [], hasMore: Bool = false) {
        self.sessions = sessions
        self.unreadableClis = unreadableClis
        self.hasMore = hasMore
    }
}

/// Merges every CLI's saved sessions into one list, newest first.
public struct SessionService: Sendable {
    private let readers: [SessionReader]

    public init(readers: [SessionReader]) {
        self.readers = readers
    }

    /// The CLIs' own files in the user's home folder.
    public static func standard(home: String = CliDetector.home) -> SessionService {
        SessionService(readers: [
            ClaudeSessionReader(claudeRoot: "\(home)/.claude"),
            CodexSessionReader(codexRoot: "\(home)/.codex"),
            AgySessionReader(geminiRoot: "\(home)/.gemini"),
        ])
    }

    /// Reads files and databases, so call it off the main thread.
    public func load(cliIds: [String], count: Int) -> SessionPage {
        var found: [SavedSession] = []
        var unreadable: [String] = []

        for reader in readers where cliIds.contains(reader.cliId) {
            do {
                // One more than a page, to know whether there are more.
                found += try reader.read(limit: count + 1)
            } catch {
                // A CLI update can change its format in any way. The other CLIs still list.
                unreadable.append(reader.cliId)
            }
        }

        let page = found.sorted { $0.lastActive > $1.lastActive }.prefix(count).map { session -> SavedSession in
            var session = session
            var isDirectory: ObjCBool = false
            session.folderExists = session.folder.map {
                FileManager.default.fileExists(atPath: $0, isDirectory: &isDirectory) && isDirectory.boolValue
            } ?? false
            return session
        }
        return SessionPage(sessions: page, unreadableClis: unreadable, hasMore: found.count > count)
    }
}

public enum SessionText {
    static let titleWords = 6
    static let maxRequestLength = 500

    private static func words(_ text: String?) -> [Substring] {
        (text ?? "").split(whereSeparator: \.isWhitespace)
    }

    /// Turns line breaks and repeated spaces into single spaces.
    public static func clean(_ text: String?) -> String { words(text).joined(separator: " ") }

    /// The saved title, or the opening words of the first prompt.
    public static func title(saved: String?, openingPrompt: String?) -> String {
        let saved = clean(saved)
        if !saved.isEmpty { return saved }

        let all = words(openingPrompt)
        guard !all.isEmpty else { return "Untitled" }

        let firstLine = (openingPrompt ?? "").split(whereSeparator: \.isNewline)
            .first { !$0.allSatisfy(\.isWhitespace) }
        let shown = words(firstLine.map(String.init)).prefix(titleWords)
        return shown.joined(separator: " ") + (shown.count < all.count ? "…" : "")
    }

    public static func request(_ text: String?) -> String? {
        let cleaned = clean(text)
        if cleaned.isEmpty { return nil }
        return cleaned.count <= maxRequestLength ? cleaned : cleaned.prefix(maxRequestLength) + "…"
    }

    public static func age(_ then: Date, now: Date) -> String {
        let seconds = now.timeIntervalSince(then)
        if seconds < 60 { return "just now" }
        if seconds < 3600 { return "\(Int(seconds / 60))m ago" }
        if seconds < 86400 { return "\(Int(seconds / 3600))h ago" }
        return "\(Int(seconds / 86400))d ago"
    }
}

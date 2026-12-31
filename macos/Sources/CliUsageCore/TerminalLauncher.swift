import Foundation

/// Saved by name in settings.json, so renaming one loses the user's choice.
public enum TerminalChoice: String, CaseIterable, Sendable {
    case terminal = "Terminal"
    case iTerm = "iTerm"

    public var bundleId: String {
        switch self {
        case .terminal: return "com.apple.Terminal"
        case .iTerm: return "com.googlecode.iterm2"
        }
    }
}

public struct TerminalLaunchError: LocalizedError, Equatable {
    public let message: String
    public init(message: String) { self.message = message }
    public var errorDescription: String? { message }
}

/// Builds and runs the command that resumes a session in a terminal app.
///
/// Terminal and iTerm take neither a folder nor a command as arguments, so the command is
/// written to a short-lived `.command` script that the terminal opens. Unlike AppleScript,
/// that needs no permission prompt.
public enum TerminalLauncher {
    public static func findCli(_ cliId: String) -> String? {
        switch cliId {
        case "claude": return CliDetector.findClaude()
        case "codex": return CliDetector.findCodex()
        case "agy": return CliDetector.findAgy()
        default: return nil
        }
    }

    public static func available(iTermInstalled: Bool) -> [TerminalChoice] {
        TerminalChoice.allCases.filter { $0 != .iTerm || iTermInstalled }
    }

    /// Terminal for anything unknown, such as a Windows terminal or one that was uninstalled.
    public static func resolve(saved: String?, iTermInstalled: Bool) -> TerminalChoice {
        available(iTermInstalled: iTermInstalled).first { $0.rawValue == saved } ?? .terminal
    }

    public static func arguments(for session: SavedSession) throws -> [String] {
        guard SavedSession.isValidId(session.id) else {
            throw TerminalLaunchError(message: "The session's id is not valid.")
        }
        switch session.cliId {
        case "claude": return ["--resume", session.id]
        case "codex": return ["resume", session.id]
        case "agy": return ["--conversation", session.id]
        default: throw TerminalLaunchError(message: "Unknown CLI: \(session.cliId)")
        }
    }

    /// Single quotes stop the shell reading anything in the text; a quote inside it is closed, escaped and reopened.
    public static func shellQuote(_ text: String) -> String {
        "'" + text.replacingOccurrences(of: "'", with: "'\\''") + "'"
    }

    /// The script's text. The folder and the CLI's path are the only data in it, both quoted.
    public static func script(session: SavedSession, cliPath: String) throws -> String {
        guard let folder = session.folder else {
            throw TerminalLaunchError(message: "The session has no folder.")
        }
        // A NUL cannot be in a path, and would end the text early for the shell.
        guard !folder.contains("\0"), !cliPath.contains("\0") else {
            throw TerminalLaunchError(message: "The session's folder is not a valid path.")
        }
        let command = ([shellQuote(cliPath)] + (try arguments(for: session))).joined(separator: " ")
        return """
            #!/bin/zsh
            rm -f -- "$0"
            cd -- \(shellQuote(folder)) || exit 1
            exec \(command)

            """
    }

    public static var scriptDirectory: URL {
        FileManager.default.temporaryDirectory.appendingPathComponent("CliUsageWidget", isDirectory: true)
    }

    /// Writes the script where only the user can read or change it. It deletes itself when run.
    public static func writeScript(_ text: String, in directory: URL = scriptDirectory) throws -> URL {
        let fm = FileManager.default
        try fm.createDirectory(at: directory, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        removeStaleScripts(in: directory)

        let url = directory.appendingPathComponent("resume-\(UUID().uuidString).command")
        guard fm.createFile(atPath: url.path, contents: Data(text.utf8), attributes: [.posixPermissions: 0o700]) else {
            throw TerminalLaunchError(message: "Couldn't write the launch script.")
        }
        return url
    }

    /// Scripts a terminal never ran, for example because it failed to open.
    private static func removeStaleScripts(in directory: URL) {
        let fm = FileManager.default
        let files = (try? fm.contentsOfDirectory(at: directory, includingPropertiesForKeys: [.contentModificationDateKey])) ?? []
        for file in files where file.pathExtension == "command" {
            let modified = (try? file.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
            if modified < Date().addingTimeInterval(-600) { try? fm.removeItem(at: file) }
        }
    }

    /// Opens the session in the terminal. Throws if the terminal could not be started.
    public static func launch(session: SavedSession, cliPath: String, terminal: TerminalChoice) throws {
        let url = try writeScript(try script(session: session, cliPath: cliPath))

        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/open")
        process.arguments = ["-b", terminal.bundleId, url.path]
        let errors = Pipe()
        process.standardError = errors
        process.standardOutput = FileHandle.nullDevice
        do {
            try process.run()
        } catch {
            try? FileManager.default.removeItem(at: url)
            throw error
        }
        let errorText = String(decoding: errors.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
        process.waitUntilExit()

        guard process.terminationStatus == 0 else {
            try? FileManager.default.removeItem(at: url)
            let detail = errorText.trimmingCharacters(in: .whitespacesAndNewlines)
            throw TerminalLaunchError(message: detail.isEmpty ? "\(terminal.rawValue) could not be opened." : detail)
        }
    }
}

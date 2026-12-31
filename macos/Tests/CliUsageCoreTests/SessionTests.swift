import SQLite3
import XCTest
@testable import CliUsageCore

/// Every fixture here is made up; none of it comes from a real session.
final class SessionTests: XCTestCase {
    private var root: URL!
    private let idA = "11111111-1111-4111-8111-111111111111"
    private let idB = "22222222-2222-4222-8222-222222222222"
    private let idC = "33333333-3333-4333-8333-333333333333"

    override func setUpWithError() throws {
        root = FileManager.default.temporaryDirectory.appendingPathComponent("sessions-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
    }

    override func tearDownWithError() throws {
        try FileManager.default.removeItem(at: root)
    }

    // MARK: Helpers

    private func line(_ object: [String: Any]) -> String {
        String(decoding: try! JSONSerialization.data(withJSONObject: object), as: UTF8.self)
    }

    private func user(_ content: Any, cwd: String = "/dev/app", entrypoint: String = "cli",
                      extra: [String: Any] = [:]) -> String {
        var object: [String: Any] = ["type": "user", "entrypoint": entrypoint, "cwd": cwd,
                                     "message": ["role": "user", "content": content]]
        object.merge(extra) { $1 }
        return line(object)
    }

    @discardableResult
    private func transcript(_ id: String, project: String = "-dev-app", age: TimeInterval = 0,
                            _ lines: [String], ending: String = "\n") throws -> URL {
        let folder = root.appendingPathComponent(".claude/projects/\(project)")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let url = folder.appendingPathComponent("\(id).jsonl")
        try Data((lines.joined(separator: "\n") + ending).utf8).write(to: url)
        try FileManager.default.setAttributes(
            [.modificationDate: Date(timeIntervalSince1970: 1_800_000_000 - age)], ofItemAtPath: url.path)
        return url
    }

    private func claude(blockSize: Int = 256 * 1024, maxScan: Int = 16 * 1024 * 1024, limit: Int = 30) throws -> [SavedSession] {
        try ClaudeSessionReader(claudeRoot: root.appendingPathComponent(".claude").path,
                                blockSize: blockSize, maxScan: maxScan).read(limit: limit)
    }

    private func database(_ relativePath: String, _ sql: String) throws {
        let url = root.appendingPathComponent(relativePath)
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        var handle: OpaquePointer?
        XCTAssertEqual(sqlite3_open(url.path, &handle), SQLITE_OK)
        defer { sqlite3_close(handle) }
        var message: UnsafeMutablePointer<CChar>?
        let status = sqlite3_exec(handle, sql, nil, nil, &message)
        XCTAssertEqual(status, SQLITE_OK, message.map { String(cString: $0) } ?? "")
    }

    private func session(_ cli: String = "claude", id: String? = nil, folder: String? = "/dev/app",
                         at seconds: TimeInterval = 0) -> SavedSession {
        SavedSession(cliId: cli, id: id ?? idA, title: "T", lastRequest: nil, folder: folder,
                     lastActive: Date(timeIntervalSince1970: seconds))
    }

    // MARK: Text

    func testTitles() {
        XCTAssertEqual(SessionText.title(saved: "  My\n session  ", openingPrompt: "ignored"), "My session")
        XCTAssertEqual(SessionText.title(saved: nil, openingPrompt: "one two three"), "one two three")
        XCTAssertEqual(SessionText.title(saved: "", openingPrompt: "a b c d e f g h"), "a b c d e f…")
        XCTAssertEqual(SessionText.title(saved: nil, openingPrompt: "\n\n  first line\nsecond line"), "first line…")
        XCTAssertEqual(SessionText.title(saved: " ", openingPrompt: " \n "), "Untitled")
        XCTAssertEqual(SessionText.title(saved: nil, openingPrompt: nil), "Untitled")
    }

    func testRequestsAndAges() {
        XCTAssertNil(SessionText.request(" \n "))
        XCTAssertEqual(SessionText.request("a\n\n b\tc"), "a b c")
        let long = SessionText.request(String(repeating: "x", count: 600))!
        XCTAssertEqual(long.count, 501)
        XCTAssertTrue(long.hasSuffix("…"))

        let now = Date(timeIntervalSince1970: 1_800_000_000)
        func age(_ seconds: TimeInterval) -> String { SessionText.age(now.addingTimeInterval(-seconds), now: now) }
        XCTAssertEqual(age(20), "just now")
        XCTAssertEqual(age(-50), "just now")
        XCTAssertEqual(age(59 * 60), "59m ago")
        XCTAssertEqual(age(2 * 3600 + 5), "2h ago")
        XCTAssertEqual(age(3 * 86400 + 5), "3d ago")
    }

    func testSessionIds() {
        XCTAssertTrue(SavedSession.isValidId(idA))
        XCTAssertTrue(SavedSession.isValidId("ABCDEF12-1111-4111-8111-111111111111"))
        for bad in ["", "abc", "11111111111141118111111111111111", "{\(idA)}", "\(idA);x", "\(idA) ", "$(id)-1111-4111-8111-111111111111"] {
            XCTAssertFalse(SavedSession.isValidId(bad), bad)
        }
        XCTAssertFalse(SavedSession.isValidId(nil))
    }

    func testFolderNameAndSecondLine() {
        XCTAssertEqual(session(folder: "/Users/sam/dev/recipe-app").folderName, "recipe-app")
        XCTAssertEqual(session(folder: "/Users/sam/dev/recipe-app/").folderName, "recipe-app")
        XCTAssertEqual(session(folder: "/").folderName, "/")
        XCTAssertEqual(session(folder: nil).folderName, "Unknown folder")

        let same = SavedSession(cliId: "agy", id: idA, title: "hello", lastRequest: "hello", folder: nil, lastActive: Date())
        XCTAssertNil(same.secondLine)
    }

    // MARK: Claude

    func testClaudeReadsTitleLastRequestAndFolder() throws {
        try transcript(idA, [
            line(["type": "mode", "mode": "x"]),
            user("Build the onboarding screens for the recipe app please now", cwd: "/dev/recipe app"),
            line(["type": "assistant", "message": ["content": [["type": "text", "text": "ok"]]]]),
            line(["type": "ai-title", "aiTitle": "Old generated title"]),
            user([["type": "tool_result", "content": "\"user\" output"]]),
            user([["type": "image"], ["type": "text", "text": "Make the button\n bigger"]]),
            line(["type": "ai-title", "aiTitle": "Recipe onboarding"]),
            user("<command-name>/clear</command-name>"),
            user("[Request interrupted by user]"),
            user("summary of everything", extra: ["isCompactSummary": true]),
            user("meta", extra: ["isMeta": true]),
            user("side", extra: ["isSidechain": true]),
        ])

        let sessions = try claude()

        XCTAssertEqual(sessions.count, 1)
        XCTAssertEqual(sessions[0].id, idA)
        XCTAssertEqual(sessions[0].cliId, "claude")
        XCTAssertEqual(sessions[0].title, "Recipe onboarding")
        XCTAssertEqual(sessions[0].lastRequest, "Make the button bigger")
        XCTAssertEqual(sessions[0].folder, "/dev/recipe app")
        XCTAssertEqual(sessions[0].lastActive, Date(timeIntervalSince1970: 1_800_000_000))
    }

    func testClaudeCustomTitleWinsAndUntitledUsesOpeningPrompt() throws {
        try transcript(idA, [
            user("first"),
            line(["type": "custom-title", "customTitle": "Mine"]),
            line(["type": "ai-title", "aiTitle": "Generated later"]),
        ])
        try transcript(idB, age: 10, [user("one two three four five six seven"), user("second request")])

        let sessions = try claude()

        XCTAssertEqual(sessions.map(\.title), ["Mine", "one two three four five six…"])
        XCTAssertEqual(sessions[0].lastRequest, "first")
        XCTAssertEqual(sessions[1].lastRequest, "second request")
    }

    func testClaudeSkipsAutomatedRunsBadNamesAndSubfolders() throws {
        try transcript(idA, [user("sdk run", entrypoint: "sdk-ts")])
        try transcript("not-a-session", [user("bad name")])
        try transcript(idB, project: "-dev-app/\(idC)/subagents", [user("sub-agent")])
        try transcript(idC, age: 5, [line(["type": "mode"]), line(["type": "summary", "entrypoint": "cli", "cwd": "/x"])])

        XCTAssertEqual(try claude(), [])
    }

    func testClaudeToleratesHalfWrittenLastLineAndMissingData() throws {
        try transcript(idA, [user("hello there"), "{\"type\":\"user\",\"message\":{\"content\":\"cut o"], ending: "")
        XCTAssertEqual(try claude().map(\.lastRequest), ["hello there"])

        let empty = try ClaudeSessionReader(claudeRoot: root.appendingPathComponent("nowhere").path).read(limit: 5)
        XCTAssertEqual(empty, [])
    }

    func testClaudeNewestFirstStopsAtLimitAndCrossesBlocks() throws {
        let filler = (0..<200).map { line(["type": "assistant", "n": $0, "pad": String(repeating: "é", count: 40)]) }
        try transcript(idA, age: 30, [user("oldest")])
        try transcript(idB, age: 20, [user("middle start")] + filler + [user("middle end")] + filler)
        try transcript(idC, age: 10, [user("newest")])

        let all = try claude(blockSize: 97)
        XCTAssertEqual(all.map(\.id), [idC, idB, idA])
        XCTAssertEqual(all[1].title, "middle start")
        XCTAssertEqual(all[1].lastRequest, "middle end")

        XCTAssertEqual(try claude(limit: 2).map(\.id), [idC, idB])

        // The last request is out of reach of the scan: the session still lists, without that line.
        let short = try claude(blockSize: 97, maxScan: 2000)
        XCTAssertEqual(short[1].title, "middle start")
        XCTAssertNil(short[1].lastRequest)
    }

    func testClaudeFindsEntrypointAfterLargeFirstMessage() throws {
        let big = line(["type": "attachment", "data": String(repeating: "A", count: 300_000)])
        try transcript(idA, [big, user("after a big paste")])

        XCTAssertEqual(try claude().map(\.title), ["after a big paste"])
    }

    // MARK: Codex

    private func codexState(extraColumns: String = ", name TEXT, thread_source TEXT", rows: String) throws {
        try database(".codex/state_5.sqlite", """
            CREATE TABLE threads (id TEXT, updated_at INTEGER, cwd TEXT, first_user_message TEXT, title TEXT,
                                  source TEXT, archived INTEGER\(extraColumns));
            \(rows)
            """)
    }

    private func codex(limit: Int = 30) throws -> [SavedSession] {
        try CodexSessionReader(codexRoot: root.appendingPathComponent(".codex").path).read(limit: limit)
    }

    func testCodexListsUserCliThreadsNewestFirst() throws {
        try codexState(rows: """
            INSERT INTO threads VALUES ('\(idA)', 100, '/dev/a', 'first prompt of thread a here and more', 'whole prompt', 'cli', 0, NULL, NULL);
            INSERT INTO threads VALUES ('\(idB)', 300, '/dev/b b', 'opening b', 'x', 'cli', 0, 'Named in db', 'user');
            INSERT INTO threads VALUES ('\(idC)', 200, '', 'opening c', 'x', 'cli', 0, NULL, 'user');
            INSERT INTO threads VALUES ('44444444-4444-4444-8444-444444444444', 900, '/dev/x', 'archived', 'x', 'cli', 1, NULL, NULL);
            INSERT INTO threads VALUES ('55555555-5555-4555-8555-555555555555', 900, '/dev/x', 'exec', 'x', 'exec', 0, NULL, NULL);
            INSERT INTO threads VALUES ('66666666-6666-4666-8666-666666666666', 900, '/dev/x', 'sub', 'x', 'cli', 0, NULL, 'subagent');
            INSERT INTO threads VALUES ('not-a-uuid', 900, '/dev/x', 'bad', 'x', 'cli', 0, NULL, NULL);
            """)
        try database(".codex/state_4.sqlite", "CREATE TABLE threads (id TEXT);")
        try database(".codex/thread_history_2.sqlite", """
            CREATE TABLE thread_items (thread_id TEXT, item_type TEXT, rollout_ordinal INTEGER, item_json TEXT);
            INSERT INTO thread_items VALUES ('\(idB)', 'userMessage', 1, '{"content":[{"type":"text","text":"earlier"}]}');
            INSERT INTO thread_items VALUES ('\(idB)', 'userMessage', 5, '{"content":[{"type":"image"},{"type":"text","text":"latest  ask"}]}');
            INSERT INTO thread_items VALUES ('\(idB)', 'agentMessage', 9, '{"content":[{"type":"text","text":"reply"}]}');
            INSERT INTO thread_items VALUES ('\(idB)', 'userMessage', 7, '{"content":[{"type":"image"}]}');
            INSERT INTO thread_items VALUES ('\(idC)', 'userMessage', 1, 'not json');
            """)
        try Data("""
            {"id":"\(idA)","thread_name":"Old name"}
            {"id":"\(idA.uppercased())","thread_name":"Saved name"}
            {"id":"\(idC)","thread_na
            """.utf8).write(to: root.appendingPathComponent(".codex/session_index.jsonl"))

        let sessions = try codex()

        XCTAssertEqual(sessions.map(\.id), [idB, idC, idA])
        XCTAssertEqual(sessions.map(\.title), ["Named in db", "opening c", "Saved name"])
        XCTAssertEqual(sessions.map(\.lastRequest), ["latest ask", nil, nil])
        XCTAssertEqual(sessions.map(\.folder), ["/dev/b b", nil, "/dev/a"])
        XCTAssertEqual(sessions[0].lastActive, Date(timeIntervalSince1970: 300))
        XCTAssertEqual(try codex(limit: 1).map(\.id), [idB])
    }

    func testCodexOlderFormatWithoutHistoryOrNames() throws {
        try codexState(extraColumns: "", rows: """
            INSERT INTO threads VALUES ('\(idA)', 100, '/dev/a', 'one two three four five six seven', 'x', 'cli', 0);
            """)

        let sessions = try codex()

        XCTAssertEqual(sessions.map(\.title), ["one two three four five six…"])
        XCTAssertNil(sessions[0].lastRequest)
    }

    func testCodexMissingIsEmptyAndChangedFormatThrows() throws {
        XCTAssertEqual(try codex(), [])

        try database(".codex/state_7.sqlite", "CREATE TABLE something_else (id TEXT);")
        XCTAssertThrowsError(try codex())
    }

    // MARK: Antigravity

    private func agyDatabase(topLevelColumn: Bool = true, rows: String) throws {
        try database(".gemini/antigravity-cli/conversation_summaries.db", """
            CREATE TABLE conversation_summaries (conversation_id TEXT, title TEXT, preview TEXT, last_modified_time TEXT,
                workspace_uris TEXT, app_data_dir TEXT, parent_conversation_id TEXT\(topLevelColumn ? ", non_top_level NUMERIC" : ""));
            \(rows)
            """)
    }

    private func agy(limit: Int = 30) throws -> [SavedSession] {
        try AgySessionReader(geminiRoot: root.appendingPathComponent(".gemini").path).read(limit: limit)
    }

    func testAgyListsCliConversations() throws {
        let bridge = root.appendingPathComponent(".gemini/chrome-bridge/tab1").absoluteString
        try agyDatabase(rows: """
            INSERT INTO conversation_summaries VALUES ('\(idA)', 'Chart libraries', 'Compare two charting libraries', '2026-12-30 00:28:16.2446776+00:00', '["file:///dev/my%20dash","file:///other"]', 'antigravity-cli', '', 0);
            INSERT INTO conversation_summaries VALUES ('\(idB)', '', 'one two three four five six seven', '2026-12-30 03:00:00.5+02:00', '[]', 'antigravity-cli', '', 0);
            INSERT INTO conversation_summaries VALUES ('\(idC)', 'Later', 'p', '2026-12-30T02:00:00Z', 'not json', 'antigravity-cli', '', 0);
            INSERT INTO conversation_summaries VALUES ('44444444-4444-4444-8444-444444444444', 'App', 'p', '2026-12-31 00:00:00+00:00', '[]', 'antigravity', '', 0);
            INSERT INTO conversation_summaries VALUES ('55555555-5555-4555-8555-555555555555', 'Sub', 'p', '2026-12-31 00:00:00+00:00', '[]', 'antigravity-cli', '\(idA)', 1);
            INSERT INTO conversation_summaries VALUES ('66666666-6666-4666-8666-666666666666', 'Browser', 'p', '2026-12-31 00:00:00+00:00', '["\(bridge)"]', 'antigravity-cli', '', 0);
            INSERT INTO conversation_summaries VALUES ('77777777-7777-4777-8777-777777777777', 'Bad time', 'p', 'yesterday', '[]', 'antigravity-cli', '', 0);
            INSERT INTO conversation_summaries VALUES ('nope', 'Bad id', 'p', '2026-12-31 00:00:00+00:00', '[]', 'antigravity-cli', '', 0);
            """)

        let sessions = try agy()

        XCTAssertEqual(sessions.map(\.id), [idC, idB, idA])
        XCTAssertEqual(sessions.map(\.title), ["Later", "one two three four five six…", "Chart libraries"])
        XCTAssertEqual(sessions.map(\.folder), [nil, nil, "/dev/my dash"])
        XCTAssertEqual(sessions[2].lastRequest, "Compare two charting libraries")
        XCTAssertEqual(try agy(limit: 1).map(\.id), [idC])
    }

    /// How the CLIs leave their databases when they are not running: write-ahead mode, no side files.
    func testReadsWriteAheadDatabaseWithoutChangingIt() throws {
        try agyDatabase(rows: """
            PRAGMA journal_mode = WAL;
            INSERT INTO conversation_summaries VALUES ('\(idA)', 'Top', 'p', '2026-12-30 00:00:00+00:00', '[]', 'antigravity-cli', '', 0);
            PRAGMA wal_checkpoint(TRUNCATE);
            """)
        let folder = root.appendingPathComponent(".gemini/antigravity-cli")
        let file = folder.appendingPathComponent("conversation_summaries.db")
        for suffix in ["-wal", "-shm"] { try? FileManager.default.removeItem(atPath: file.path + suffix) }
        XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: folder.path), ["conversation_summaries.db"])
        let before = try Data(contentsOf: file)

        XCTAssertEqual(try agy().map(\.title), ["Top"])
        XCTAssertEqual(try agy().map(\.title), ["Top"])

        XCTAssertEqual(try Data(contentsOf: file), before)
    }

    func testDatabaseRefusesWrites() throws {
        try agyDatabase(rows: "PRAGMA journal_mode = WAL;")
        let path = root.appendingPathComponent(".gemini/antigravity-cli/conversation_summaries.db").path
        let database = try SQLiteDatabase(readOnly: path)

        XCTAssertThrowsError(try database.query("DELETE FROM conversation_summaries"))
        XCTAssertThrowsError(try database.query("CREATE TABLE x (y TEXT)"))
        XCTAssertThrowsError(try SQLiteDatabase(readOnly: root.appendingPathComponent("missing.db").path))
    }

    func testAgyOlderFormatUsesParent() throws {
        try agyDatabase(topLevelColumn: false, rows: """
            INSERT INTO conversation_summaries VALUES ('\(idA)', 'Top', 'p', '2026-12-30 00:00:00+00:00', '[]', 'antigravity-cli', '');
            INSERT INTO conversation_summaries VALUES ('\(idB)', 'Child', 'p', '2026-12-30 00:00:00+00:00', '[]', 'antigravity-cli', '\(idA)');
            """)

        XCTAssertEqual(try agy().map(\.title), ["Top"])
    }

    func testAgyMissingIsEmptyAndUnreadableTimesThrow() throws {
        XCTAssertEqual(try agy(), [])

        try agyDatabase(rows: """
            INSERT INTO conversation_summaries VALUES ('\(idA)', 'T', 'p', '1798590496', '[]', 'antigravity-cli', '', 0);
            """)
        XCTAssertThrowsError(try agy())
    }

    func testAgyTimes() {
        let base = Date(timeIntervalSince1970: 1_798_590_496) // 2026-12-30 00:28:16 UTC
        XCTAssertEqual(AgySessionReader.parseTime("2026-12-30 00:28:16+00:00"), base)
        XCTAssertEqual(AgySessionReader.parseTime("2026-12-30 00:28:16"), base)
        XCTAssertEqual(AgySessionReader.parseTime("2026-12-30T00:28:16Z"), base)
        XCTAssertEqual(AgySessionReader.parseTime("2026-12-30 02:28:16 +0200"), base)
        XCTAssertEqual(AgySessionReader.parseTime("2026-12-29 19:28:16.2500000-05:00")!.timeIntervalSince(base), 0.25, accuracy: 0.001)
        XCTAssertNil(AgySessionReader.parseTime("soon"))
        XCTAssertNil(AgySessionReader.parseTime(nil))
    }

    // MARK: Service

    private struct FakeReader: SessionReader {
        let cliId: String
        var sessions: [SavedSession] = []
        var fails = false

        func read(limit: Int) throws -> [SavedSession] {
            if fails { throw SQLiteError(description: "changed") }
            return Array(sessions.prefix(limit))
        }
    }

    func testServiceMergesNewestFirstAndReportsMore() {
        let service = SessionService(readers: [
            FakeReader(cliId: "claude", sessions: [session(id: idA, folder: root.path, at: 30), session(id: idB, folder: "/no/such/folder", at: 10)]),
            FakeReader(cliId: "codex", sessions: [session("codex", id: idC, folder: nil, at: 20)]),
            FakeReader(cliId: "agy", fails: true),
        ])

        let all = service.load(cliIds: ["claude", "codex", "agy"], count: 30)
        XCTAssertEqual(all.sessions.map(\.id), [idA, idC, idB])
        XCTAssertEqual(all.sessions.map(\.folderExists), [true, false, false])
        XCTAssertEqual(all.unreadableClis, ["agy"])
        XCTAssertFalse(all.hasMore)

        let first = service.load(cliIds: ["claude", "codex"], count: 2)
        XCTAssertEqual(first.sessions.map(\.id), [idA, idC])
        XCTAssertTrue(first.hasMore)
        XCTAssertEqual(first.unreadableClis, [])

        // A hidden or missing CLI is not read at all.
        XCTAssertEqual(service.load(cliIds: ["codex"], count: 30).sessions.map(\.id), [idC])
        XCTAssertEqual(service.load(cliIds: [], count: 30), SessionPage(sessions: []))
    }

    func testServiceTreatsAFileAsAMissingFolder() throws {
        let file = root.appendingPathComponent("file.txt")
        try Data().write(to: file)
        let service = SessionService(readers: [FakeReader(cliId: "claude", sessions: [session(folder: file.path)])])

        XCTAssertEqual(service.load(cliIds: ["claude"], count: 5).sessions.map(\.folderExists), [false])
    }

    // MARK: Terminal

    func testResumeArguments() throws {
        XCTAssertEqual(try TerminalLauncher.arguments(for: session("claude")), ["--resume", idA])
        XCTAssertEqual(try TerminalLauncher.arguments(for: session("codex")), ["resume", idA])
        XCTAssertEqual(try TerminalLauncher.arguments(for: session("agy")), ["--conversation", idA])
        XCTAssertThrowsError(try TerminalLauncher.arguments(for: session("gemini")))
        XCTAssertThrowsError(try TerminalLauncher.arguments(for: session(id: "\(idA); rm -rf ~")))
    }

    func testScriptText() throws {
        let text = try TerminalLauncher.script(session: session(folder: "/dev/Bob's app"), cliPath: "/opt/my bin/claude")

        XCTAssertEqual(text, """
            #!/bin/zsh
            rm -f -- "$0"
            cd -- '/dev/Bob'\\''s app' || exit 1
            exec '/opt/my bin/claude' --resume \(idA)

            """)
        XCTAssertThrowsError(try TerminalLauncher.script(session: session(folder: nil), cliPath: "/bin/x"))
        XCTAssertThrowsError(try TerminalLauncher.script(session: session(folder: "/a\0b"), cliPath: "/bin/x"))
    }

    func testTerminalChoices() {
        XCTAssertEqual(TerminalLauncher.available(iTermInstalled: false), [.terminal])
        XCTAssertEqual(TerminalLauncher.available(iTermInstalled: true), [.terminal, .iTerm])
        XCTAssertEqual(TerminalLauncher.resolve(saved: "iTerm", iTermInstalled: true), .iTerm)
        XCTAssertEqual(TerminalLauncher.resolve(saved: "iTerm", iTermInstalled: false), .terminal)
        for saved in [nil, "", "Default", "WindowsTerminal", "PowerShell", "terminal"] {
            XCTAssertEqual(TerminalLauncher.resolve(saved: saved, iTermInstalled: true), .terminal)
        }
    }

    /// Runs the real script with a stand-in CLI, in folders whose names try to break out of the quoting.
    func testScriptRunsInAwkwardFoldersWithoutTheShellReadingThem() throws {
        let fm = FileManager.default
        let names = ["plain", "R&D; Bob's \"app\"", "$(touch INJECTED)`touch INJECTED`", "a'; touch INJECTED; echo '",
                     "line\nbreak", "-rf", "~", "é 日本 🙂", "back\\slash'\\''"]
        for name in names {
            let folder = root.appendingPathComponent("case-\(UUID().uuidString)").appendingPathComponent(name)
            try fm.createDirectory(at: folder, withIntermediateDirectories: true)
            // The stand-in CLI records its arguments and the folder it was started in.
            let cli = folder.appendingPathComponent("fake cli's $HOME")
            try Data("#!/bin/sh\nprintf '%s\\n' \"$@\" > args.txt\npwd -P > cwd.txt\n".utf8).write(to: cli)
            try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: cli.path)

            let text = try TerminalLauncher.script(session: session("codex", folder: folder.path), cliPath: cli.path)
            let script = try TerminalLauncher.writeScript(text, in: root.appendingPathComponent("scripts"))
            XCTAssertEqual(try fm.attributesOfItem(atPath: script.path)[.posixPermissions] as? Int, 0o700)

            let process = Process()
            process.executableURL = script
            process.currentDirectoryURL = root
            try process.run()
            process.waitUntilExit()

            XCTAssertEqual(process.terminationStatus, 0, name)
            let args = try String(contentsOf: folder.appendingPathComponent("args.txt"), encoding: .utf8)
            XCTAssertEqual(args, "resume\n\(idA)\n", name)
            let cwd = try String(contentsOf: folder.appendingPathComponent("cwd.txt"), encoding: .utf8)
            // Compared as resolved paths: the temporary folder is reached through a symbolic link.
            XCTAssertEqual(URL(fileURLWithPath: String(cwd.dropLast())).resolvingSymlinksInPath().path,
                           folder.resolvingSymlinksInPath().path, name)
            XCTAssertFalse(fm.fileExists(atPath: script.path), "the script should delete itself")
            for place in [root!, folder, folder.deletingLastPathComponent()] {
                XCTAssertFalse(fm.fileExists(atPath: place.appendingPathComponent("INJECTED").path), name)
            }
        }
    }

    func testScriptStopsWhenTheFolderIsGone() throws {
        let marker = root.appendingPathComponent("ran.txt")
        let cli = root.appendingPathComponent("cli")
        try Data("#!/bin/sh\ntouch '\(marker.path)'\n".utf8).write(to: cli)
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: cli.path)

        let text = try TerminalLauncher.script(session: session(folder: root.appendingPathComponent("gone").path), cliPath: cli.path)
        let process = Process()
        process.executableURL = try TerminalLauncher.writeScript(text, in: root.appendingPathComponent("scripts"))
        process.standardError = FileHandle.nullDevice
        try process.run()
        process.waitUntilExit()

        XCTAssertNotEqual(process.terminationStatus, 0)
        XCTAssertFalse(FileManager.default.fileExists(atPath: marker.path))
    }

    // MARK: Settings

    func testTerminalSettingRoundTripsAndKeepsUnknownNames() throws {
        let file = root.appendingPathComponent("settings.json")
        XCTAssertNil(SettingsService.load(from: file).terminal)

        var settings = WidgetSettings()
        settings.terminal = TerminalChoice.iTerm.rawValue
        SettingsService.save(settings, to: file)
        XCTAssertEqual(SettingsService.load(from: file).terminal, "iTerm")

        // A file from the Windows widget: the name means the default here, and the other settings survive.
        try Data(#"{"ThemeId":"tokyo","Terminal":"WindowsTerminal","IsCollapsed":true}"#.utf8).write(to: file)
        let windows = SettingsService.load(from: file)
        XCTAssertEqual(windows.terminal, "WindowsTerminal")
        XCTAssertEqual(windows.themeId, "tokyo")
        XCTAssertTrue(windows.isCollapsed)
        XCTAssertEqual(TerminalLauncher.resolve(saved: windows.terminal, iTermInstalled: true), .terminal)

        try Data(#"{"ThemeId":"nord","Terminal":7}"#.utf8).write(to: file)
        XCTAssertNil(SettingsService.load(from: file).terminal)
        XCTAssertEqual(SettingsService.load(from: file).themeId, "nord")
    }
}

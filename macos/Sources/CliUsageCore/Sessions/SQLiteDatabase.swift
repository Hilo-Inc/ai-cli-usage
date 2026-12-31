import Foundation
import SQLite3

struct SQLiteError: Error, CustomStringConvertible {
    let description: String
}

/// A small read-only wrapper over the system SQLite. The CLIs' databases are never changed.
final class SQLiteDatabase {
    private var handle: OpaquePointer?

    /// Not opened as `immutable`: the CLI may be writing, and an immutable read could be wrong.
    init(readOnly path: String) throws {
        if try open(path, SQLITE_OPEN_READONLY) { return }

        // The CLIs keep their databases in write-ahead mode. While none is running, the two
        // side files SQLite needs for that mode do not exist, and a read-only connection may
        // not create them. Let SQLite create them, and refuse every change to the data itself.
        sqlite3_close(handle)
        handle = nil
        guard try open(path, SQLITE_OPEN_READWRITE) else { throw lastError() }
    }

    /// False when the database opened but cannot be read with these flags.
    private func open(_ path: String, _ flags: Int32) throws -> Bool {
        let status = sqlite3_open_v2(path, &handle, flags, nil)
        guard status == SQLITE_OK else {
            let error = handle == nil ? SQLiteError(description: "error \(status)") : lastError()
            sqlite3_close(handle)
            handle = nil
            throw error
        }
        sqlite3_busy_timeout(handle, 2000)
        guard sqlite3_exec(handle, "PRAGMA query_only = ON", nil, nil, nil) == SQLITE_OK else { return false }
        // Opening is lazy: the file is first touched by a query.
        let probe = sqlite3_exec(handle, "SELECT count(*) FROM sqlite_master", nil, nil, nil)
        if probe == SQLITE_OK { return true }
        if probe == SQLITE_CANTOPEN { return false }
        throw lastError()
    }

    deinit { sqlite3_close(handle) }

    func hasColumn(table: String, column: String) throws -> Bool {
        // Table names cannot be bound; callers pass fixed names only.
        var found = false
        try query("PRAGMA table_info(\(table))") { row in
            found = row[1] == column
            return !found
        }
        return found
    }

    func query(_ sql: String, _ bindings: [String] = []) throws -> [[String?]] {
        var rows: [[String?]] = []
        try query(sql, bindings) { rows.append($0); return true }
        return rows
    }

    /// Calls `each` with every row, as text, until it returns false.
    func query(_ sql: String, _ bindings: [String] = [], each: ([String?]) throws -> Bool) throws {
        var statement: OpaquePointer?
        guard sqlite3_prepare_v2(handle, sql, -1, &statement, nil) == SQLITE_OK else { throw lastError() }
        defer { sqlite3_finalize(statement) }

        // SQLITE_TRANSIENT: SQLite copies the text, because the Swift string does not outlive the call.
        let transient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)
        for (index, value) in bindings.enumerated() {
            guard sqlite3_bind_text(statement, Int32(index + 1), value, -1, transient) == SQLITE_OK else {
                throw lastError()
            }
        }

        let columns = sqlite3_column_count(statement)
        while true {
            let status = sqlite3_step(statement)
            if status == SQLITE_DONE { return }
            guard status == SQLITE_ROW else { throw lastError() }
            let row = (0..<columns).map { column -> String? in
                sqlite3_column_text(statement, column).map { String(cString: $0) }
            }
            if try !each(row) { return }
        }
    }

    private func lastError() -> SQLiteError {
        SQLiteError(description: String(cString: sqlite3_errmsg(handle)))
    }
}

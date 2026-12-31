using System.IO;
using System.Runtime.InteropServices;

namespace CliUsageWidget.Native;

/// <summary>
/// Reads databases with the SQLite that ships in Windows, so no package is needed.
/// Read-only by design. Every error is an <see cref="IOException"/>.
/// </summary>
public sealed class WinSqlite : IDisposable
{
    private const string Library = "winsqlite3.dll";
    private const int Ok = 0;
    private const int RowReady = 100;
    private const int Done = 101;
    private const int OpenReadOnlyFlag = 1;
    private const int BusyTimeoutMs = 1000;
    private static readonly IntPtr CopyValue = new(-1);

    private IntPtr _db;

    private WinSqlite(IntPtr db) => _db = db;

    public static WinSqlite OpenReadOnly(string path)
    {
        int result = sqlite3_open_v2(path, out var handle, OpenReadOnlyFlag, IntPtr.Zero);
        // SQLite returns a handle to close even when opening fails.
        var database = new WinSqlite(handle);
        try
        {
            database.Check(result);
            database.Check(sqlite3_busy_timeout(handle, BusyTimeoutMs));
            return database;
        }
        catch
        {
            database.Dispose();
            throw;
        }
    }

    /// <summary>Rows as they are read, with every value as text.</summary>
    public IEnumerable<string?[]> Query(string sql, params string[] parameters)
    {
        Check(sqlite3_prepare_v2(_db, sql, -1, out var statement, IntPtr.Zero));
        try
        {
            for (int i = 0; i < parameters.Length; i++)
            {
                Check(sqlite3_bind_text(statement, i + 1, parameters[i], -1, CopyValue));
            }

            var columns = sqlite3_column_count(statement);
            int result;
            while ((result = sqlite3_step(statement)) == RowReady)
            {
                var row = new string?[columns];
                for (int i = 0; i < columns; i++)
                {
                    row[i] = Marshal.PtrToStringUTF8(sqlite3_column_text(statement, i));
                }
                yield return row;
            }
            if (result != Done) Check(result);
        }
        finally
        {
            sqlite3_finalize(statement);
        }
    }

    public bool HasColumn(string table, string column) =>
        Query("SELECT 1 FROM pragma_table_info(?) WHERE name = ?", table, column).Any();

    public void Dispose()
    {
        if (_db == IntPtr.Zero) return;
        sqlite3_close_v2(_db);
        _db = IntPtr.Zero;
    }

    private void Check(int result)
    {
        if (result == Ok) return;
        var message = _db == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(sqlite3_errmsg(_db));
        throw new IOException($"SQLite error {result}: {message}");
    }

    [DllImport(Library, CallingConvention = CallingConvention.StdCall)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_open_v2(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db, int flags, IntPtr vfs);

    [DllImport(Library, CallingConvention = CallingConvention.StdCall)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);

    [DllImport(Library, CallingConvention = CallingConvention.StdCall)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_prepare_v2(
        IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);

    [DllImport(Library, CallingConvention = CallingConvention.StdCall)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_bind_text(
        IntPtr statement, int index, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, int length, IntPtr destructor);

    [DllImport(Library, CallingConvention = CallingConvention.StdCall)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_step(IntPtr statement);

    [DllImport(Library, CallingConvention = CallingConvention.StdCall)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_column_count(IntPtr statement);

    [DllImport(Library, CallingConvention = CallingConvention.StdCall)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);

    [DllImport(Library, CallingConvention = CallingConvention.StdCall)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_finalize(IntPtr statement);

    [DllImport(Library, CallingConvention = CallingConvention.StdCall)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr sqlite3_errmsg(IntPtr db);

    [DllImport(Library, CallingConvention = CallingConvention.StdCall)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_close_v2(IntPtr db);
}

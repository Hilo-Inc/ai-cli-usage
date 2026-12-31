using System.Runtime.InteropServices;

namespace CliUsageWidget.Tests;

/// <summary>Builds fixture databases. Test-only, so the app itself has no way to write one.</summary>
internal static class TestDatabase
{
    private const int ReadWriteCreate = 6;

    public static void Create(string path, string sql)
    {
        Assert.Equal(0, sqlite3_open_v2(path, out var db, ReadWriteCreate, IntPtr.Zero));
        try { Assert.Equal(0, sqlite3_exec(db, sql, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)); }
        finally { sqlite3_close(db); }
    }

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int sqlite3_open_v2(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db, int flags, IntPtr vfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int sqlite3_exec(
        IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr callback, IntPtr argument, IntPtr error);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int sqlite3_close(IntPtr db);
}

using System.Globalization;
using System.IO;
using System.Text.Json;
using CliUsageWidget.Native;

namespace CliUsageWidget.Services.Sessions;

/// <summary>Reads the thread databases in ~/.codex.</summary>
public sealed class CodexSessionReader(string codexRoot) : ISessionReader
{
    public string CliId => "codex";

    public IEnumerable<SavedSession> Read()
    {
        if (NewestDatabase("state_") is not { } statePath) yield break;

        using var state = WinSqlite.OpenReadOnly(statePath);
        using var history = OpenHistory();
        var savedNames = ReadSavedNames();

        // Older versions lack these two columns.
        var name = state.HasColumn("threads", "name") ? "name" : "NULL";
        var userThreads = state.HasColumn("threads", "thread_source")
            ? "AND (thread_source IS NULL OR thread_source = 'user')"
            : "";
        var rows = state.Query(
            $"SELECT id, updated_at, cwd, first_user_message, {name} FROM threads " +
            $"WHERE source = 'cli' AND archived = 0 {userThreads} ORDER BY updated_at DESC");

        foreach (var row in rows)
        {
            if (!Guid.TryParseExact(row[0], "D", out var id)) continue;

            yield return new SavedSession(
                CliId, id,
                SessionText.Title(savedNames.GetValueOrDefault(id) ?? row[4], row[3]),
                SessionText.Request(LastRequest(history, row[0]!)),
                Folder(row[2]),
                DateTimeOffset.FromUnixTimeSeconds(long.Parse(row[1]!, CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>The number in the file name goes up when Codex changes its format.</summary>
    private string? NewestDatabase(string prefix)
    {
        if (!Directory.Exists(codexRoot)) return null;
        return Directory.EnumerateFiles(codexRoot, prefix + "*.sqlite")
            .Select(path => (Path: path, Version: Version(path)))
            .Where(file => file.Version >= 0)
            .OrderByDescending(file => file.Version)
            .FirstOrDefault().Path;

        int Version(string path) =>
            int.TryParse(Path.GetFileNameWithoutExtension(path)[prefix.Length..],
                NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : -1;
    }

    /// <summary>Sessions can still be listed and resumed without the history, so a failure is not an error.</summary>
    private WinSqlite? OpenHistory()
    {
        try
        {
            return NewestDatabase("thread_history_") is { } path ? WinSqlite.OpenReadOnly(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string? LastRequest(WinSqlite? history, string threadId)
    {
        if (history == null) return null;
        try
        {
            return history
                .Query("SELECT item_json FROM thread_items WHERE thread_id = ? AND item_type = 'userMessage' " +
                       "ORDER BY rollout_ordinal DESC", threadId)
                .Select(row => MessageText(row[0]!))
                .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? MessageText(string json)
    {
        using var item = JsonDocument.Parse(json);
        return item.RootElement.TryGetProperty("content", out var content)
            ? string.Join('\n', SessionJson.TextParts(content))
            : null;
    }

    /// <summary>Names the user or Codex gave to threads. A later line replaces an earlier one.</summary>
    private Dictionary<Guid, string> ReadSavedNames()
    {
        var names = new Dictionary<Guid, string>();
        try
        {
            using var stream = new FileStream(Path.Combine(codexRoot, "session_index.jsonl"),
                FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                try
                {
                    using var entry = JsonDocument.Parse(line);
                    if (Guid.TryParse(SessionJson.Text(entry.RootElement, "id"), out var id) &&
                        SessionJson.Text(entry.RootElement, "thread_name") is { } name)
                    {
                        names[id] = name;
                    }
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException)
                {
                    // Codex may be halfway through writing the last line.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No saved names: titles come from the database.
        }
        return names;
    }

    private static string? Folder(string? cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd)) return null;
        if (cwd.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + cwd[8..];
        return cwd.StartsWith(@"\\?\", StringComparison.Ordinal) ? cwd[4..] : cwd;
    }
}

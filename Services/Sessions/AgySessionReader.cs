using System.Globalization;
using System.IO;
using System.Text.Json;
using CliUsageWidget.Native;

namespace CliUsageWidget.Services.Sessions;

/// <summary>Reads the Antigravity CLI's conversation list in ~/.gemini.</summary>
public sealed class AgySessionReader(string geminiRoot) : ISessionReader
{
    public string CliId => "agy";

    public IEnumerable<SavedSession> Read()
    {
        var path = Path.Combine(geminiRoot, "antigravity-cli", "conversation_summaries.db");
        if (!File.Exists(path)) return [];

        using var database = WinSqlite.OpenReadOnly(path);
        // Older versions lack the column and only record the parent.
        var topLevel = database.HasColumn("conversation_summaries", "non_top_level")
            ? "non_top_level = 0"
            : "(parent_conversation_id IS NULL OR parent_conversation_id = '')";
        var rows = database.Query(
            "SELECT conversation_id, title, preview, last_modified_time, workspace_uris FROM conversation_summaries " +
            $"WHERE app_data_dir = 'antigravity-cli' AND last_modified_time IS NOT NULL AND {topLevel}").ToList();

        var sessions = new List<SavedSession>();
        var anyTime = false;
        foreach (var row in rows)
        {
            if (!DateTimeOffset.TryParse(
                    row[3], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)) continue;
            anyTime = true;
            if (ReadSession(row, time) is { } session) sessions.Add(session);
        }
        // One bad row is skipped, but if all are bad the format has changed.
        if (rows.Count > 0 && !anyTime) throw new FormatException("No conversation has a readable time.");

        // Sorted here because the times are text and can have different offsets.
        return sessions.OrderByDescending(s => s.LastActive).ToList();
    }

    private SavedSession? ReadSession(string?[] row, DateTimeOffset time)
    {
        if (!Guid.TryParseExact(row[0], "D", out var id)) return null;

        var workspaces = Workspaces(row[4]);
        if (workspaces.Any(IsChromeExtension)) return null;

        return new SavedSession(
            CliId, id,
            SessionText.Title(row[1], row[2]),
            SessionText.Request(row[2]),
            workspaces.FirstOrDefault(),
            time);
    }

    /// <summary>The user's Chrome extension starts these, and they are not useful to resume.</summary>
    private bool IsChromeExtension(string? workspace) =>
        workspace != null && (workspace + @"\").StartsWith(
            Path.Combine(geminiRoot, "chrome-bridge") + @"\", StringComparison.OrdinalIgnoreCase);

    private static List<string?> Workspaces(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return (JsonSerializer.Deserialize<List<string?>>(json) ?? []).Select(FolderFromUri).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? FolderFromUri(string? text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || !uri.IsFile) return null;

        var path = uri.LocalPath;
        // An encoded drive colon, as in file:///c%3A/dev, comes back as /c:/dev.
        if (path.Length > 2 && path[0] == '/' && char.IsAsciiLetter(path[1]) && path[2] == ':') path = path[1..];
        return path.Replace('/', '\\');
    }
}

using System.IO;
using System.Text;
using System.Text.Json;
using static CliUsageWidget.Services.Sessions.SessionJson;

namespace CliUsageWidget.Services.Sessions;

/// <summary>
/// Reads the transcripts in ~/.claude/projects. They can exceed 50 MB, so only
/// the start of each file and as much of its end as needed is read.
/// </summary>
public sealed class ClaudeSessionReader(
    string claudeRoot, int blockSize = 256 * 1024, long maxScan = 16 * 1024 * 1024) : ISessionReader
{
    private const int EdgeSize = 64 * 1024;

    public string CliId => "claude";

    public IEnumerable<SavedSession> Read()
    {
        var projects = new DirectoryInfo(Path.Combine(claudeRoot, "projects"));
        if (!projects.Exists) return [];

        // Top level only: subfolders hold sub-agent runs.
        return projects.EnumerateDirectories()
            .SelectMany(Transcripts)
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Select(ReadSession)
            .OfType<SavedSession>();
    }

    /// <summary>Empty for a folder that is a broken link, was just deleted, or can't be opened.</summary>
    private static FileInfo[] Transcripts(DirectoryInfo folder)
    {
        try
        {
            return folder.GetFiles("*.jsonl");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private SavedSession? ReadSession(FileInfo file)
    {
        if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "D", out var id)) return null;

        try
        {
            // Claude may be writing to this file, or deleting it, right now.
            using var stream = new FileStream(
                file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);

            var head = ReadHead(stream);
            if (head.Select(r => r.Entrypoint).FirstOrDefault(e => e != null) != "cli") return null;

            var opening = head.Select(r => r.Prompt).FirstOrDefault(p => p != null);
            var last = LinesFromEnd(stream, maxScan)
                .Where(line => line.AsSpan().IndexOf("\"user\""u8) >= 0)
                .Select(line => Parse(line)?.Prompt)
                .FirstOrDefault(p => p != null);
            if (opening == null && last == null) return null;

            return new SavedSession(
                CliId, id,
                SessionText.Title(FindTitle(stream), opening ?? last),
                SessionText.Request(last),
                head.Select(r => r.Cwd).FirstOrDefault(c => c != null),
                new DateTimeOffset(file.LastWriteTimeUtc));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The first records, and more until one names the entrypoint: a pasted
    /// screenshot can make the first message several megabytes long.
    /// </summary>
    private List<Record> ReadHead(FileStream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, false, EdgeSize, leaveOpen: true);
        var records = new List<Record>();
        var found = false;
        for (long read = 0; read < (found ? EdgeSize : maxScan) && reader.ReadLine() is { } line; read += line.Length)
        {
            if (Parse(Encoding.UTF8.GetBytes(line)) is not { } record) continue;
            records.Add(record);
            found |= record.Entrypoint != null;
        }
        return records;
    }

    /// <summary>A name the user set, otherwise the latest one Claude generated.</summary>
    private string? FindTitle(FileStream stream)
    {
        string? generated = null;
        foreach (var line in LinesFromEnd(stream, EdgeSize))
        {
            if (Parse(line) is not { } record) continue;
            if (record.CustomTitle != null) return record.CustomTitle;
            generated ??= record.AiTitle;
        }
        return generated;
    }

    /// <summary>Whole lines, last first. Lines stay bytes, so a block never splits a character.</summary>
    private IEnumerable<byte[]> LinesFromEnd(FileStream stream, long limit)
    {
        long position = stream.Length;
        long stop = Math.Max(0, position - limit);
        byte[] rest = [];

        while (position > stop)
        {
            int size = (int)Math.Min(blockSize, position - stop);
            position -= size;
            var buffer = new byte[size + rest.Length];
            stream.Position = position;
            stream.ReadExactly(buffer, 0, size);
            rest.CopyTo(buffer, size);

            int end = buffer.Length;
            // The rest has no line break, so only the new block is searched.
            for (int i = Array.LastIndexOf(buffer, (byte)'\n', size - 1);
                 i >= 0;
                 i = i == 0 ? -1 : Array.LastIndexOf(buffer, (byte)'\n', i - 1))
            {
                yield return buffer[(i + 1)..end];
                end = i;
            }
            rest = buffer[..end];
        }

        if (position == 0) yield return rest;
    }

    private sealed record Record(
        string? Entrypoint, string? Cwd, string? Prompt, string? CustomTitle, string? AiTitle);

    /// <summary>Null for a line that is cut off, still being written, or not in the expected form.</summary>
    private static Record? Parse(ReadOnlyMemory<byte> line)
    {
        if (line.IsEmpty) return null;
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            var type = Text(root, "type");
            return new Record(
                Text(root, "entrypoint"),
                Text(root, "cwd"),
                type == "user" ? Prompt(root) : null,
                type == "custom-title" ? Text(root, "customTitle") : null,
                type == "ai-title" ? Text(root, "aiTitle") : null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>What the user typed, or null for tool results, summaries and system text.</summary>
    private static string? Prompt(JsonElement root)
    {
        if (IsTrue(root, "isMeta") || IsTrue(root, "isSidechain") || IsTrue(root, "isCompactSummary")) return null;
        if (!root.TryGetProperty("message", out var message) ||
            !message.TryGetProperty("content", out var content)) return null;

        var parts = content.ValueKind == JsonValueKind.Array
            ? TextParts(content)
            : [content.GetString()];
        var typed = parts.Where(IsTyped).ToList();
        return typed.Count == 0 ? null : string.Join('\n', typed);
    }

    private static bool IsTyped(string? text)
    {
        var start = text.AsSpan().TrimStart();
        return !start.IsEmpty && start[0] != '<' && !start.StartsWith("[Request interrupted");
    }

    private static bool IsTrue(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}

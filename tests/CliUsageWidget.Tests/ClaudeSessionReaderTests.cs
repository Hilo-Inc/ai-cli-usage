using System.IO;
using System.Text;
using CliUsageWidget.Services.Sessions;

namespace CliUsageWidget.Tests;

public sealed class ClaudeSessionReaderTests : IDisposable
{
    private const string First = """{"type":"user","entrypoint":"cli","cwd":"C:\\dev\\app","message":{"role":"user","content":"first request"}}""";
    private const string Last = """{"type":"user","entrypoint":"cli","message":{"role":"user","content":[{"type":"text","text":"last request"}]}}""";
    private const string SavedTitle = """{"type":"ai-title","aiTitle":"Saved title"}""";
    private static readonly DateTime Modified = new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("claude-");

    public void Dispose() => _root.Delete(recursive: true);

    private string Write(string relativePath, DateTime modified, params string[] lines)
    {
        var path = Path.Combine(_root.FullName, "projects", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join('\n', lines) + "\n");
        File.SetLastWriteTimeUtc(path, modified);
        return path;
    }

    private string WriteSession(params string[] lines) =>
        Write(Path.Combine("C--dev-app", $"{Guid.NewGuid()}.jsonl"), Modified, lines);

    private List<SavedSession> Read() => new ClaudeSessionReader(_root.FullName).Read().ToList();

    private static string User(string content, string extra = "") =>
        $$$"""{"type":"user"{{{extra}}},"message":{"role":"user","content":{{{content}}}}}""";

    [Fact]
    public void Normal()
    {
        var path = WriteSession(First, Last, SavedTitle);

        var session = Assert.Single(Read());

        Assert.Equal("claude", session.CliId);
        Assert.Equal(Path.GetFileNameWithoutExtension(path), session.Id.ToString());
        Assert.Equal("Saved title", session.Title);
        Assert.Equal("last request", session.LastRequest);
        Assert.Equal(@"C:\dev\app", session.Folder);
        Assert.Equal(new DateTimeOffset(Modified), session.LastActive);
    }

    [Fact]
    public void NewestFileFirst()
    {
        string Line(string text) => User($"\"{text}\"", ",\"entrypoint\":\"cli\"");
        Write($@"a\{Guid.NewGuid()}.jsonl", Modified.AddHours(-2), Line("oldest"));
        Write($@"b\{Guid.NewGuid()}.jsonl", Modified, Line("newest"));
        Write($@"a\{Guid.NewGuid()}.jsonl", Modified.AddHours(-1), Line("middle"));

        Assert.Equal(["newest", "middle", "oldest"], Read().Select(s => s.Title));
    }

    [Fact]
    public void CustomTitle_BeatsLaterAiTitle()
    {
        WriteSession(First,
            """{"type":"custom-title","customTitle":"Old name"}""",
            """{"type":"custom-title","customTitle":"My name"}""",
            SavedTitle);

        Assert.Equal("My name", Assert.Single(Read()).Title);
    }

    [Fact]
    public void Untitled_UsesOpeningPrompt()
    {
        WriteSession(First, Last);

        Assert.Equal("first request", Assert.Single(Read()).Title);
    }

    [Theory]
    [InlineData("sdk-cli")]
    [InlineData("claude-desktop")]
    public void SdkOrDesktopRun_IsSkipped(string entrypoint)
    {
        WriteSession(First.Replace("\"cli\"", $"\"{entrypoint}\""), SavedTitle);

        Assert.Empty(Read());
    }

    [Fact]
    public void SubagentFile_IsSkipped()
    {
        Write($@"x\{Guid.NewGuid()}\subagents\agent-1.jsonl", Modified, First);
        Write($@"x\{Guid.NewGuid()}\subagents\{Guid.NewGuid()}.jsonl", Modified, First);

        Assert.Empty(Read());
    }

    [Fact]
    public void NonUuidName_IsSkipped()
    {
        Write(@"x\notes.jsonl", Modified, First);

        Assert.Empty(Read());
    }

    [Fact]
    public void Compacted_ShowsRealRequest()
    {
        WriteSession(First, Last, User("\"This session is being continued\"", ",\"isCompactSummary\":true"));

        Assert.Equal("last request", Assert.Single(Read()).LastRequest);
    }

    [Theory]
    [InlineData("\"skill text\"", ",\"isMeta\":true")]
    [InlineData("\"sub-agent prompt\"", ",\"isSidechain\":true")]
    [InlineData("""[{"type":"tool_result","content":"output"}]""", "")]
    [InlineData("\"<command-name>/clear</command-name>\"", "")]
    [InlineData("""[{"type":"text","text":"<system-reminder>x</system-reminder>"}]""", "")]
    [InlineData("""[{"type":"text","text":"[Request interrupted by user]"}]""", "")]
    [InlineData("\"broken \\ud83d emoji\"", "")]
    [InlineData("5", "")]
    public void NonRequests_ArePassedOver(string content, string extra)
    {
        WriteSession(First, Last, User(content, extra));

        Assert.Equal("last request", Assert.Single(Read()).LastRequest);
    }

    [Fact]
    public void WrapperPartsBesideText_AreDropped()
    {
        WriteSession(First, User("""[{"type":"text","text":"<ide_opened_file>a.cs</ide_opened_file>"},{"type":"text","text":"real one"}]"""));

        Assert.Equal("real one", Assert.Single(Read()).LastRequest);
    }

    [Fact]
    public void FileOpenAndHalfWritten_IsListed()
    {
        var path = WriteSession(First, Last);
        using var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        writer.Write("""{"type":"user","mess"""u8);
        writer.Flush();

        Assert.Equal("last request", Assert.Single(Read()).LastRequest);
    }

    [Fact]
    public void RequestAcrossBlocks_IsWhole()
    {
        WriteSession(First, User("\"é😀 across blocks\""), """{"type":"system"}""");

        var session = Assert.Single(new ClaudeSessionReader(_root.FullName, blockSize: 16).Read());

        Assert.Equal("é😀 across blocks", session.LastRequest);
    }

    [Fact]
    public void RequestBeyondScanLimit_IsOmitted()
    {
        WriteSession(First, """{"type":"assistant","text":"a long enough answer to fill the scan"}""");

        var session = Assert.Single(new ClaudeSessionReader(_root.FullName, blockSize: 16, maxScan: 40).Read());

        Assert.Null(session.LastRequest);
        Assert.Equal("first request", session.Title);
    }

    [Fact]
    public void LongTranscript_FindsBothEnds()
    {
        var filler = Enumerable.Repeat($$"""{"type":"assistant","text":"{{new string('x', 1000)}}"}""", 300).ToArray();
        WriteSession([First, .. filler, Last, .. filler, SavedTitle]);

        var session = Assert.Single(Read());

        Assert.Equal("Saved title", session.Title);
        Assert.Equal("last request", session.LastRequest);
        Assert.Equal(@"C:\dev\app", session.Folder);
    }

    /// <summary>A pasted screenshot is stored in the line itself, before the fields that describe the session.</summary>
    private static string FirstWithImage(string entrypoint, int size) =>
        """{"type":"user","message":{"role":"user","content":[{"type":"image","data":"IMAGE"},{"type":"text","text":"look at this"}]},"entrypoint":"ENTRY","cwd":"C:\\dev\\app"}"""
            .Replace("IMAGE", new string('A', size)).Replace("ENTRY", entrypoint);

    [Theory]
    [InlineData(100_000)]
    [InlineData(3_000_000)]
    public void LargeFirstMessage_IsListed(int size)
    {
        WriteSession(FirstWithImage("cli", size), Last);

        var session = Assert.Single(Read());

        Assert.Equal("look at this", session.Title);
        Assert.Equal("last request", session.LastRequest);
        Assert.Equal(@"C:\dev\app", session.Folder);
    }

    [Fact]
    public void LargeFirstMessage_FromSdk_IsSkipped()
    {
        WriteSession(FirstWithImage("sdk-cli", 100_000), Last);

        Assert.Empty(Read());
    }

    [Fact]
    public void BrokenProjectLink_HidesNothingElse()
    {
        WriteSession(First);
        var target = _root.CreateSubdirectory("gone");
        var link = Path.Combine(_root.FullName, "projects", "link");
        // A junction, because a symbolic link needs extra rights
        using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", "mklink", "/J", link, target.FullName])
            { CreateNoWindow = true })!) mklink.WaitForExit();
        target.Delete();
        Assert.Contains(new DirectoryInfo(Path.GetDirectoryName(link)!).GetDirectories(), d => d.Name == "link");

        try
        {
            Assert.Single(Read());
        }
        finally
        {
            Directory.Delete(link); // Dispose can't delete a broken link
        }
    }

    [Fact]
    public void NoPromptAnywhere_IsSkipped()
    {
        WriteSession("""{"type":"system","entrypoint":"cli","cwd":"C:\\dev\\app"}""", SavedTitle);

        Assert.Empty(Read());
    }

    [Fact]
    public void NoCwd_HasNullFolder()
    {
        WriteSession(User("\"hello\"", ",\"entrypoint\":\"cli\""));

        Assert.Null(Assert.Single(Read()).Folder);
    }

    [Fact]
    public void NoClaudeFolder_IsEmpty() =>
        Assert.Empty(new ClaudeSessionReader(Path.Combine(_root.FullName, "missing")).Read());
}

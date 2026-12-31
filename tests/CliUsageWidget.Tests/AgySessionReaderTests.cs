using System.IO;
using CliUsageWidget.Services.Sessions;

namespace CliUsageWidget.Tests;

public sealed class AgySessionReaderTests : IDisposable
{
    private const string Columns =
        "conversation_id TEXT, title TEXT, preview TEXT, last_modified_time TEXT, workspace_uris TEXT, " +
        "parent_conversation_id TEXT, app_data_dir TEXT";
    private const string Time = "2026-12-30 00:28:16.2446776+00:00";

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("gemini-");

    public void Dispose() => _root.Delete(recursive: true);

    private static string Row(
        string title = "Saved title", string preview = "one two three four five six seven", string time = Time,
        string workspaces = """["file:///C:/dev/app"]""", string parent = "", string app = "antigravity-cli",
        string? nonTopLevel = "0") =>
        $"INSERT INTO conversation_summaries VALUES('{Guid.NewGuid()}','{title}','{preview}','{time}','{workspaces}'," +
        $"'{parent}','{app}'{(nonTopLevel == null ? "" : "," + nonTopLevel)});";

    private void Create(string columns, params string[] rows)
    {
        var folder = _root.CreateSubdirectory("antigravity-cli").FullName;
        TestDatabase.Create(Path.Combine(folder, "conversation_summaries.db"),
            $"CREATE TABLE conversation_summaries({columns});" + string.Concat(rows));
    }

    private List<SavedSession> Read(params string[] rows)
    {
        Create(Columns + ", non_top_level INTEGER", rows);
        return new AgySessionReader(_root.FullName).Read().ToList();
    }

    private string Workspace(string relativePath) =>
        new Uri(Path.Combine(_root.FullName, relativePath)).AbsoluteUri;

    [Fact]
    public void Normal()
    {
        var session = Assert.Single(Read(Row(workspaces: """["file:///C:/dev/a%20b"]""")));

        Assert.Equal("agy", session.CliId);
        Assert.Equal("Saved title", session.Title);
        Assert.Equal("one two three four five six seven", session.LastRequest);
        Assert.Equal(@"C:\dev\a b", session.Folder);
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 0, 28, 16, TimeSpan.Zero).AddTicks(2446776), session.LastActive);
    }

    [Fact]
    public void EncodedDriveColon() =>
        Assert.Equal(@"c:\dev\x", Assert.Single(Read(Row(workspaces: """["file:///c%3A/dev/x"]"""))).Folder);

    [Fact]
    public void Untitled_UsesPreview() =>
        Assert.Equal("one two three four five six…", Assert.Single(Read(Row(title: ""))).Title);

    [Fact]
    public void AppAndChildConversations_AreSkipped() =>
        Assert.Empty(Read(Row(app: "antigravity"), Row(nonTopLevel: "1")));

    [Fact]
    public void OlderDatabase_UsesParentId()
    {
        Create(Columns,
            Row(title: "parent", nonTopLevel: null),
            Row(title: "child", parent: Guid.NewGuid().ToString(), nonTopLevel: null));

        Assert.Equal("parent", Assert.Single(new AgySessionReader(_root.FullName).Read()).Title);
    }

    [Fact]
    public void ChromeExtensionSession_IsSkipped() =>
        Assert.Empty(Read(Row(workspaces: $"""["file:///C:/Users/me","{Workspace(@"Chrome-Bridge\attachments")}"]""")));

    [Fact]
    public void SimilarFolderName_IsKept() =>
        Assert.Single(Read(Row(workspaces: $"""["{Workspace("chrome-bridge-notes")}"]""")));

    [Fact]
    public void MixedOffsets_SortByInstant()
    {
        var sessions = Read(
            Row(title: "older", time: "2026-12-30 03:00:00.0000000+00:00"),
            Row(title: "newer", time: "2026-12-30 01:00:00.0000000-05:00"));

        Assert.Equal(["newer", "older"], sessions.Select(s => s.Title));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("")]
    [InlineData("""["vscode-remote://host/dev/x"]""")]
    public void NoWorkspace_HasNullFolder(string workspaces) =>
        Assert.Null(Assert.Single(Read(Row(workspaces: workspaces))).Folder);

    [Fact]
    public void RowWithoutValidTime_HidesNothingElse() =>
        Assert.Equal("good", Assert.Single(Read(Row(title: "good"), Row(title: "bad", time: ""))).Title);

    /// <summary>That is a changed format, which the user must hear about.</summary>
    [Fact]
    public void NoValidTimeAtAll_Throws() =>
        Assert.Throws<FormatException>(() => Read(Row(time: "yesterday"), Row(time: "")));

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"a":1}""")]
    public void UnreadableWorkspaces_HaveNullFolder(string workspaces) =>
        Assert.Null(Assert.Single(Read(Row(workspaces: workspaces))).Folder);

    [Fact]
    public void NoDatabase_IsEmpty() =>
        Assert.Empty(new AgySessionReader(_root.FullName).Read());
}

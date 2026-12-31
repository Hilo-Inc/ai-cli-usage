using System.IO;
using CliUsageWidget.Services.Sessions;

namespace CliUsageWidget.Tests;

public sealed class CodexSessionReaderTests : IDisposable
{
    private const string Id1 = "11111111-1111-1111-1111-111111111111";
    private const string Id2 = "22222222-2222-2222-2222-222222222222";
    private const string ThreadsTable =
        "CREATE TABLE threads(id TEXT, updated_at INTEGER, source TEXT, cwd TEXT, title TEXT, archived INTEGER, " +
        "thread_source TEXT, first_user_message TEXT, name TEXT);";
    private const string ItemsTable =
        "CREATE TABLE thread_items(thread_id TEXT, rollout_ordinal INTEGER, item_type TEXT, item_json TEXT);";

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("codex-");

    public void Dispose() => _root.Delete(recursive: true);

    private string PathOf(string name) => Path.Combine(_root.FullName, name);

    private static string Thread(
        string id = Id1, long updatedAt = 1_798_000_000, string source = "'cli'", string cwd = @"'\\?\C:\dev\app'",
        int archived = 0, string threadSource = "NULL", string firstMessage = "'opening prompt'", string name = "NULL") =>
        $"INSERT INTO threads VALUES('{id}',{updatedAt},{source},{cwd},'do not use',{archived},{threadSource},{firstMessage},{name});";

    private static string Item(int ordinal, string json, string type = "userMessage", string id = Id1) =>
        $"INSERT INTO thread_items VALUES('{id}',{ordinal},'{type}','{json}');";

    private static string TextItem(string text) =>
        $$"""{"content":[{"type":"text","text":"{{text}}"}]}""";

    private void State(params string[] rows) =>
        TestDatabase.Create(PathOf("state_5.sqlite"), ThreadsTable + string.Concat(rows));

    private void History(params string[] rows) =>
        TestDatabase.Create(PathOf("thread_history_1.sqlite"), ItemsTable + string.Concat(rows));

    private List<SavedSession> Read() => new CodexSessionReader(_root.FullName).Read().ToList();

    [Fact]
    public void Normal()
    {
        State(Thread(updatedAt: 1_798_000_000));
        History(
            Item(2, TextItem("naïve 😀 request")),
            Item(10, TextItem("last request")),
            Item(11, TextItem("reply"), type: "agentMessage"),
            Item(99, TextItem("another thread"), id: Id2));

        var session = Assert.Single(Read());

        Assert.Equal("codex", session.CliId);
        Assert.Equal(Guid.Parse(Id1), session.Id);
        Assert.Equal("opening prompt", session.Title);
        Assert.Equal("last request", session.LastRequest);
        Assert.Equal(@"C:\dev\app", session.Folder);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_798_000_000), session.LastActive);
    }

    [Fact]
    public void NewestFirst_WithUnicodeText()
    {
        State(Thread(Id1, updatedAt: 100, firstMessage: "'älter 😀'"), Thread(Id2, updatedAt: 200, firstMessage: "'newer'"));

        Assert.Equal(["newer", "älter 😀"], Read().Select(s => s.Title));
    }

    [Fact]
    public void UncFolder()
    {
        State(Thread(cwd: @"'\\?\UNC\server\share'"));

        Assert.Equal(@"\\server\share", Assert.Single(Read()).Folder);
    }

    [Fact]
    public void TitleOrder()
    {
        State(Thread(Id1, updatedAt: 2, name: "'database name'"), Thread(Id2, updatedAt: 1, name: "'database name'"));
        File.WriteAllLines(PathOf("session_index.jsonl"), [
            $$"""{"id":"{{Id1}}","thread_name":"first name"}""",
            $$"""{"id":"{{Id1}}","thread_name":"latest name"}"""
        ]);

        Assert.Equal(["latest name", "database name"], Read().Select(s => s.Title));
    }

    [Theory]
    [InlineData("'exec'", 0, "NULL", 0)]
    [InlineData("'cli'", 1, "NULL", 0)]
    [InlineData("'cli'", 0, "'subagent'", 0)]
    [InlineData("'cli'", 0, "NULL", 1)]
    [InlineData("'cli'", 0, "'user'", 1)]
    public void AutomatedAndArchived_AreSkipped(string source, int archived, string threadSource, int expected)
    {
        State(Thread(source: source, archived: archived, threadSource: threadSource));

        Assert.Equal(expected, Read().Count);
    }

    [Fact]
    public void HighestNumberedDatabase_IsUsed()
    {
        TestDatabase.Create(PathOf("state_9.sqlite"), ThreadsTable + Thread(firstMessage: "'old'"));
        TestDatabase.Create(PathOf("state_10.sqlite"), ThreadsTable + Thread(firstMessage: "'new'"));

        Assert.Equal("new", Assert.Single(Read()).Title);
    }

    [Fact]
    public void ImageParts_AreIgnored()
    {
        State(Thread());
        History(
            Item(1, """{"content":[{"type":"localImage","path":"a.png"},{"type":"text","text":"about this image"}]}"""),
            Item(2, """{"content":[{"type":"localImage","path":"b.png"}]}"""));

        Assert.Equal("about this image", Assert.Single(Read()).LastRequest);
    }

    [Fact]
    public void NoHistoryDatabase_StillLists()
    {
        State(Thread());

        Assert.Null(Assert.Single(Read()).LastRequest);
    }

    [Fact]
    public void UnexpectedHistoryTable_StillLists()
    {
        State(Thread());
        TestDatabase.Create(PathOf("thread_history_1.sqlite"), "CREATE TABLE other(x);");

        Assert.Null(Assert.Single(Read()).LastRequest);
    }

    [Fact]
    public void HalfWrittenIndexLine_IsIgnored()
    {
        State(Thread());
        File.WriteAllText(PathOf("session_index.jsonl"), $$"""{"id":"{{Id1}}","thread_name":"kept"}""" + "\n{\"id\":\"1111");

        Assert.Equal("kept", Assert.Single(Read()).Title);
    }

    [Fact]
    public void OlderDatabaseWithoutNameColumns_StillLists()
    {
        TestDatabase.Create(PathOf("state_5.sqlite"),
            "CREATE TABLE threads(id TEXT, updated_at INTEGER, source TEXT, cwd TEXT, archived INTEGER, first_user_message TEXT);" +
            $"INSERT INTO threads VALUES('{Id1}',1,'cli','C:\\dev',0,'hello');");

        Assert.Equal("hello", Assert.Single(Read()).Title);
    }

    [Fact]
    public void NonUuidId_IsSkipped()
    {
        State(Thread(id: "x & calc"));

        Assert.Empty(Read());
    }

    [Fact]
    public void ThreadsTableMissing_Throws()
    {
        TestDatabase.Create(PathOf("state_5.sqlite"), "CREATE TABLE other(x);");

        Assert.Throws<IOException>(Read);
    }

    [Fact]
    public void NoCodexFolder_IsEmpty() =>
        Assert.Empty(new CodexSessionReader(PathOf("missing")).Read());
}

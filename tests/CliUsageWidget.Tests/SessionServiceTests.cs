using System.IO;
using CliUsageWidget.Services.Sessions;

namespace CliUsageWidget.Tests;

public class SessionServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeReader(string cliId, IEnumerable<SavedSession> sessions) : ISessionReader
    {
        public string CliId => cliId;
        public IEnumerable<SavedSession> Read() => sessions;
    }

    private static SavedSession Session(string cli, int minutesAgo, string? folder = null) =>
        new(cli, Guid.NewGuid(), $"{cli} {minutesAgo}", null, folder, Now.AddMinutes(-minutesAgo));

    /// <summary>Yields sessions, then fails if the caller asks for one more.</summary>
    private static IEnumerable<SavedSession> ThenThrow(string cli, int count)
    {
        for (int i = 0; i < count; i++) yield return Session(cli, i);
        throw new IOException("unreadable");
    }

    [Fact]
    public void MergesNewestFirst()
    {
        var service = new SessionService([
            new FakeReader("claude", [Session("claude", 1), Session("claude", 30)]),
            new FakeReader("codex", [Session("codex", 10), Session("codex", 60)])
        ]);

        var page = service.Load(["claude", "codex"], 30);

        Assert.Equal(["claude 1", "codex 10", "claude 30", "codex 60"], page.Sessions.Select(s => s.Title));
    }

    [Fact]
    public void HiddenCli_IsNeverRead()
    {
        var service = new SessionService([
            new FakeReader("claude", [Session("claude", 1)]),
            new FakeReader("codex", ThenThrow("codex", 0))
        ]);

        var page = service.Load(["claude"], 30);

        Assert.Single(page.Sessions);
        Assert.Empty(page.UnreadableClis);
    }

    [Fact]
    public void ReaderThrowsMidway_OthersStillListed()
    {
        var service = new SessionService([
            new FakeReader("codex", ThenThrow("codex", 1)),
            new FakeReader("claude", [Session("claude", 5)])
        ]);

        var page = service.Load(["claude", "codex"], 30);

        Assert.Equal(["claude 5"], page.Sessions.Select(s => s.Title));
        Assert.Equal(["codex"], page.UnreadableClis);
    }

    [Fact]
    public void StopsWhenPageIsFull()
    {
        var service = new SessionService([new FakeReader("claude", ThenThrow("claude", 31))]);

        var page = service.Load(["claude"], 30);

        Assert.Equal(30, page.Sessions.Count);
        Assert.True(page.HasMore);
        Assert.Empty(page.UnreadableClis);
    }

    [Fact]
    public void ExactlyOnePage_HasNoMore()
    {
        var sessions = Enumerable.Range(0, 30).Select(i => Session("claude", i)).ToList();

        var page = new SessionService([new FakeReader("claude", sessions)]).Load(["claude"], 30);

        Assert.Equal(30, page.Sessions.Count);
        Assert.False(page.HasMore);
    }

    [Fact]
    public void MissingFolder_IsMarked()
    {
        var folder = Directory.CreateTempSubdirectory("sessions-");
        try
        {
            var service = new SessionService([new FakeReader("claude", [
                Session("claude", 1, folder.FullName),
                Session("claude", 2, Path.Combine(folder.FullName, "gone")),
                Session("claude", 3)
            ])]);

            Assert.Equal([true, false, false], service.Load(["claude"], 30).Sessions.Select(s => s.FolderExists));
        }
        finally { folder.Delete(); }
    }

    [Fact]
    public void SecondLine_IsHiddenWhenItRepeatsTheTitle()
    {
        var session = Session("claude", 1);

        Assert.Null(session.SecondLine);
        Assert.Null((session with { LastRequest = session.Title }).SecondLine);
        Assert.Equal("next", (session with { LastRequest = "next" }).SecondLine);
    }
}

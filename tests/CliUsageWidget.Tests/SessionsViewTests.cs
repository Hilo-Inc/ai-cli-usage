using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CliUsageWidget.Models;
using CliUsageWidget.Services.Sessions;
using Button = System.Windows.Controls.Button;
using Panel = System.Windows.Controls.Panel;

namespace CliUsageWidget.Tests;

public class SessionsViewTests
{
    private static readonly string Folder = AppContext.BaseDirectory.TrimEnd('\\');
    private static readonly SessionCli Claude = new("claude", "Work Claude", "#E08256", @"C:\bin\claude.exe");
    private static readonly SessionCli Codex = new("codex", "Codex", "#10B981", @"C:\bin\codex.exe");

    /// <summary>A reader whose results can be held back, to stand in for a slow disk.</summary>
    private sealed class FakeReader(string cliId, params SavedSession[] sessions) : ISessionReader
    {
        public ManualResetEventSlim Gate { get; } = new(initialState: true);
        public bool Broken { get; init; }
        public int Reads;
        public string CliId => cliId;

        public IEnumerable<SavedSession> Read()
        {
            Interlocked.Increment(ref Reads);
            if (!Gate.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return Broken ? throw new InvalidOperationException() : sessions;
        }
    }

    private static SavedSession Session(string cliId = "claude", string title = "Fix the login page",
        string? request = "now add a test", string? folder = "", int minutesOld = 5) =>
        new(cliId, Guid.NewGuid(), title, request, folder == "" ? Folder : folder,
            DateTimeOffset.Now.AddMinutes(-minutesOld).AddSeconds(-5));

    private static SavedSession[] Many(int count, string cliId = "claude") =>
        Enumerable.Range(1, count).Select(i => Session(cliId, $"{cliId} {i}", minutesOld: i)).ToArray();

    private static SessionsView View(IReadOnlyList<SessionCli> clis, params ISessionReader[] readers) =>
        View(clis, _ => { }, readers);

    private static SessionsView View(
        IReadOnlyList<SessionCli> clis, Action<SavedSession> resume, params ISessionReader[] readers)
    {
        var view = new SessionsView(new SessionService(readers), resume);
        view.Configure(clis, WidgetThemes.All[0]);
        return view;
    }

    private static T Named<T>(SessionsView view, string name) => (T)view.FindName(name);
    private static string Message(SessionsView view) => Shown(Named<TextBlock>(view, "MessageText"));
    private static string Warning(SessionsView view) => Shown(Named<TextBlock>(view, "WarningText"));
    private static string Shown(TextBlock text) => text.Visibility == Visibility.Visible ? text.Text : "";
    private static UIElementCollection Rows(SessionsView view) => Named<Panel>(view, "RowsHost").Children;
    private static UIElementCollection Pills(SessionsView view) => Named<Panel>(view, "FilterHost").Children;
    private static Button ShowMore(SessionsView view) => Named<Button>(view, "ShowMoreBtn");

    private static IEnumerable<T> Within<T>(DependencyObject root) where T : DependencyObject =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()
            .SelectMany(child => (child is T match ? new[] { match } : []).Concat(Within<T>(child)));

    private static List<string> Texts(UIElement row) => Within<TextBlock>(row).Select(Shown).Where(t => t != "").ToList();
    private static Button Resume(UIElement row) => Within<Button>(row).Single();
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static void ClickPill(SessionsView view, string name) =>
        Click(Pills(view).OfType<Button>().Single(pill => (string)pill.Content == name));

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition(), "Timed out");
    }

    [Fact]
    public Task ListsRows() => UiThread.RunAsync(async () =>
    {
        var view = View([Claude, Codex],
            new FakeReader("claude", Session()), new FakeReader("codex", Session("codex", "Second", null, minutesOld: 120)));

        await view.ReloadAsync();

        Assert.Equal(2, Rows(view).Count);
        Assert.Equal(["Fix the login page", "5m ago", "now add a test", System.IO.Path.GetFileName(Folder)], Texts(Rows(view)[0]));
        Assert.Equal(["Second", "2h ago", System.IO.Path.GetFileName(Folder)], Texts(Rows(view)[1]));
        Assert.Equal("", Message(view));
        Assert.Equal("", Warning(view));
        Assert.Equal("Resume Fix the login page", AutomationProperties.GetName(Resume(Rows(view)[0])));
    });

    [Fact]
    public Task RowTooltip_HasFullDetails() => UiThread.RunAsync(async () =>
    {
        var session = Session();
        var view = View([Claude], new FakeReader("claude", session));

        await view.ReloadAsync();

        var tooltip = Within<FrameworkElement>(Rows(view)[0]).Prepend((FrameworkElement)Rows(view)[0])
            .Select(e => e.ToolTip).OfType<FrameworkElement>().Select(t => Within<TextBlock>(t).Single().Text).Single();
        Assert.Contains(session.Title, tooltip);
        Assert.Contains(session.LastRequest!, tooltip);
        Assert.Contains(Folder, tooltip);
        Assert.Contains(session.LastActive.LocalDateTime.ToString("g"), tooltip);
    });

    [Fact]
    public Task None() => UiThread.RunAsync(async () =>
    {
        var view = View([Claude], new FakeReader("claude"));

        await view.ReloadAsync();

        Assert.Equal("No saved sessions found.", Message(view));
        Assert.Empty(Rows(view));
    });

    [Fact]
    public Task FirstLoad_ShowsReading() => UiThread.RunAsync(async () =>
    {
        var reader = new FakeReader("claude", Session());
        reader.Gate.Reset();
        var view = View([Claude], reader);

        var load = view.ReloadAsync();
        Assert.Equal("Finding sessions…", Message(view));
        reader.Gate.Set();
        await load;

        Assert.Equal("", Message(view));
        Assert.Single(Rows(view));
    });

    [Fact]
    public Task Reload_KeepsRows() => UiThread.RunAsync(async () =>
    {
        var reader = new FakeReader("claude", Many(2));
        var view = View([Claude], reader);
        await view.ReloadAsync();

        reader.Gate.Reset();
        var load = view.ReloadAsync();
        Assert.Equal(2, Rows(view).Count);
        Assert.Equal("", Message(view));
        reader.Gate.Set();
        await load;

        Assert.Equal(2, Rows(view).Count);
    });

    [Fact]
    public Task UnreadableCli_IsNamed() => UiThread.RunAsync(async () =>
    {
        var view = View([Claude, Codex],
            new FakeReader("claude") { Broken = true }, new FakeReader("codex", Session("codex")));

        await view.ReloadAsync();

        Assert.Contains("Work Claude", Warning(view));
        Assert.DoesNotContain("Codex", Warning(view));
        Assert.Single(Rows(view));
    });

    [Fact]
    public void OneCli_HasNoFilters() => UiThread.Run(() => Assert.Empty(Pills(View([Claude]))));

    [Fact]
    public void TwoClis_HaveAllPlusEach() => UiThread.Run(() =>
        Assert.Equal(["All", "Work Claude", "Codex"],
            Pills(View([Claude, Codex])).OfType<Button>().Select(pill => (string)pill.Content)));

    [Fact]
    public Task Filter_ReadsOnlyThatCli() => UiThread.RunAsync(async () =>
    {
        var claude = new FakeReader("claude", Many(40));
        var codex = new FakeReader("codex", Many(40, "codex"));
        var view = View([Claude, Codex], claude, codex);
        await view.ReloadAsync();
        Click(ShowMore(view));
        await Until(() => Rows(view).Count == 60);

        ClickPill(view, "Codex");
        await Until(() => Rows(view).Count == 30);

        Assert.Equal(2, claude.Reads);
        Assert.Equal(3, codex.Reads);
        Assert.All(Rows(view).OfType<UIElement>(), row => Assert.StartsWith("codex", Texts(row)[0]));
    });

    [Fact]
    public Task NewerFilterWins() => UiThread.RunAsync(async () =>
    {
        var claude = new FakeReader("claude", Many(3));
        claude.Gate.Reset();
        var view = View([Claude, Codex], claude, new FakeReader("codex", Many(2, "codex")));

        var all = view.ReloadAsync();
        ClickPill(view, "Codex");
        await Until(() => Rows(view).Count == 2);
        claude.Gate.Set();
        await all;

        Assert.Equal(["codex 1", "codex 2"], Rows(view).OfType<UIElement>().Select(row => Texts(row)[0]));
    });

    [Fact]
    public Task HiddenFilterCli_FallsBackToAll() => UiThread.RunAsync(async () =>
    {
        var view = View([Claude, Codex],
            new FakeReader("claude", Many(3)), new FakeReader("codex", Many(2, "codex")));
        ClickPill(view, "Codex");
        await Until(() => Rows(view).Count == 2);

        view.Configure([Claude], WidgetThemes.All[0]);
        Assert.Empty(Rows(view));
        await view.ReloadAsync();

        Assert.Equal(3, Rows(view).Count);
    });

    [Fact]
    public Task ShowMore_AddsAPage() => UiThread.RunAsync(async () =>
    {
        var view = View([Claude], new FakeReader("claude", Many(45)));
        await view.ReloadAsync();
        Assert.Equal(30, Rows(view).Count);
        Assert.Equal(Visibility.Visible, ShowMore(view).Visibility);

        Click(ShowMore(view));
        await Until(() => Rows(view).Count == 45);

        Assert.Equal(Visibility.Collapsed, ShowMore(view).Visibility);
    });

    [Theory]
    [InlineData(45, "30 most recent")]
    [InlineData(12, "12 sessions")]
    [InlineData(1, "1 session")]
    public Task Status(int count, string expected) => UiThread.RunAsync(async () =>
    {
        var view = View([Claude], new FakeReader("claude", Many(count)));
        var changes = 0;
        view.StatusChanged += () => changes++;

        await view.ReloadAsync();

        Assert.Equal(expected, view.StatusText);
        Assert.NotEqual(0, changes);
    });

    [Fact]
    public Task ResumeDisabled() => UiThread.RunAsync(async () =>
    {
        var reasons = new List<string>();
        foreach (var (cli, folder) in new[]
        {
            (Claude, Folder + @"\missing"), (Claude, (string?)null), (Claude with { ExePath = null }, Folder)
        })
        {
            var view = View([cli], new FakeReader("claude", Session(folder: folder)));
            await view.ReloadAsync();

            var button = Resume(Rows(view)[0]);
            Assert.False(button.IsEnabled);
            Assert.True(ToolTipService.GetShowOnDisabled(button));
            reasons.Add(Assert.IsType<string>(button.ToolTip));
        }

        Assert.Equal(3, reasons.Distinct().Count());
        Assert.Contains("Work Claude", reasons[2]);
    });

    [Fact]
    public Task Resume_CallsBackOnce() => UiThread.RunAsync(async () =>
    {
        var session = Session();
        var resumed = new List<Guid>();
        var view = View([Claude], s => resumed.Add(s.Id), new FakeReader("claude", session));
        await view.ReloadAsync();
        var button = Resume(Rows(view)[0]);
        Assert.True(button.IsEnabled);

        Click(button);

        Assert.False(button.IsEnabled);
        Assert.Equal([session.Id], resumed);
        await Until(() => button.IsEnabled);
    });

    [Fact]
    public Task Reload_DoesNotEnableResumeEarly() => UiThread.RunAsync(async () =>
    {
        var view = View([Claude], new FakeReader("claude", Session()));
        await view.ReloadAsync();

        Click(Resume(Rows(view)[0]));
        await view.ReloadAsync();

        Assert.False(Resume(Rows(view)[0]).IsEnabled);
        await Until(() => Resume(Rows(view)[0]).IsEnabled);
    });

    [Theory]
    [InlineData("now add a test")]
    [InlineData(null)]
    public Task LaunchFails(string? request) => UiThread.RunAsync(async () =>
    {
        var view = View([Claude], _ => throw new InvalidOperationException("nope"),
            new FakeReader("claude", Session(request: request)));
        await view.ReloadAsync();

        Click(Resume(Rows(view)[0]));

        Assert.StartsWith("Couldn't open the terminal", Texts(Rows(view)[0])[2]);
    });
}

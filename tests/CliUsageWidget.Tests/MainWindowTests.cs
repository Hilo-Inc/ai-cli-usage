using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using CliUsageWidget.Services.Sessions;
using Button = System.Windows.Controls.Button;

namespace CliUsageWidget.Tests;

/// <summary>These use the real settings file, so nothing here may click a control that saves.</summary>
public class MainWindowTests
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80;
    private static readonly string[] Switched =
        ["SessionsHost", "CardsHost", "CompactStrip", "SettingsPanel", "ModeToggleBtn"];

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    private static MainWindow Window() => new(new SessionService([]));

    private static Visibility[] Layout(MainWindow window) =>
        [.. Switched.Select(name => ((UIElement)window.FindName(name)).Visibility)];

    private static bool IsShown(MainWindow window, string name) =>
        ((UIElement)window.FindName(name)).Visibility == Visibility.Visible;

    private static void Click(MainWindow window, string name) =>
        ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void HandleCreatedBeforeShowing_IsStyled() => UiThread.Run(() =>
    {
        // App startup does this so that the taskbar layout never has to show the window
        var handle = new WindowInteropHelper(Window()).EnsureHandle();

        Assert.NotEqual(0, GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW);
    });

    [Fact]
    public void StartsOnUsage() => UiThread.Run(() => Assert.False(IsShown(Window(), "SessionsHost")));

    [Fact]
    public void ShowSessions_HidesUsage() => UiThread.Run(() =>
    {
        var window = Window();

        window.ShowSessions();

        Assert.Equal(["SessionsHost"], Switched.Where(name => IsShown(window, name)));
    });

    [Fact]
    public void ShowUsage_RestoresLayout() => UiThread.Run(() =>
    {
        var window = Window();
        window.ShowUsage();
        var before = Layout(window);

        window.ShowSessions();
        window.ShowUsage();

        Assert.Equal(before, Layout(window));
        Assert.Single(new[] { "CardsHost", "CompactStrip" }, name => IsShown(window, name));
    });

    [Fact]
    public void Tabs_SwitchViews() => UiThread.Run(() =>
    {
        var window = Window();

        Click(window, "SessionsTab");
        Assert.True(IsShown(window, "SessionsHost"));

        Click(window, "UsageTab");
        Assert.False(IsShown(window, "SessionsHost"));
    });

    [Fact]
    public void Done_ReturnsToSessions() => UiThread.Run(() =>
    {
        var window = Window();
        window.ShowSessions();

        Click(window, "SettingsBtn");
        Assert.Equal(["SettingsPanel"], Switched.Where(name => IsShown(window, name)));

        Click(window, "SettingsDoneBtn");
        Assert.Equal(["SessionsHost"], Switched.Where(name => IsShown(window, name)));
    });

    [Fact]
    public void TabClick_ClosesSettings() => UiThread.Run(() =>
    {
        var window = Window();
        window.ShowSessions();
        Click(window, "SettingsBtn");

        Click(window, "UsageTab");

        Assert.False(IsShown(window, "SettingsPanel"));
        Assert.False(IsShown(window, "SessionsHost"));
    });

    [Fact]
    public Task Footer_FollowsTheOpenView() => UiThread.RunAsync(async () =>
    {
        var window = Window();
        window.ShowUsage();
        var footer = (TextBlock)window.FindName("StatusFooterText");
        var usageFooter = footer.Text;

        window.ShowSessions();
        for (var i = 0; i < 500 && footer.Text != "0 sessions"; i++) await Task.Delay(10);
        Assert.Equal("0 sessions", footer.Text);

        window.ShowUsage();
        Assert.Equal(usageFooter, footer.Text);
    });

    [Fact]
    public void Settings_OfferTerminals() => UiThread.Run(() =>
    {
        var window = Window();

        Click(window, "SettingsBtn");

        var rows = ((System.Windows.Controls.Panel)window.FindName("SettingsPrefsHost")).Children.OfType<Grid>();
        var row = rows.Single(r => r.Children.OfType<TextBlock>().Any(label => label.Text == "Terminal"));
        var pills = row.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().Select(p => (string)p.Content);
        // Windows Terminal is only there when it is installed
        Assert.Equal(["Default", "PowerShell", "Command Prompt"], pills.Where(name => name != "Windows Terminal"));
    });
}

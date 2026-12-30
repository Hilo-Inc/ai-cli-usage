using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CliUsageWidget.Tests;

public class MainWindowTests
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80;

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [Fact]
    public void HandleCreatedBeforeShowing_IsStyled() => OnUiThread(() =>
    {
        // Stand-ins for App.xaml: creating the real App could wake a running copy of the widget
        var resources = new System.Windows.Application().Resources;
        foreach (var key in new[] { "PillToggleButton", "HeaderIconButton", "SettingsOptionButton" })
        {
            resources[key] = new Style(typeof(System.Windows.Controls.Button));
        }

        // App startup does this so that the taskbar layout never has to show the window
        var handle = new WindowInteropHelper(new MainWindow()).EnsureHandle();

        Assert.NotEqual(0, GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW);
    });

    private static void OnUiThread(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}

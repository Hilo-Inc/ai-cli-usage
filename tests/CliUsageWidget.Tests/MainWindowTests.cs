using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace CliUsageWidget.Tests;

public class MainWindowTests
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80;

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [Fact]
    public void HandleCreatedBeforeShowing_IsStyled() => UiThread.Run(() =>
    {
        // App startup does this so that the taskbar layout never has to show the window
        var handle = new WindowInteropHelper(new MainWindow()).EnsureHandle();

        Assert.NotEqual(0, GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW);
    });
}

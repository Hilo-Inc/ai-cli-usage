using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Microsoft.Win32;

namespace CliUsageWidget.Native;

/// <summary>Where things are on the primary taskbar, in physical pixels.</summary>
/// <param name="Buttons">Every button left of the tray, including Widgets and Start.</param>
public sealed record TaskbarSnapshot(
    Rectangle Taskbar,
    bool IsCentered,
    Rectangle? Widgets,
    Rectangle? Start,
    int TrayLeft,
    IReadOnlyList<Rectangle> Buttons);

/// <summary>Finds free space on the Windows 11 primary taskbar.</summary>
public static class TaskbarLocator
{
    private const string AdvancedKeyPath = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const int AutoHiddenSliver = 4;

    private const int GWL_STYLE = -16;
    private const long WS_CAPTION = 0x00C00000;
    private const uint MONITOR_DEFAULTTOPRIMARY = 1;
    private const uint ABM_GETSTATE = 4;
    private const int ABS_AUTOHIDE = 1;

    // Shell surfaces that can cover the whole monitor without being a fullscreen app
    private static readonly HashSet<string> ShellClasses =
    [
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow"
    ];

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
        public readonly Rectangle ToRectangle() => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, char[] buffer, int maxCount);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(uint message, ref APPBARDATA data);

    /// <summary>The panel relies on parts of the taskbar that only exist in Windows 11.</summary>
    public static bool IsSupported => Environment.OSVersion.Version.Build >= 22000;

    /// <summary>The free space the panel may use, or null when there is none or it cannot be determined.</summary>
    public static Rectangle? ComputeGap(TaskbarSnapshot snapshot)
    {
        int left, right;
        if (snapshot.IsCentered)
        {
            if (snapshot.Start is not { } start) return null;
            left = snapshot.Widgets?.Right ?? snapshot.Taskbar.Left;
            right = start.Left;
        }
        else
        {
            // Widgets moves next to the tray when the icons are left-aligned
            right = Math.Min(snapshot.TrayLeft, snapshot.Widgets?.Left ?? int.MaxValue);
            left = snapshot.Buttons.Where(b => b.Left < right).Select(b => b.Right).DefaultIfEmpty(snapshot.Taskbar.Left).Max();
        }

        return right > left
            ? Rectangle.FromLTRB(left, snapshot.Taskbar.Top, right, snapshot.Taskbar.Bottom)
            : null;
    }

    /// <summary>Reads the taskbar through UI Automation. Takes tens of milliseconds, so keep it off the UI thread.</summary>
    public static TaskbarSnapshot? Read()
    {
        try
        {
            var taskbar = FindTaskbar();
            if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out var taskbarRect)) return null;

            Rectangle? widgets = null, start = null;
            var trayLeft = taskbarRect.Right;
            var buttons = new List<Rectangle>();
            var found = AutomationElement.FromHandle(FindButtonHost(taskbar)).FindAll(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));

            foreach (AutomationElement element in found)
            {
                var bounds = element.Current.BoundingRectangle;
                if (bounds.IsEmpty) continue;
                if (element.Current.ClassName.StartsWith("SystemTray.", StringComparison.Ordinal))
                {
                    trayLeft = Math.Min(trayLeft, (int)bounds.Left);
                    continue;
                }

                var button = Rectangle.FromLTRB((int)bounds.Left, (int)bounds.Top, (int)Math.Ceiling(bounds.Right), (int)bounds.Bottom);
                buttons.Add(button);
                switch (element.Current.AutomationId)
                {
                    case "WidgetsButton": widgets = button; break;
                    case "StartButton": start = button; break;
                }
            }

            // Without Start or the tray the read is incomplete, and could put the panel over a button
            if (start is null || trayLeft == taskbarRect.Right) return null;

            var isCentered = Registry.GetValue(AdvancedKeyPath, "TaskbarAl", 1) is not 0;
            return new TaskbarSnapshot(taskbarRect.ToRectangle(), isCentered, widgets, start, trayLeft, buttons);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException)
        {
            // Explorer is restarting or rebuilding the taskbar
            return null;
        }
    }

    /// <summary>True while a fullscreen app is in front or an auto-hidden taskbar is off screen.</summary>
    public static bool ShouldHide()
    {
        var taskbar = FindTaskbar();
        if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out var taskbarRect)) return true;

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(taskbar, MONITOR_DEFAULTTOPRIMARY), ref info)) return true;

        var monitor = info.rcMonitor.ToRectangle();
        if (Rectangle.Intersect(monitor, taskbarRect.ToRectangle()).Height <= AutoHiddenSliver) return true;

        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero || !GetWindowRect(foreground, out var foregroundRect)) return false;
        if (!foregroundRect.ToRectangle().Contains(monitor)) return false;
        if (ShellClasses.Contains(ClassNameOf(foreground))) return false;

        // With auto-hide on, an ordinary maximized window covers the monitor too, but keeps its caption
        var hasCaption = (GetWindowLongPtr(foreground, GWL_STYLE).ToInt64() & WS_CAPTION) == WS_CAPTION;
        return !(hasCaption && IsAutoHideOn());
    }

    private static IntPtr FindTaskbar() => FindWindow("Shell_TrayWnd", null);

    /// <summary>
    /// The taskbar's child window that holds its buttons. The taskbar itself reports no buttons while Start is
    /// open, and goes on doing so afterwards for as long as it keeps the focus.
    /// </summary>
    private static IntPtr FindButtonHost(IntPtr taskbar)
    {
        var host = taskbar;
        EnumChildWindows(taskbar, (child, _) =>
        {
            if (ClassNameOf(child) != "Windows.UI.Input.InputSite.WindowClass") return true;
            host = child;
            return false;
        }, IntPtr.Zero);
        return host;
    }

    private static bool IsAutoHideOn()
    {
        var data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>() };
        return (SHAppBarMessage(ABM_GETSTATE, ref data).ToInt64() & ABS_AUTOHIDE) != 0;
    }

    private static string ClassNameOf(IntPtr hwnd)
    {
        var buffer = new char[256];
        return new string(buffer, 0, GetClassName(hwnd, buffer, buffer.Length));
    }
}

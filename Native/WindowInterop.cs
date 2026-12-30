using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CliUsageWidget.Native;

public static class WindowInterop
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_NONE = 1;
    private const int DWMSBT_TRANSIENTWINDOW = 3; // Windows 11 Acrylic

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_APPWINDOW = 0x00040000;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    public const int WM_WINDOWPOSCHANGING = 0x0046;
    private static readonly IntPtr HWND_BOTTOM = new(1);
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public delegate void WinEventProc(IntPtr hook, uint eventId, IntPtr hwnd, int objectId, int childId, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    public static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hwnd);

    /// <summary>
    /// Calls back on this thread whenever another window comes to the front.
    /// The caller must keep the delegate alive until it unhooks.
    /// </summary>
    public static IntPtr HookForegroundChanges(WinEventProc callback) =>
        SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, callback, 0, 0, 0);

    /// <summary>Keeps the panel out of Alt+Tab and stops clicks on it from taking focus.</summary>
    public static void ApplyPanelStyle(IntPtr hwnd)
    {
        var exStyle = GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64();
        exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        exStyle &= ~WS_EX_APPWINDOW;
        SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
    }

    /// <summary>Moves the window, in physical pixels, and brings it in front of the taskbar.</summary>
    public static void PlaceTopmost(IntPtr hwnd, Rectangle bounds)
    {
        SetWindowPos(hwnd, HWND_TOPMOST, bounds.X, bounds.Y, bounds.Width, bounds.Height, SWP_NOACTIVATE);
    }

    public static void ApplyWindows11AcrylicStyle(IntPtr hwnd)
    {
        // Hide from Alt+Tab and Taskbar
        var exStyle = GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64();
        exStyle |= WS_EX_TOOLWINDOW;
        exStyle &= ~WS_EX_APPWINDOW;
        SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));

        // Dark mode title/frame hint
        int dark = 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        // Windows 11 native rounded corners
        int cornerPref = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        // Subtle dark slate border (COLORREF = 0x00BBGGRR)
        int borderColor = 0x00453C36;
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));

        // Windows 11 Acrylic backdrop
        int backdrop = DWMSBT_TRANSIENTWINDOW;
        DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
    }

    public static void ApplyThemeChrome(IntPtr hwnd, bool isDarkMode, bool useAcrylic, int borderColorRef)
    {
        if (hwnd == IntPtr.Zero) return;

        int dark = isDarkMode ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        int border = borderColorRef;
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));

        int backdrop = useAcrylic ? DWMSBT_TRANSIENTWINDOW : DWMSBT_NONE;
        DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
    }

    public static void SendToDesktopBottom(IntPtr hwnd)
    {
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public static void ForceBottomInWindowPosChanging(IntPtr lParam)
    {
        var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
        pos.hwndInsertAfter = HWND_BOTTOM;
        Marshal.StructureToPtr(pos, lParam, false);
    }

    public static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        // Dark rounded background tile
        using (var bgPath = RoundedRect(new RectangleF(1, 1, 30, 30), 7))
        using (var bgBrush = new SolidBrush(Color.FromArgb(245, 22, 25, 34)))
        using (var borderPen = new Pen(Color.FromArgb(140, 120, 136, 170), 1.4f))
        {
            g.FillPath(bgBrush, bgPath);
            g.DrawPath(borderPen, bgPath);
        }

        // Three mini quota bars representing Claude, Codex, Antigravity
        DrawBar(g, 6, 8, 20, 4, 0.80f, Color.FromArgb(224, 130, 86));
        DrawBar(g, 6, 14, 20, 4, 0.94f, Color.FromArgb(16, 185, 129));
        DrawBar(g, 6, 20, 20, 4, 0.96f, Color.FromArgb(91, 155, 255));

        var hIcon = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(hIcon);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static void DrawBar(Graphics g, float x, float y, float w, float h, float frac, Color color)
    {
        using var trackBrush = new SolidBrush(Color.FromArgb(55, 255, 255, 255));
        using var trackPath = RoundedRect(new RectangleF(x, y, w, h), 2);
        g.FillPath(trackBrush, trackPath);

        var fillW = Math.Max(4f, w * frac);
        using var fillBrush = new SolidBrush(color);
        using var fillPath = RoundedRect(new RectangleF(x, y, fillW, h), 2);
        g.FillPath(fillBrush, fillPath);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var d = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CliUsageWidget.Models;
using CliUsageWidget.Native;
using CliUsageWidget.Services;
using CliUsageWidget.Services.Sessions;
using Forms = System.Windows.Forms;
using MediaBrush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using WpfBrushes = System.Windows.Media.Brushes;

namespace CliUsageWidget;

public partial class MainWindow : Window
{
    private readonly HttpClient _httpClient;
    private readonly List<ICliUsageProvider> _providers;
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _countdownTimer;

    private WidgetSettings _settings;
    private WidgetTheme _theme;
    private List<CliUsageReport> _latestReports = [];
    private Forms.NotifyIcon? _trayIcon;
    private IntPtr _hwnd;
    private bool _isRefreshing;
    private bool _isExiting;
    private bool _isSettingsOpen;
    private bool _isSessionsOpen;
    private readonly SessionsView _sessionsView;
    private DateTimeOffset? _lastRefreshedAt;
    private DateTimeOffset _lastRefreshStartedAt;
    private readonly BurnRateTracker _burnRates = new();
    private TaskbarPanelWindow? _taskbarPanel;

    // Tray menu items we keep in sync
    private Forms.ToolStripMenuItem? _menuShowUsed;
    private Forms.ToolStripMenuItem? _menuCompact;
    private Forms.ToolStripMenuItem? _menuTaskbar;
    private Forms.ToolStripMenuItem? _menuAutoStart;
    private Forms.ToolStripMenuItem? _menuPinFloat;
    private Forms.ToolStripMenuItem? _menuPinTop;
    private Forms.ToolStripMenuItem? _menuPinDesktop;
    private Dictionary<int, Forms.ToolStripMenuItem> _intervalMenuItems = [];
    private Dictionary<string, Forms.ToolStripMenuItem> _themeMenuItems = [];

    /// <param name="sessions">Null reads the CLIs' own saved sessions.</param>
    public MainWindow(SessionService? sessions = null)
    {
        InitializeComponent();

        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(12)
        };

        _providers =
        [
            new ClaudeUsageProvider(_httpClient),
            new CodexUsageProvider(_httpClient),
            new AgyUsageProvider()
        ];

        _settings = SettingsService.Load();
        _theme = WidgetThemes.GetById(_settings.ThemeId);

        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(_settings.RefreshIntervalSeconds)
        };
        _refreshTimer.Tick += async (_, _) => await RefreshAllAsync();

        _countdownTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _countdownTimer.Tick += (_, _) =>
        {
            if (_latestReports.Count > 0)
            {
                RenderReports();
            }
        };

        _sessionsView = new SessionsView(
            sessions ?? new SessionService(
            [
                new ClaudeSessionReader(System.IO.Path.Combine(CliDetector.HomeDir, ".claude")),
                new CodexSessionReader(System.IO.Path.Combine(CliDetector.HomeDir, ".codex")),
                new AgySessionReader(System.IO.Path.Combine(CliDetector.HomeDir, ".gemini"))
            ]),
            ResumeSession);
        _sessionsView.StatusChanged += UpdateFooterText;
        SessionsHost.Child = _sessionsView;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) ReloadSessions();
        };

        Closing += MainWindow_Closing;
        LocationChanged += MainWindow_LocationChanged;
        MouseRightButtonUp += MainWindow_MouseRightButtonUp;
    }

    private void MainWindow_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_trayIcon?.ContextMenuStrip is { } menu)
        {
            var pos = Forms.Control.MousePosition;
            menu.Show(pos);
            e.Handled = true;
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // PresentationSource.FromVisual finds nothing yet when the handle is created before the window is shown
        _hwnd = new WindowInteropHelper(this).Handle;
        WindowInterop.ApplyWindows11AcrylicStyle(_hwnd);
        WindowInterop.ApplyThemeChrome(_hwnd, _theme.IsDark, _theme.UseAcrylic, _theme.ToDwmBorderColorRef());
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

        ApplyPinMode();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WindowInterop.WM_WINDOWPOSCHANGING && _settings.PinMode == WidgetPinMode.Desktop)
        {
            WindowInterop.ForceBottomInWindowPosChanging(lParam);
        }
        return IntPtr.Zero;
    }

    public bool UsesTaskbarPanel => _settings.ShowTaskbarPanel && TaskbarLocator.IsSupported;

    /// <summary>Starts the widget. Needs the window handle but not a visible window, which the taskbar layout does without.</summary>
    public async void Start()
    {
        InitializeTrayIcon();
        RestoreWindowPosition();
        ApplyTheme(_theme, rerenderReports: false);
        RenderLoadingState();
        if (UsesTaskbarPanel) OpenTaskbarPanel();

        _refreshTimer.Start();
        _countdownTimer.Start();

        await RefreshAllAsync();
    }

    private void MainWindow_LocationChanged(object? sender, EventArgs e)
    {
        if (!IsLoaded) return;
        _settings.Left = Left;
        _settings.Top = Top;
        SettingsService.Save(_settings);
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _refreshTimer.Stop();
        _countdownTimer.Stop();
        CloseTaskbarPanel();
        _httpClient.Dispose();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }

    private void RestoreWindowPosition()
    {
        var workArea = SystemParameters.WorkArea;
        if (_settings.Left.HasValue && _settings.Top.HasValue)
        {
            var left = _settings.Left.Value;
            var top = _settings.Top.Value;

            // Ensure widget isn't completely off-screen (e.g. disconnected monitor)
            var virtualLeft = SystemParameters.VirtualScreenLeft;
            var virtualTop = SystemParameters.VirtualScreenTop;
            var virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
            var virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;

            if (left >= virtualLeft - 40 && left <= virtualRight - 80 &&
                top >= virtualTop - 20 && top <= virtualBottom - 60)
            {
                Left = left;
                Top = top;
                return;
            }
        }

        SnapToDefaultCorner();
    }

    private void SnapToDefaultCorner()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 18;
        Top = workArea.Top + 18;
        _settings.Left = Left;
        _settings.Top = Top;
        SettingsService.Save(_settings);
    }

    private void InitializeTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = WindowInterop.CreateTrayIcon(),
            Text = "CLI Usage Widget",
            Visible = true
        };

        var menu = new Forms.ContextMenuStrip();

        var showItem = new Forms.ToolStripMenuItem("Show / Bring to Front");
        showItem.Click += (_, _) => Dispatcher.Invoke(RevealFromTray);
        menu.Items.Add(showItem);

        var refreshItem = new Forms.ToolStripMenuItem("Refresh Now");
        refreshItem.Click += (_, _) => Dispatcher.Invoke(async () => await RefreshAllAsync());
        menu.Items.Add(refreshItem);

        var sessionsItem = new Forms.ToolStripMenuItem("Sessions…");
        sessionsItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            RevealFromTray();
            ShowSessions();
        });
        menu.Items.Add(sessionsItem);

        var settingsItem = new Forms.ToolStripMenuItem("Settings & Themes…");
        settingsItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            RevealFromTray();
            SetSettingsOpen(true);
        });
        menu.Items.Add(settingsItem);

        // Theme submenu
        var themeSub = new Forms.ToolStripMenuItem("Theme");
        _themeMenuItems = new Dictionary<string, Forms.ToolStripMenuItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in WidgetThemes.All)
        {
            var themeId = t.Id;
            var item = new Forms.ToolStripMenuItem(t.Name)
            {
                Checked = string.Equals(_theme.Id, themeId, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += (_, _) => Dispatcher.Invoke(() => SetTheme(themeId));
            _themeMenuItems[themeId] = item;
            themeSub.DropDownItems.Add(item);
        }
        menu.Items.Add(themeSub);

        menu.Items.Add(new Forms.ToolStripSeparator());

        _menuShowUsed = new Forms.ToolStripMenuItem("Show % Used (instead of Remaining)")
        {
            CheckOnClick = true,
            Checked = _settings.ShowUsedInsteadOfRemaining
        };
        _menuShowUsed.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            _settings.ShowUsedInsteadOfRemaining = _menuShowUsed.Checked;
            SettingsService.Save(_settings);
            ApplyUiStateFromSettings();
            RenderReports();
        });
        menu.Items.Add(_menuShowUsed);

        _menuCompact = new Forms.ToolStripMenuItem("Compact Strip View")
        {
            CheckOnClick = true,
            Checked = _settings.IsCollapsed
        };
        _menuCompact.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            _settings.IsCollapsed = _menuCompact.Checked;
            SettingsService.Save(_settings);
            ApplyUiStateFromSettings();
            RenderReports();
        });
        menu.Items.Add(_menuCompact);

        if (TaskbarLocator.IsSupported)
        {
            _menuTaskbar = new Forms.ToolStripMenuItem("Taskbar Panel")
            {
                CheckOnClick = true,
                Checked = UsesTaskbarPanel
            };
            _menuTaskbar.Click += (_, _) => Dispatcher.Invoke(() => SetTaskbarPanel(_menuTaskbar.Checked));
            menu.Items.Add(_menuTaskbar);
        }

        // Pin mode submenu
        var pinSub = new Forms.ToolStripMenuItem("Window Pin Mode");
        _menuPinFloat = new Forms.ToolStripMenuItem("Float (Normal)");
        _menuPinFloat.Click += (_, _) => Dispatcher.Invoke(() => SetPinMode(WidgetPinMode.Float));
        _menuPinTop = new Forms.ToolStripMenuItem("Always on Top");
        _menuPinTop.Click += (_, _) => Dispatcher.Invoke(() => SetPinMode(WidgetPinMode.TopMost));
        _menuPinDesktop = new Forms.ToolStripMenuItem("Pin to Desktop (Behind Windows)");
        _menuPinDesktop.Click += (_, _) => Dispatcher.Invoke(() => SetPinMode(WidgetPinMode.Desktop));
        pinSub.DropDownItems.AddRange([_menuPinFloat, _menuPinTop, _menuPinDesktop]);
        menu.Items.Add(pinSub);

        // Refresh interval submenu
        var intervalSub = new Forms.ToolStripMenuItem("Auto-Refresh Interval");
        _intervalMenuItems = new Dictionary<int, Forms.ToolStripMenuItem>();
        foreach (var (sec, label) in new[] { (60, "Every 1 minute"), (180, "Every 3 minutes"), (300, "Every 5 minutes"), (600, "Every 10 minutes") })
        {
            var item = new Forms.ToolStripMenuItem(label) { Checked = _settings.RefreshIntervalSeconds == sec };
            item.Click += (_, _) => Dispatcher.Invoke(() => SetRefreshInterval(sec));
            _intervalMenuItems[sec] = item;
            intervalSub.DropDownItems.Add(item);
        }
        menu.Items.Add(intervalSub);

        menu.Items.Add(new Forms.ToolStripSeparator());

        _menuAutoStart = new Forms.ToolStripMenuItem("Start with Windows")
        {
            CheckOnClick = true,
            Checked = SettingsService.IsAutoStartEnabled()
        };
        _menuAutoStart.Click += (_, _) => SettingsService.SetAutoStart(_menuAutoStart.Checked);
        menu.Items.Add(_menuAutoStart);

        var resetPosItem = new Forms.ToolStripMenuItem("Reset Position");
        resetPosItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            SnapToDefaultCorner();
            RevealFromTray();
        });
        menu.Items.Add(resetPosItem);

        menu.Items.Add(new Forms.ToolStripSeparator());

        var exitItem = new Forms.ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            _isExiting = true;
            Close();
            System.Windows.Application.Current.Shutdown();
        });
        menu.Items.Add(exitItem);

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                Dispatcher.Invoke(() =>
                {
                    if (!IsVisible)
                    {
                        RevealFromTray();
                    }
                    else if (_settings.PinMode == WidgetPinMode.Desktop)
                    {
                        // Temporarily pop to Float if user clicked tray icon expecting to see it
                        Show();
                        Activate();
                    }
                    else
                    {
                        Activate();
                    }
                });
            }
        };

        SyncTrayMenuChecks();
    }

    public void RevealFromTray()
    {
        if (!IsVisible)
        {
            Show();
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        if (_settings.PinMode != WidgetPinMode.Desktop)
        {
            Activate();
        }
    }

    private void SyncTrayMenuChecks()
    {
        if (_menuShowUsed is not null) _menuShowUsed.Checked = _settings.ShowUsedInsteadOfRemaining;
        if (_menuCompact is not null) _menuCompact.Checked = _settings.IsCollapsed;
        if (_menuTaskbar is not null) _menuTaskbar.Checked = UsesTaskbarPanel;
        if (_menuPinFloat is not null) _menuPinFloat.Checked = _settings.PinMode == WidgetPinMode.Float;
        if (_menuPinTop is not null) _menuPinTop.Checked = _settings.PinMode == WidgetPinMode.TopMost;
        if (_menuPinDesktop is not null) _menuPinDesktop.Checked = _settings.PinMode == WidgetPinMode.Desktop;
        foreach (var (sec, item) in _intervalMenuItems)
        {
            item.Checked = _settings.RefreshIntervalSeconds == sec;
        }
        foreach (var (id, item) in _themeMenuItems)
        {
            item.Checked = string.Equals(_theme.Id, id, StringComparison.OrdinalIgnoreCase);
        }
        if (_menuAutoStart is not null)
        {
            _menuAutoStart.Checked = SettingsService.IsAutoStartEnabled();
        }
    }

    private void SetTheme(string themeId)
    {
        var nextTheme = WidgetThemes.GetById(themeId);
        _settings.ThemeId = nextTheme.Id;
        SettingsService.Save(_settings);
        ApplyTheme(nextTheme, rerenderReports: true);
        SyncTrayMenuChecks();
    }

    private void ApplyTheme(WidgetTheme theme, bool rerenderReports)
    {
        _theme = theme;

        var res = System.Windows.Application.Current.Resources;
        res["ThemeIconFg"] = theme.CreateBrush(theme.IconForegroundHex);
        res["ThemeIconHoverBg"] = theme.CreateBrush(theme.IconHoverBgHex);
        res["ThemeIconPressedBg"] = theme.CreateBrush(theme.IconPressedBgHex);
        res["ThemeIconHoverFg"] = theme.CreateBrush(theme.IconHoverFgHex);

        res["ThemePillBg"] = theme.CreateBrush(theme.PillBackgroundHex);
        res["ThemePillBorder"] = theme.CreateBrush(theme.PillBorderHex);
        res["ThemePillFg"] = theme.CreateBrush(theme.PillForegroundHex);
        res["ThemePillHoverBg"] = theme.CreateBrush(theme.PillHoverBgHex);
        res["ThemePillPressedBg"] = theme.CreateBrush(theme.PillPressedBgHex);

        res["ThemeTooltipBg"] = theme.CreateBrush(theme.TooltipBgHex);
        res["ThemeTooltipFg"] = theme.CreateBrush(theme.TooltipFgHex);
        res["ThemeTooltipBorder"] = theme.CreateBrush(theme.TooltipBorderHex);

        RootSurface.Background = theme.CreateSurfaceBrush();
        StatusFooterText.Foreground = theme.CreateBrush(theme.MutedTextHex);
        SettingsThemesLabel.Foreground = theme.CreateBrush(theme.MutedTextHex);
        SettingsPrefsCard.Background = theme.CreateBrush(theme.CardBackgroundHex);
        SettingsPrefsCard.BorderBrush = theme.CreateBrush(theme.CardBorderHex);

        if (_hwnd != IntPtr.Zero)
        {
            WindowInterop.ApplyThemeChrome(_hwnd, theme.IsDark, theme.UseAcrylic, theme.ToDwmBorderColorRef());
        }

        ApplyUiStateFromSettings();
        if (_isSessionsOpen) ConfigureSessions();

        if (rerenderReports)
        {
            if (_lastRefreshedAt.HasValue || _latestReports.Count > 0)
            {
                RenderReports();
            }
            else
            {
                RenderLoadingState();
            }
        }

        if (_isSettingsOpen)
        {
            RenderSettingsPanel();
        }
    }

    private void SetSettingsOpen(bool open)
    {
        _isSettingsOpen = open;
        ApplyUiStateFromSettings();
        if (_isSettingsOpen)
        {
            RenderSettingsPanel();
        }
        else
        {
            ReloadSessions(); // CLIs may have been renamed, hidden or shown
        }
    }

    public void ShowUsage() => SwitchView(toSessions: false);

    public void ShowSessions()
    {
        SwitchView(toSessions: true);
        ReloadSessions();
    }

    private void SwitchView(bool toSessions)
    {
        _isSettingsOpen = false;
        _isSessionsOpen = toSessions;
        ApplyUiStateFromSettings();
    }

    /// <summary>Does nothing unless Sessions is the open view, so usage alone never reads sessions.</summary>
    private void ReloadSessions()
    {
        if (!_isSessionsOpen) return;
        ConfigureSessions();
        _ = _sessionsView.ReloadAsync();
    }

    private void ConfigureSessions() => _sessionsView.Configure(
        [.. _providers
            .Where(p => _settings.IsVisible(p.CliId) && p.IsInstalled())
            .Select(p => new SessionCli(
                p.CliId,
                ShortName(new CliUsageReport { CliId = p.CliId }),
                p.AccentHex,
                TerminalLauncher.FindCli(p.CliId)))],
        _theme);

    private void ResumeSession(SavedSession session)
    {
        var cliPath = TerminalLauncher.FindCli(session.CliId)
            ?? throw new FileNotFoundException("The CLI's program was not found.");
        var paths = TerminalPaths.Find();
        var terminal = TerminalLauncher.Resolve(_settings.Terminal, paths);
        using var process = Process.Start(TerminalLauncher.Build(session, cliPath, terminal, paths));
    }

    private void ChooseFloatingLayout(bool isCollapsed)
    {
        _settings.IsCollapsed = isCollapsed;
        ApplyUiStateFromSettings();
        SetTaskbarPanel(false);
    }

    private void SetTaskbarPanel(bool on)
    {
        var wasOn = _taskbarPanel is not null;
        _settings.ShowTaskbarPanel = on;
        SettingsService.Save(_settings);

        if (on)
        {
            OpenTaskbarPanel();
        }
        else if (wasOn)
        {
            CloseTaskbarPanel();
            if (!IsVisible) RevealFromTray(); // Otherwise nothing of the widget would be left on screen
        }

        SyncTrayMenuChecks();
        if (_isSettingsOpen) RenderSettingsPanel();
    }

    private void OpenTaskbarPanel()
    {
        if (_taskbarPanel is not null) return;

        _taskbarPanel = new TaskbarPanelWindow();
        _taskbarPanel.ToggleRequested += () =>
        {
            if (IsVisible) Hide();
            else RevealFromTray();
        };
        _taskbarPanel.MenuRequested += () =>
        {
            if (_trayIcon?.ContextMenuStrip is not { } menu) return;
            menu.Show(Forms.Control.MousePosition);
            WindowInterop.SetForegroundWindow(menu.Handle); // Otherwise a click elsewhere would not close it
        };
        UpdateTaskbarPanel();
    }

    private void CloseTaskbarPanel()
    {
        _taskbarPanel?.Close();
        _taskbarPanel = null;
    }

    private List<CliUsageReport> VisibleReports => [.. _latestReports.Where(r => _settings.IsVisible(r.CliId))];

    private string FullName(CliUsageReport report) => _settings.LabelFor(report.CliId) ?? report.DisplayName;

    private string ShortName(CliUsageReport report) => _settings.LabelFor(report.CliId) ?? report.ShortName;

    private void UpdateTaskbarPanel()
    {
        if (_taskbarPanel is null) return;
        var now = DateTimeOffset.Now;
        _taskbarPanel.Update([.. VisibleReports.Select(r => PanelGauge.From(r, _burnRates, _lastRefreshStartedAt, now, _settings.ShowUsedInsteadOfRemaining, _settings.LabelFor(r.CliId)))], _theme);
    }

    private void SetPinMode(WidgetPinMode mode)
    {
        _settings.PinMode = mode;
        SettingsService.Save(_settings);
        ApplyPinMode();
        ApplyUiStateFromSettings();
        SyncTrayMenuChecks();
        if (_isSettingsOpen) RenderSettingsPanel();
    }

    private void ApplyPinMode()
    {
        Topmost = _settings.PinMode == WidgetPinMode.TopMost;
        if (_hwnd != IntPtr.Zero && _settings.PinMode == WidgetPinMode.Desktop)
        {
            WindowInterop.SendToDesktopBottom(_hwnd);
        }
    }

    private void SetRefreshInterval(int seconds)
    {
        _settings.RefreshIntervalSeconds = seconds;
        SettingsService.Save(_settings);
        _refreshTimer.Interval = TimeSpan.FromSeconds(seconds);
        SyncTrayMenuChecks();
        UpdateFooterText();
        if (_isSettingsOpen) RenderSettingsPanel();
    }

    private void ApplyUiStateFromSettings()
    {
        ModeToggleBtn.Content = _settings.ShowUsedInsteadOfRemaining ? "Used" : "Left";
        ModeToggleBtn.ToolTip = _settings.ShowUsedInsteadOfRemaining
            ? "Showing % used — click to show % remaining"
            : "Showing % remaining — click to show % used";

        // From Sessions the button always leads to the strip
        var canExpand = _settings.IsCollapsed && !_isSessionsOpen;
        CollapseBtn.Content = canExpand ? "\uE70D" : "\uE70E";
        CollapseBtn.ToolTip = canExpand ? "Expand cards" : "Collapse to compact strip";

        static Visibility ShownIf(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        var showUsage = !_isSettingsOpen && !_isSessionsOpen;
        SettingsPanel.Visibility = ShownIf(_isSettingsOpen);
        SessionsHost.Visibility = ShownIf(!_isSettingsOpen && _isSessionsOpen);
        CompactStrip.Visibility = ShownIf(showUsage && _settings.IsCollapsed);
        CardsHost.Visibility = ShownIf(showUsage && !_settings.IsCollapsed);
        ModeToggleBtn.Visibility = ShownIf(!_isSessionsOpen);

        UsageTab.Foreground = _theme.CreateBrush(_isSessionsOpen ? _theme.MutedTextHex : _theme.TitleForegroundHex);
        SessionsTab.Foreground = _theme.CreateBrush(_isSessionsOpen ? _theme.TitleForegroundHex : _theme.MutedTextHex);

        if (_isSettingsOpen)
        {
            SettingsBtn.Foreground = _theme.CreateBrush(_theme.AccentPrimaryHex);
            SettingsBtn.ToolTip = "Close Settings";
        }
        else
        {
            SettingsBtn.ClearValue(System.Windows.Controls.Control.ForegroundProperty);
            SettingsBtn.ToolTip = "Settings & Themes";
        }

        switch (_settings.PinMode)
        {
            case WidgetPinMode.TopMost:
                PinBtn.Content = "\uE840";
                PinBtn.Foreground = _theme.CreateBrush(_theme.AccentPrimaryHex);
                PinBtn.ToolTip = "Always on Top (click to switch to Pin to Desktop)";
                PinModeFooterText.Text = "On Top";
                PinModeFooterText.Foreground = _theme.CreateBrush(_theme.AccentPrimaryHex);
                break;
            case WidgetPinMode.Desktop:
                PinBtn.Content = "\uE7F4";
                PinBtn.Foreground = _theme.CreateBrush(_theme.AccentSecondaryHex);
                PinBtn.ToolTip = "Pinned to Desktop (click to switch to Float)";
                PinModeFooterText.Text = "Desktop";
                PinModeFooterText.Foreground = _theme.CreateBrush(_theme.AccentSecondaryHex);
                break;
            default:
                PinBtn.Content = "\uE718";
                PinBtn.ClearValue(System.Windows.Controls.Control.ForegroundProperty);
                PinBtn.ToolTip = "Float mode (click to switch to Always on Top)";
                PinModeFooterText.Text = "Float";
                PinModeFooterText.Foreground = _theme.CreateBrush(_theme.MutedTextHex);
                break;
        }

        UpdateFooterText();
    }

    private async Task RefreshAllAsync()
    {
        if (_isRefreshing) return;
        _isRefreshing = true;
        var startedAt = DateTimeOffset.Now;
        UpdateFooterText();

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var tasks = _providers.Select(p => FetchSafeAsync(p, cts.Token)).ToArray();
            var results = await Task.WhenAll(tasks);

            var knownClis = _latestReports.Select(r => r.CliId).ToList();
            _latestReports = results.Where(r => r.IsInstalled).ToList();
            _lastRefreshedAt = DateTimeOffset.Now;
            _lastRefreshStartedAt = startedAt;
            foreach (var report in _latestReports)
            {
                _burnRates.Record(report);
            }

            RenderReports();
            UpdateTrayTooltip();

            // Only when the list of CLIs changed, because it would interrupt typing a name
            if (_isSettingsOpen && !knownClis.SequenceEqual(_latestReports.Select(r => r.CliId))) RenderSettingsPanel();
        }
        finally
        {
            _isRefreshing = false;
            UpdateFooterText();
        }
    }

    private static async Task<CliUsageReport> FetchSafeAsync(ICliUsageProvider provider, CancellationToken ct)
    {
        try
        {
            return await provider.FetchAsync(ct);
        }
        catch (Exception ex)
        {
            return new CliUsageReport
            {
                CliId = provider.CliId,
                DisplayName = provider.CliId,
                IsInstalled = provider.IsInstalled(),
                IsSuccess = false,
                ErrorMessage = ex.Message,
                UpdatedAt = DateTimeOffset.Now
            };
        }
    }

    private void RenderLoadingState()
    {
        CardsHost.Children.Clear();
        var border = new Border
        {
            Background = _theme.CreateBrush(_theme.CardBackgroundHex),
            BorderBrush = _theme.CreateBrush(_theme.CardBorderHex),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 16, 14, 16)
        };
        border.Child = new TextBlock
        {
            Text = "Checking installed CLIs…",
            FontSize = 12,
            Foreground = _theme.CreateBrush(_theme.MutedTextHex),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };
        CardsHost.Children.Add(border);
    }

    private void RenderReports()
    {
        UpdateTaskbarPanel();
        CardsHost.Children.Clear();
        CompactStrip.Children.Clear();

        var reports = VisibleReports;
        if (reports.Count == 0)
        {
            var emptyText = _latestReports.Count > 0
                ? "All CLIs are hidden. Show one again in Settings (⚙)."
                : "No supported AI CLIs detected (claude, codex, agy).";
            TextBlock EmptyMessage() => new()
            {
                Text = emptyText,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Foreground = _theme.CreateBrush(_theme.MutedTextHex)
            };
            var emptyCard = new Border
            {
                Background = _theme.CreateBrush(_theme.CardBackgroundHex),
                BorderBrush = _theme.CreateBrush(_theme.CardBorderHex),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14)
            };
            emptyCard.Child = EmptyMessage();
            CardsHost.Children.Add(emptyCard);
            CompactStrip.Children.Add(EmptyMessage());
            return;
        }

        for (var i = 0; i < reports.Count; i++)
        {
            var report = reports[i];
            var card = BuildCliCard(report, isLast: i == reports.Count - 1);
            CardsHost.Children.Add(card);

            var chip = BuildCompactChip(report);
            CompactStrip.Children.Add(chip);
        }
    }

    private void RenderSettingsPanel()
    {
        ThemeGridHost.Children.Clear();
        for (var i = 0; i < WidgetThemes.All.Count; i++)
        {
            var candidate = WidgetThemes.All[i];
            var isRightCol = i % 2 == 1;
            ThemeGridHost.Children.Add(BuildThemeTile(candidate, isRightCol));
        }

        SettingsPrefsHost.Children.Clear();

        SettingsPrefsHost.Children.Add(BuildPrefRow("Display",
            BuildOptionPill("% Left", !_settings.ShowUsedInsteadOfRemaining, () =>
            {
                _settings.ShowUsedInsteadOfRemaining = false;
                SettingsService.Save(_settings);
                ApplyUiStateFromSettings();
                SyncTrayMenuChecks();
                RenderReports();
                RenderSettingsPanel();
            }),
            BuildOptionPill("% Used", _settings.ShowUsedInsteadOfRemaining, () =>
            {
                _settings.ShowUsedInsteadOfRemaining = true;
                SettingsService.Save(_settings);
                ApplyUiStateFromSettings();
                SyncTrayMenuChecks();
                RenderReports();
                RenderSettingsPanel();
            })));

        var layoutPills = new List<System.Windows.Controls.Button>
        {
            BuildOptionPill("Cards", !UsesTaskbarPanel && !_settings.IsCollapsed, () => ChooseFloatingLayout(isCollapsed: false)),
            BuildOptionPill("Compact", !UsesTaskbarPanel && _settings.IsCollapsed, () => ChooseFloatingLayout(isCollapsed: true))
        };
        if (TaskbarLocator.IsSupported)
        {
            layoutPills.Add(BuildOptionPill("Taskbar", UsesTaskbarPanel, () => SetTaskbarPanel(true)));
        }
        SettingsPrefsHost.Children.Add(BuildPrefRow("Layout", [.. layoutPills]));

        SettingsPrefsHost.Children.Add(BuildPrefRow("Pin Mode",
            BuildOptionPill("Float", _settings.PinMode == WidgetPinMode.Float, () => SetPinMode(WidgetPinMode.Float)),
            BuildOptionPill("On Top", _settings.PinMode == WidgetPinMode.TopMost, () => SetPinMode(WidgetPinMode.TopMost)),
            BuildOptionPill("Desktop", _settings.PinMode == WidgetPinMode.Desktop, () => SetPinMode(WidgetPinMode.Desktop))));

        SettingsPrefsHost.Children.Add(BuildPrefRow("Refresh",
            BuildOptionPill("1m", _settings.RefreshIntervalSeconds == 60, () => SetRefreshInterval(60)),
            BuildOptionPill("3m", _settings.RefreshIntervalSeconds == 180, () => SetRefreshInterval(180)),
            BuildOptionPill("5m", _settings.RefreshIntervalSeconds == 300, () => SetRefreshInterval(300)),
            BuildOptionPill("10m", _settings.RefreshIntervalSeconds == 600, () => SetRefreshInterval(600))));

        var terminals = TerminalPaths.Find();
        var chosenTerminal = TerminalLauncher.Resolve(_settings.Terminal, terminals);
        SettingsPrefsHost.Children.Add(BuildPrefRow("Terminal",
            [.. TerminalLauncher.Available(terminals).Select(choice =>
                BuildOptionPill(TerminalName(choice), choice == chosenTerminal, () =>
                {
                    _settings.Terminal = choice.ToString();
                    SettingsService.Save(_settings);
                    RenderSettingsPanel();
                }))]));

        SettingsPrefsHost.Children.Add(BuildSettingsDivider());

        foreach (var report in _latestReports)
        {
            var isVisible = _settings.IsVisible(report.CliId);
            var visibilityPill = BuildOptionPill(isVisible ? "Visible" : "Hidden", isVisible, () =>
            {
                _settings.SetVisible(report.CliId, !isVisible);
                ApplyCliPreferences();
                RenderSettingsPanel();
            });
            visibilityPill.MinWidth = 58;
            visibilityPill.ToolTip = isVisible ? $"Hide {report.ShortName}" : $"Show {report.ShortName}";
            SettingsPrefsHost.Children.Add(BuildPrefRow(report.ShortName, BuildLabelBox(report), visibilityPill));
        }

        if (_latestReports.Count > 0) SettingsPrefsHost.Children.Add(BuildSettingsDivider());

        var autoStartEnabled = SettingsService.IsAutoStartEnabled();
        var bottomRow = new Grid();
        bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var autoStartBtn = BuildOptionPill(
            autoStartEnabled ? "Start with Windows: On" : "Start with Windows: Off",
            autoStartEnabled,
            () =>
            {
                SettingsService.SetAutoStart(!autoStartEnabled);
                SyncTrayMenuChecks();
                RenderSettingsPanel();
            });
        autoStartBtn.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        Grid.SetColumn(autoStartBtn, 0);
        bottomRow.Children.Add(autoStartBtn);

        var resetPosBtn = BuildOptionPill("Reset Pos", false, () =>
        {
            SnapToDefaultCorner();
        });
        resetPosBtn.ToolTip = "Snap widget back to the default screen corner";
        Grid.SetColumn(resetPosBtn, 1);
        bottomRow.Children.Add(resetPosBtn);

        SettingsPrefsHost.Children.Add(bottomRow);
    }

    private UIElement BuildThemeTile(WidgetTheme candidate, bool isRightCol)
    {
        var isSelected = string.Equals(_theme.Id, candidate.Id, StringComparison.OrdinalIgnoreCase);

        var tileBorder = new Border
        {
            Background = isSelected
                ? _theme.CreateBrush(_theme.AccentSurfaceHex)
                : _theme.CreateBrush(_theme.CardBackgroundHex),
            BorderBrush = isSelected
                ? _theme.CreateBrush(_theme.AccentPrimaryHex)
                : _theme.CreateBrush(_theme.CardBorderHex),
            BorderThickness = new Thickness(isSelected ? 1.5 : 1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 7, 8, 7),
            Cursor = System.Windows.Input.Cursors.Hand,
            SnapsToDevicePixels = true
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Mini visual swatch representing the theme
        var swatch = new Border
        {
            Width = 28,
            Height = 22,
            CornerRadius = new CornerRadius(5),
            Background = candidate.CreateBrush(candidate.PreviewBgHex),
            BorderBrush = candidate.CreateBrush(candidate.DwmBorderHex),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(3.5, 4, 3.5, 3.5),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        var swatchStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        swatchStack.Children.Add(new Border
        {
            Height = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = candidate.CreateBrush(candidate.PreviewAccent1Hex),
            Margin = new Thickness(0, 0, 4, 2.5)
        });
        swatchStack.Children.Add(new Border
        {
            Height = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = candidate.CreateBrush(candidate.PreviewAccent2Hex),
            Margin = new Thickness(0, 0, 1, 2.5)
        });
        swatchStack.Children.Add(new Border
        {
            Height = 2.5,
            CornerRadius = new CornerRadius(1.2),
            Background = candidate.CreateBrush(candidate.PreviewCardHex)
        });
        swatch.Child = swatchStack;
        Grid.SetColumn(swatch, 0);
        grid.Children.Add(swatch);

        // Theme title & description
        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(new TextBlock
        {
            Text = candidate.Name,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.CreateBrush(_theme.PrimaryTextHex),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        textStack.Children.Add(new TextBlock
        {
            Text = candidate.Description,
            FontSize = 9.5,
            Foreground = _theme.CreateBrush(_theme.MutedTextHex),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(textStack, 1);
        grid.Children.Add(textStack);

        if (isSelected)
        {
            var check = new TextBlock
            {
                Text = "\uE73E",
                FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 10,
                Foreground = _theme.CreateBrush(_theme.AccentPrimaryHex),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(3, 1, 0, 0)
            };
            Grid.SetColumn(check, 2);
            grid.Children.Add(check);
        }

        tileBorder.Child = grid;

        var defaultBg = tileBorder.Background;
        var hoverBg = isSelected
            ? _theme.CreateBrush(_theme.AccentSurfaceHex)
            : _theme.CreateBrush(_theme.PillHoverBgHex);

        tileBorder.MouseEnter += (_, _) => tileBorder.Background = hoverBg;
        tileBorder.MouseLeave += (_, _) => tileBorder.Background = defaultBg;
        tileBorder.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            SetTheme(candidate.Id);
        };

        var wrapper = new Border
        {
            Margin = new Thickness(isRightCol ? 3 : 0, 0, isRightCol ? 0 : 3, 6),
            Child = tileBorder
        };

        return wrapper;
    }

    private Border BuildSettingsDivider() => new()
    {
        Height = 1,
        Background = _theme.CreateBrush(_theme.DividerHex),
        Margin = new Thickness(0, 5, 0, 7)
    };

    private void ApplyCliPreferences()
    {
        SettingsService.Save(_settings);
        RenderReports();
        UpdateTrayTooltip();
    }

    /// <summary>Renames the CLI everywhere while typing. Empty means the default name.</summary>
    private Grid BuildLabelBox(CliUsageReport report)
    {
        var box = new System.Windows.Controls.TextBox
        {
            Text = _settings.LabelFor(report.CliId) ?? string.Empty,
            MaxLength = 20,
            FontSize = 10.5,
            Padding = new Thickness(5, 2, 5, 2),
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = _theme.CreateBrush(_theme.ChipBackgroundHex),
            BorderBrush = _theme.CreateBrush(_theme.ChipBorderHex),
            Foreground = _theme.CreateBrush(_theme.PrimaryTextHex),
            CaretBrush = _theme.CreateBrush(_theme.PrimaryTextHex),
            ToolTip = $"Your own name for {report.DisplayName}. Leave empty for the default."
        };
        System.Windows.Automation.AutomationProperties.SetName(box, $"Name for {report.ShortName}");

        var hint = new TextBlock
        {
            Text = "Custom name",
            FontSize = 10.5,
            Foreground = _theme.CreateBrush(_theme.MutedTextHex),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        void ShowHint() => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowHint();

        box.TextChanged += (_, _) =>
        {
            ShowHint();
            _settings.SetLabel(report.CliId, box.Text);
            ApplyCliPreferences();
        };

        var host = new Grid { Width = 130 };
        host.Children.Add(box);
        host.Children.Add(hint);
        return host;
    }

    private static string TerminalName(TerminalChoice choice) => choice switch
    {
        TerminalChoice.WindowsTerminal => "Windows Terminal",
        TerminalChoice.CommandPrompt => "Command Prompt",
        _ => choice.ToString()
    };

    private UIElement BuildPrefRow(string label, params FrameworkElement[] options)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var lbl = new TextBlock
        {
            Text = label,
            FontSize = 11,
            Foreground = _theme.CreateBrush(_theme.SecondaryTextHex),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 4)
        };
        Grid.SetColumn(lbl, 0);
        row.Children.Add(lbl);

        var pills = new WrapPanel
        {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        foreach (var option in options)
        {
            option.Margin = new Thickness(4, 0, 0, 4);
            pills.Children.Add(option);
        }
        Grid.SetColumn(pills, 1);
        row.Children.Add(pills);

        return row;
    }

    private System.Windows.Controls.Button BuildOptionPill(string text, bool isActive, Action onClick) =>
        BuildOptionPill(_theme, text, isActive, onClick);

    internal static System.Windows.Controls.Button BuildOptionPill(
        WidgetTheme theme, string text, bool isActive, Action onClick)
    {
        var btn = new System.Windows.Controls.Button
        {
            Style = (Style)System.Windows.Application.Current.Resources["SettingsOptionButton"],
            Content = text,
            Padding = new Thickness(8, 3, 8, 3),
            FontSize = 10.5
        };

        if (isActive)
        {
            btn.Background = theme.CreateBrush(theme.AccentSurfaceHex);
            btn.BorderBrush = theme.CreateBrush(theme.AccentPrimaryHex);
            btn.Foreground = theme.CreateBrush(theme.PrimaryTextHex);
            btn.FontWeight = FontWeights.SemiBold;
        }

        btn.Click += (_, _) => onClick();
        return btn;
    }

    private UIElement BuildCliCard(CliUsageReport report, bool isLast)
    {
        var accentColor = ParseColor(report.AccentHex);
        var accentBrush = new SolidColorBrush(accentColor);
        var badgeBg = new SolidColorBrush(MediaColor.FromArgb(38, accentColor.R, accentColor.G, accentColor.B));

        var card = new Border
        {
            Background = _theme.CreateBrush(_theme.CardBackgroundHex),
            BorderBrush = _theme.CreateBrush(_theme.CardBorderHex),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 10),
            Margin = new Thickness(0, 0, 0, isLast ? 0 : 8)
        };

        var stack = new StackPanel();

        // Card header row
        var header = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var dot = new Ellipse
        {
            Width = 7.5,
            Height = 7.5,
            Fill = accentBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0)
        };
        Grid.SetColumn(dot, 0);
        header.Children.Add(dot);

        var title = new TextBlock
        {
            Text = FullName(report),
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Display, Segoe UI"),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.CreateBrush(_theme.TitleForegroundHex),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(title, 1);
        header.Children.Add(title);

        if (!string.IsNullOrWhiteSpace(report.PlanBadge))
        {
            var badge = new Border
            {
                Background = badgeBg,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5.5, 1, 5.5, 1.5),
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = report.PlanBadge,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = accentBrush
                }
            };
            Grid.SetColumn(badge, 2);
            header.Children.Add(badge);
        }

        if (!string.IsNullOrWhiteSpace(report.SourceLabel))
        {
            var source = new TextBlock
            {
                Text = report.SourceLabel,
                FontSize = 10,
                Foreground = _theme.CreateBrush(_theme.MutedTextHex),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(source, 3);
            header.Children.Add(source);
        }

        stack.Children.Add(header);

        if (!report.IsSuccess)
        {
            var errBox = new Border
            {
                Background = _theme.CreateBrush(_theme.ErrorBoxBgHex),
                BorderBrush = _theme.CreateBrush(_theme.ErrorBoxBorderHex),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5)
            };
            errBox.Child = new TextBlock
            {
                Text = report.ErrorMessage ?? "Unable to fetch usage",
                FontSize = 11,
                Foreground = _theme.CreateBrush(_theme.ErrorBoxTextHex),
                TextWrapping = TextWrapping.Wrap
            };
            stack.Children.Add(errBox);
        }
        else
        {
            for (var gIdx = 0; gIdx < report.Groups.Count; gIdx++)
            {
                var group = report.Groups[gIdx];
                if (gIdx > 0)
                {
                    stack.Children.Add(new Border
                    {
                        Height = 1,
                        Background = _theme.CreateBrush(_theme.DividerHex),
                        Margin = new Thickness(0, 7, 0, 6)
                    });
                }

                if (!string.IsNullOrWhiteSpace(group.GroupName))
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = group.GroupName.ToUpperInvariant(),
                        FontSize = 9.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = _theme.CreateBrush(_theme.MutedTextHex),
                        Margin = new Thickness(0, 0, 0, 5)
                    });
                }

                stack.Children.Add(BuildQuotaRow(group.FiveHour, accentColor, report.ExtraTooltip, isBottomRow: false));
                stack.Children.Add(BuildQuotaRow(group.Weekly, accentColor, report.ExtraTooltip, isBottomRow: true));
            }
        }

        card.Child = stack;
        return card;
    }

    private UIElement BuildQuotaRow(QuotaWindow window, MediaColor cliAccent, string? extraTooltip, bool isBottomRow)
    {
        var showUsed = _settings.ShowUsedInsteadOfRemaining;
        var displayedPct = showUsed ? window.UsedPercent : window.RemainingPercent;
        var barFraction = window.IsKnown ? Math.Clamp(displayedPct / 100.0, 0.0, 1.0) : 0.0;

        var barBrush = PickBarBrush(window, cliAccent);
        var pctTextBrush = PickPercentTextBrush(window);

        var container = new StackPanel
        {
            Margin = new Thickness(0, 0, 0, isBottomRow ? 0 : 7),
            Background = WpfBrushes.Transparent
        };

        var tooltipText = window.IsKnown
            ? $"{window.Label}\n{window.RemainingPercent:0.#}% remaining · {window.UsedPercent:0.#}% used\n{window.FormatResetLocalTime()}"
            : $"{window.Label}\nData unavailable";
        if (!string.IsNullOrWhiteSpace(extraTooltip) && isBottomRow)
        {
            tooltipText += "\n" + extraTooltip;
        }
        container.ToolTip = tooltipText;

        var row = new Grid { Margin = new Thickness(0, 0, 0, 3.5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });

        var labelText = new TextBlock
        {
            Text = window.Label,
            FontSize = 11.5,
            Foreground = _theme.CreateBrush(_theme.SecondaryTextHex),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(labelText, 0);
        row.Children.Add(labelText);

        var resetText = new TextBlock
        {
            Text = window.FormatResetCountdown(),
            FontSize = 10.5,
            Foreground = _theme.CreateBrush(_theme.MutedTextHex),
            Margin = new Thickness(6, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(resetText, 1);
        row.Children.Add(resetText);

        var pctText = new TextBlock
        {
            Text = window.IsKnown ? $"{Math.Round(displayedPct):0}%" : "—",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = pctTextBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(pctText, 2);
        row.Children.Add(pctText);

        container.Children.Add(row);

        // Rounded progress bar using proportional star columns
        var track = new Border
        {
            Height = 5.5,
            CornerRadius = new CornerRadius(2.75),
            Background = _theme.CreateBrush(_theme.TrackBackgroundHex),
            ClipToBounds = true
        };

        if (window.IsKnown && barFraction > 0.001)
        {
            var barGrid = new Grid();
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(barFraction, GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0, 1.0 - barFraction), GridUnitType.Star) });

            var fill = new Border
            {
                Background = barBrush,
                CornerRadius = new CornerRadius(2.75)
            };
            Grid.SetColumn(fill, 0);
            barGrid.Children.Add(fill);
            track.Child = barGrid;
        }

        container.Children.Add(track);
        return container;
    }

    private UIElement BuildCompactChip(CliUsageReport report)
    {
        var accent = ParseColor(report.AccentHex);
        var showUsed = _settings.ShowUsedInsteadOfRemaining;

        string summary;
        string tooltip;
        if (!report.IsSuccess || report.Groups.Count == 0)
        {
            summary = "err";
            tooltip = $"{FullName(report)}: {report.ErrorMessage ?? "Error"}";
        }
        else
        {
            var worst5h = report.Groups.MinBy(g => g.FiveHour.RemainingPercent)!.FiveHour;
            var worstWk = report.Groups.MinBy(g => g.Weekly.RemainingPercent)!.Weekly;
            var p5 = showUsed ? worst5h.UsedPercent : worst5h.RemainingPercent;
            var pw = showUsed ? worstWk.UsedPercent : worstWk.RemainingPercent;
            summary = $"{Math.Round(p5):0}% / {Math.Round(pw):0}%";

            var lines = new List<string> { $"{FullName(report)} ({(showUsed ? "% used" : "% left")})" };
            foreach (var g in report.Groups)
            {
                var prefix = string.IsNullOrWhiteSpace(g.GroupName) ? "" : $"{g.GroupName}: ";
                var g5 = showUsed ? g.FiveHour.UsedPercent : g.FiveHour.RemainingPercent;
                var gw = showUsed ? g.Weekly.UsedPercent : g.Weekly.RemainingPercent;
                lines.Add($"{prefix}5h {g5:0.#}% · Weekly {gw:0.#}%");
            }
            tooltip = string.Join("\n", lines);
        }

        var chip = new Border
        {
            Background = _theme.CreateBrush(_theme.ChipBackgroundHex),
            BorderBrush = _theme.CreateBrush(_theme.ChipBorderHex),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(7, 4, 8, 4),
            Margin = new Thickness(0, 0, 6, 4),
            ToolTip = tooltip
        };

        var sp = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        sp.Children.Add(new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = new SolidColorBrush(accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        });
        sp.Children.Add(new TextBlock
        {
            Text = $"{ShortName(report)} ",
            FontSize = 11,
            Foreground = _theme.CreateBrush(_theme.SecondaryTextHex),
            VerticalAlignment = VerticalAlignment.Center
        });
        sp.Children.Add(new TextBlock
        {
            Text = summary,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.CreateBrush(_theme.PrimaryTextHex),
            VerticalAlignment = VerticalAlignment.Center
        });

        chip.Child = sp;
        return chip;
    }

    private MediaBrush PickBarBrush(QuotaWindow window, MediaColor cliAccent)
    {
        if (!window.IsKnown) return _theme.CreateBrush(_theme.UnknownBarHex);
        if (window.RemainingPercent <= 15.0) return _theme.CreateBrush(_theme.DangerBarHex);
        if (window.RemainingPercent <= 35.0) return _theme.CreateBrush(_theme.WarningBarHex);
        return new SolidColorBrush(cliAccent);
    }

    private MediaBrush PickPercentTextBrush(QuotaWindow window)
    {
        if (!window.IsKnown) return _theme.CreateBrush(_theme.UnknownTextHex);
        if (window.RemainingPercent <= 15.0) return _theme.CreateBrush(_theme.DangerTextHex);
        if (window.RemainingPercent <= 35.0) return _theme.CreateBrush(_theme.WarningTextHex);
        return _theme.CreateBrush(_theme.PrimaryTextHex);
    }

    private void UpdateFooterText()
    {
        // On Sessions, both belong to the list, whatever the usage refresh is doing
        RefreshBtn.IsEnabled = _isSessionsOpen || !_isRefreshing;

        var intervalMin = Math.Max(1, _settings.RefreshIntervalSeconds / 60);
        StatusFooterText.Text =
            _isSessionsOpen ? _sessionsView.StatusText
            : _isRefreshing ? "Refreshing usage…"
            : _lastRefreshedAt.HasValue ? $"Updated {_lastRefreshedAt.Value:h:mm tt} · Auto {intervalMin}m"
            : $"Auto {intervalMin}m";
    }

    private void UpdateTrayTooltip()
    {
        if (_trayIcon is null) return;
        var parts = new List<string>();
        foreach (var r in VisibleReports)
        {
            if (r.IsSuccess && r.Groups.Count > 0)
            {
                var g = r.Groups[0];
                parts.Add($"{ShortName(r)} {Math.Round(g.FiveHour.RemainingPercent):0}%/{Math.Round(g.Weekly.RemainingPercent):0}%");
            }
        }

        // NotifyIcon.Text max length is 63 chars in WinForms
        var text = parts.Count > 0 ? string.Join(" · ", parts) : "CLI Usage Widget";
        if (text.Length > 63) text = text[..63];
        _trayIcon.Text = text;
    }

    private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
            if (_settings.PinMode == WidgetPinMode.Desktop && _hwnd != IntPtr.Zero)
            {
                WindowInterop.SendToDesktopBottom(_hwnd);
            }
        }
    }

    private void ModeToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowUsedInsteadOfRemaining = !_settings.ShowUsedInsteadOfRemaining;
        SettingsService.Save(_settings);
        ApplyUiStateFromSettings();
        SyncTrayMenuChecks();
        RenderReports();
        if (_isSettingsOpen) RenderSettingsPanel();
    }

    private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isSessionsOpen) ReloadSessions();
        else await RefreshAllAsync();
    }

    private void UsageTab_Click(object sender, RoutedEventArgs e) => ShowUsage();

    private void SessionsTab_Click(object sender, RoutedEventArgs e) => ShowSessions();

    private void PinBtn_Click(object sender, RoutedEventArgs e) => CyclePinMode();

    private void SettingsBtn_Click(object sender, RoutedEventArgs e) => SetSettingsOpen(!_isSettingsOpen);

    private void SettingsDoneBtn_Click(object sender, RoutedEventArgs e) => SetSettingsOpen(false);

    private void PinModeFooterText_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => CyclePinMode();

    private void CyclePinMode()
    {
        var next = _settings.PinMode switch
        {
            WidgetPinMode.Float => WidgetPinMode.TopMost,
            WidgetPinMode.TopMost => WidgetPinMode.Desktop,
            _ => WidgetPinMode.Float
        };
        SetPinMode(next);
    }

    private void CollapseBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.IsCollapsed = _isSessionsOpen || !_settings.IsCollapsed;
        SettingsService.Save(_settings);
        ShowUsage();
        SyncTrayMenuChecks();
    }

    private void HideBtn_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private static MediaColor ParseColor(string hex)
        => (MediaColor)MediaColorConverter.ConvertFromString(hex);

    private static SolidColorBrush ParseBrush(string hex)
        => new(ParseColor(hex));
}

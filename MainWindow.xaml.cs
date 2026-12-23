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
    private List<CliUsageReport> _latestReports = [];
    private Forms.NotifyIcon? _trayIcon;
    private IntPtr _hwnd;
    private bool _isRefreshing;
    private bool _isExiting;
    private DateTimeOffset? _lastRefreshedAt;

    // Tray menu items we keep in sync
    private Forms.ToolStripMenuItem? _menuShowUsed;
    private Forms.ToolStripMenuItem? _menuCompact;
    private Forms.ToolStripMenuItem? _menuAutoStart;
    private Forms.ToolStripMenuItem? _menuPinFloat;
    private Forms.ToolStripMenuItem? _menuPinTop;
    private Forms.ToolStripMenuItem? _menuPinDesktop;
    private Dictionary<int, Forms.ToolStripMenuItem> _intervalMenuItems = [];

    public MainWindow()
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

        Loaded += MainWindow_Loaded;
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

        var source = PresentationSource.FromVisual(this) as HwndSource;
        if (source is not null)
        {
            _hwnd = source.Handle;
            WindowInterop.ApplyWindows11AcrylicStyle(_hwnd);
            source.AddHook(WndProc);
        }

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

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        InitializeTrayIcon();
        RestoreWindowPosition();
        ApplyUiStateFromSettings();
        RenderLoadingState();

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
        if (_menuPinFloat is not null) _menuPinFloat.Checked = _settings.PinMode == WidgetPinMode.Float;
        if (_menuPinTop is not null) _menuPinTop.Checked = _settings.PinMode == WidgetPinMode.TopMost;
        if (_menuPinDesktop is not null) _menuPinDesktop.Checked = _settings.PinMode == WidgetPinMode.Desktop;
        foreach (var (sec, item) in _intervalMenuItems)
        {
            item.Checked = _settings.RefreshIntervalSeconds == sec;
        }
    }

    private void SetPinMode(WidgetPinMode mode)
    {
        _settings.PinMode = mode;
        SettingsService.Save(_settings);
        ApplyPinMode();
        ApplyUiStateFromSettings();
        SyncTrayMenuChecks();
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
    }

    private void ApplyUiStateFromSettings()
    {
        ModeToggleBtn.Content = _settings.ShowUsedInsteadOfRemaining ? "Used" : "Left";
        ModeToggleBtn.ToolTip = _settings.ShowUsedInsteadOfRemaining
            ? "Showing % used — click to show % remaining"
            : "Showing % remaining — click to show % used";

        CollapseBtn.Content = _settings.IsCollapsed ? "\uE70D" : "\uE70E";
        CollapseBtn.ToolTip = _settings.IsCollapsed ? "Expand cards" : "Collapse to compact strip";

        CompactStrip.Visibility = _settings.IsCollapsed ? Visibility.Visible : Visibility.Collapsed;
        CardsHost.Visibility = _settings.IsCollapsed ? Visibility.Collapsed : Visibility.Visible;

        switch (_settings.PinMode)
        {
            case WidgetPinMode.TopMost:
                PinBtn.Content = "\uE840";
                PinBtn.Foreground = ParseBrush("#60A5FA");
                PinBtn.ToolTip = "Always on Top (click to switch to Pin to Desktop)";
                PinModeFooterText.Text = "On Top";
                PinModeFooterText.Foreground = ParseBrush("#60A5FA");
                break;
            case WidgetPinMode.Desktop:
                PinBtn.Content = "\uE7F4";
                PinBtn.Foreground = ParseBrush("#34D399");
                PinBtn.ToolTip = "Pinned to Desktop (click to switch to Float)";
                PinModeFooterText.Text = "Desktop";
                PinModeFooterText.Foreground = ParseBrush("#34D399");
                break;
            default:
                PinBtn.Content = "\uE718";
                PinBtn.Foreground = ParseBrush("#B4BDD0");
                PinBtn.ToolTip = "Float mode (click to switch to Always on Top)";
                PinModeFooterText.Text = "Float";
                PinModeFooterText.Foreground = ParseBrush("#828CA0");
                break;
        }

        UpdateFooterText();
    }

    private async Task RefreshAllAsync()
    {
        if (_isRefreshing) return;
        _isRefreshing = true;
        RefreshBtn.IsEnabled = false;
        StatusFooterText.Text = "Refreshing usage…";

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var tasks = _providers.Select(p => FetchSafeAsync(p, cts.Token)).ToArray();
            var results = await Task.WhenAll(tasks);

            _latestReports = results.Where(r => r.IsInstalled).ToList();
            _lastRefreshedAt = DateTimeOffset.Now;

            RenderReports();
            UpdateTrayTooltip();
        }
        finally
        {
            _isRefreshing = false;
            RefreshBtn.IsEnabled = true;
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
            Background = ParseBrush("#14FFFFFF"),
            BorderBrush = ParseBrush("#1AFFFFFF"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 16, 14, 16)
        };
        border.Child = new TextBlock
        {
            Text = "Checking installed CLIs…",
            FontSize = 12,
            Foreground = ParseBrush("#94A3B8"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };
        CardsHost.Children.Add(border);
    }

    private void RenderReports()
    {
        CardsHost.Children.Clear();
        CompactStrip.Children.Clear();

        if (_latestReports.Count == 0)
        {
            var emptyCard = new Border
            {
                Background = ParseBrush("#14FFFFFF"),
                BorderBrush = ParseBrush("#1AFFFFFF"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14)
            };
            emptyCard.Child = new TextBlock
            {
                Text = "No supported AI CLIs detected (claude, codex, agy).",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Foreground = ParseBrush("#94A3B8")
            };
            CardsHost.Children.Add(emptyCard);
            return;
        }

        for (var i = 0; i < _latestReports.Count; i++)
        {
            var report = _latestReports[i];
            var card = BuildCliCard(report, isLast: i == _latestReports.Count - 1);
            CardsHost.Children.Add(card);

            var chip = BuildCompactChip(report);
            CompactStrip.Children.Add(chip);
        }
    }

    private UIElement BuildCliCard(CliUsageReport report, bool isLast)
    {
        var accentColor = ParseColor(report.AccentHex);
        var accentBrush = new SolidColorBrush(accentColor);
        var badgeBg = new SolidColorBrush(MediaColor.FromArgb(38, accentColor.R, accentColor.G, accentColor.B));

        var card = new Border
        {
            Background = ParseBrush("#12FFFFFF"),
            BorderBrush = ParseBrush("#1CFFFFFF"),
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
            Text = report.DisplayName,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Display, Segoe UI"),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ParseBrush("#F8FAFC"),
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
                Foreground = ParseBrush("#7C879C"),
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
                Background = ParseBrush("#24EF4444"),
                BorderBrush = ParseBrush("#44EF4444"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5)
            };
            errBox.Child = new TextBlock
            {
                Text = report.ErrorMessage ?? "Unable to fetch usage",
                FontSize = 11,
                Foreground = ParseBrush("#FCA5A5"),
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
                        Background = ParseBrush("#14FFFFFF"),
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
                        Foreground = ParseBrush("#8B96AB"),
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
            Foreground = ParseBrush("#CBD5E1"),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(labelText, 0);
        row.Children.Add(labelText);

        var resetText = new TextBlock
        {
            Text = window.FormatResetCountdown(),
            FontSize = 10.5,
            Foreground = ParseBrush("#7F8A9F"),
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
            Background = ParseBrush("#20FFFFFF"),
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
            tooltip = $"{report.DisplayName}: {report.ErrorMessage ?? "Error"}";
        }
        else
        {
            var worst5h = report.Groups.MinBy(g => g.FiveHour.RemainingPercent)!.FiveHour;
            var worstWk = report.Groups.MinBy(g => g.Weekly.RemainingPercent)!.Weekly;
            var p5 = showUsed ? worst5h.UsedPercent : worst5h.RemainingPercent;
            var pw = showUsed ? worstWk.UsedPercent : worstWk.RemainingPercent;
            summary = $"{Math.Round(p5):0}% / {Math.Round(pw):0}%";

            var lines = new List<string> { $"{report.DisplayName} ({(showUsed ? "% used" : "% left")})" };
            foreach (var g in report.Groups)
            {
                var prefix = string.IsNullOrWhiteSpace(g.GroupName) ? "" : $"{g.GroupName}: ";
                var g5 = showUsed ? g.FiveHour.UsedPercent : g.FiveHour.RemainingPercent;
                var gw = showUsed ? g.Weekly.UsedPercent : g.Weekly.RemainingPercent;
                lines.Add($"{prefix}5h {g5:0.#}% · Weekly {gw:0.#}%");
            }
            tooltip = string.Join("\n", lines);
        }

        var shortTitle = report.CliId switch
        {
            "claude" => "Claude",
            "codex" => "Codex",
            "agy" => "agy",
            _ => report.DisplayName
        };

        var chip = new Border
        {
            Background = ParseBrush("#16FFFFFF"),
            BorderBrush = ParseBrush("#22FFFFFF"),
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
            Text = $"{shortTitle} ",
            FontSize = 11,
            Foreground = ParseBrush("#B8C2D4"),
            VerticalAlignment = VerticalAlignment.Center
        });
        sp.Children.Add(new TextBlock
        {
            Text = summary,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = ParseBrush("#F8FAFC"),
            VerticalAlignment = VerticalAlignment.Center
        });

        chip.Child = sp;
        return chip;
    }

    private static MediaBrush PickBarBrush(QuotaWindow window, MediaColor cliAccent)
    {
        if (!window.IsKnown) return ParseBrush("#475569");
        if (window.RemainingPercent <= 15.0) return ParseBrush("#EF4444");
        if (window.RemainingPercent <= 35.0) return ParseBrush("#F59E0B");
        return new SolidColorBrush(cliAccent);
    }

    private static MediaBrush PickPercentTextBrush(QuotaWindow window)
    {
        if (!window.IsKnown) return ParseBrush("#64748B");
        if (window.RemainingPercent <= 15.0) return ParseBrush("#F87171");
        if (window.RemainingPercent <= 35.0) return ParseBrush("#FBBF24");
        return ParseBrush("#F1F5F9");
    }

    private void UpdateFooterText()
    {
        var intervalMin = Math.Max(1, _settings.RefreshIntervalSeconds / 60);
        if (_lastRefreshedAt.HasValue)
        {
            StatusFooterText.Text = $"Updated {_lastRefreshedAt.Value:h:mm tt} · Auto {intervalMin}m";
        }
        else
        {
            StatusFooterText.Text = $"Auto {intervalMin}m";
        }
    }

    private void UpdateTrayTooltip()
    {
        if (_trayIcon is null) return;
        var parts = new List<string>();
        foreach (var r in _latestReports)
        {
            if (r.IsSuccess && r.Groups.Count > 0)
            {
                var g = r.Groups[0];
                var shortName = r.CliId switch { "claude" => "Claude", "codex" => "Codex", "agy" => "agy", _ => r.CliId };
                parts.Add($"{shortName} {Math.Round(g.FiveHour.RemainingPercent):0}%/{Math.Round(g.Weekly.RemainingPercent):0}%");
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
    }

    private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAllAsync();
    }

    private void PinBtn_Click(object sender, RoutedEventArgs e) => CyclePinMode();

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
        _settings.IsCollapsed = !_settings.IsCollapsed;
        SettingsService.Save(_settings);
        ApplyUiStateFromSettings();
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

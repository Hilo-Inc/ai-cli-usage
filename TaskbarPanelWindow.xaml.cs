using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CliUsageWidget.Models;
using CliUsageWidget.Native;
using CliUsageWidget.Services;
using Microsoft.Win32;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MediaBrush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;
using Rectangle = System.Drawing.Rectangle;

namespace CliUsageWidget;

/// <summary>Usage gauges drawn over the free space of the primary taskbar.</summary>
public partial class TaskbarPanelWindow : Window
{
    private const string PersonalizeKeyPath = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const double SideMargin = 8;

    private readonly record struct Density(double BarWidth, double Spacing, bool UseDots, bool OnlyMostUrgent);

    // Roomiest first
    private static readonly Density[] Densities =
    [
        new(72, 16, false, false),
        new(44, 12, false, false),
        new(44, 12, true, false),
        new(44, 12, true, true)
    ];

    private readonly IntPtr _hwnd;
    private readonly IntPtr _foregroundHook;
    private readonly WindowInterop.WinEventProc _onForegroundChanged; // The hook does not keep this alive
    private readonly DispatcherTimer _locateTimer;
    private readonly DispatcherTimer _raiseTimer;

    private IReadOnlyList<PanelGauge> _gauges = [];
    private WidgetTheme? _theme;
    private TaskbarSnapshot? _taskbar;
    private Rectangle? _bounds;
    private object? _drawn;
    private bool _isLocating;
    private bool _isClosed;

    public event Action? ToggleRequested;
    public event Action? MenuRequested;

    public TaskbarPanelWindow()
    {
        InitializeComponent();

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        WindowInterop.ApplyPanelStyle(_hwnd);

        _onForegroundChanged = (_, _, _, _, _, _, _) => KeepInPlace();
        _foregroundHook = WindowInterop.HookForegroundChanges(_onForegroundChanged);

        _locateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _locateTimer.Tick += async (_, _) => await LocateAsync();
        _raiseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _raiseTimer.Tick += (_, _) => KeepInPlace();

        MouseLeftButtonUp += (_, _) => ToggleRequested?.Invoke();
        MouseRightButtonUp += (_, _) => MenuRequested?.Invoke();
    }

    public void Update(IReadOnlyList<PanelGauge> gauges, WidgetTheme theme)
    {
        _gauges = gauges;
        _theme = theme;
        if (!_locateTimer.IsEnabled)
        {
            _locateTimer.Start();
            _raiseTimer.Start();
            _ = LocateAsync();
        }

        Draw();
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        _locateTimer.Stop();
        _raiseTimer.Stop();
        WindowInterop.UnhookWinEvent(_foregroundHook);
        base.OnClosed(e);
    }

    private async Task LocateAsync()
    {
        if (_isLocating) return;
        _isLocating = true;
        try
        {
            _taskbar = await Task.Run(TaskbarLocator.Read);
        }
        finally
        {
            _isLocating = false;
        }

        if (!_isClosed) Draw();
    }

    /// <summary>Redraws if anything changed, then puts the panel where it belongs.</summary>
    private void Draw()
    {
        var gap = _taskbar is { } taskbar ? TaskbarLocator.ComputeGap(taskbar) : null;
        if (gap is not { } free || _theme is not { } theme)
        {
            _bounds = null;
            _drawn = null;
            KeepInPlace();
            return;
        }

        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var isLight = Registry.GetValue(PersonalizeKeyPath, "SystemUsesLightTheme", 0) is 1;

        // Redrawing closes an open tooltip, so skip it when it would change nothing
        var state = (free, scale, isLight, theme.Id, string.Join('\n', _gauges));
        if (!state.Equals(_drawn))
        {
            _drawn = state;
            var width = FitContent(free.Width / scale - 2 * SideMargin, theme, isLight);
            _bounds = width is { } dips ? PlaceIn(free, (int)Math.Ceiling((dips + 2 * SideMargin) * scale)) : null;
        }

        KeepInPlace();
    }

    /// <summary>Against the edge that stays put while apps open and close.</summary>
    private Rectangle PlaceIn(Rectangle gap, int width)
    {
        width = Math.Min(width, gap.Width);
        var left = _taskbar!.IsCentered ? gap.Left : gap.Right - width;
        return new Rectangle(left, gap.Top, width, gap.Height);
    }

    private void KeepInPlace()
    {
        if (_isClosed) return;
        if (_bounds is not { } bounds || TaskbarLocator.ShouldHide())
        {
            if (IsVisible) Hide();
            return;
        }

        WindowInterop.PlaceTopmost(_hwnd, bounds);
        if (!IsVisible)
        {
            Show();
            WindowInterop.PlaceTopmost(_hwnd, bounds);
        }
    }

    /// <summary>Shows the roomiest content that fits and returns its width, or null when nothing fits.</summary>
    private double? FitContent(double available, WidgetTheme theme, bool isLight)
    {
        foreach (var density in Densities)
        {
            var content = BuildContent(density, theme, isLight);
            Root.Child = content;
            content.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            if (content.DesiredSize.Width <= available) return content.DesiredSize.Width;
        }

        Root.Child = null;
        return null;
    }

    private StackPanel BuildContent(Density density, WidgetTheme theme, bool isLight)
    {
        // The theme's warning colors only suit the taskbar when both are light or both are dark
        var colors = theme.IsDark != isLight ? theme : WidgetThemes.GetById(isLight ? "frost" : "glass");
        var neutral = isLight ? MediaColor.FromRgb(0x1B, 0x1B, 0x1B) : MediaColor.FromRgb(0xF5, 0xF5, 0xF5);

        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        IEnumerable<PanelGauge> shown = density.OnlyMostUrgent && PanelGauge.MostUrgent(_gauges) is { } urgent ? [urgent] : _gauges;
        foreach (var gauge in shown)
        {
            var element = BuildGauge(gauge, density, colors, neutral);
            if (content.Children.Count > 0) element.Margin = new Thickness(density.Spacing, 0, 0, 0);
            content.Children.Add(element);
        }

        if (content.Children.Count == 0) content.Children.Add(Text("—", new SolidColorBrush(neutral)));
        return content;
    }

    private static FrameworkElement BuildGauge(PanelGauge gauge, Density density, WidgetTheme colors, MediaColor neutral)
    {
        var neutralBrush = new SolidColorBrush(neutral);
        var mutedBrush = new SolidColorBrush(neutral) { Opacity = 0.65 };
        var accentBrush = colors.CreateBrush(gauge.AccentHex);
        var dangerBrush = colors.CreateBrush(colors.DangerTextHex);
        var warningBrush = colors.CreateBrush(colors.WarningTextHex);

        (MediaBrush Text, MediaBrush Bar) BrushesFor(double? left) => left switch
        {
            null => (mutedBrush, colors.CreateBrush(colors.UnknownBarHex)),
            <= 15 => (dangerBrush, colors.CreateBrush(colors.DangerBarHex)),
            <= 35 => (warningBrush, colors.CreateBrush(colors.WarningBarHex)),
            _ => (neutralBrush, accentBrush)
        };
        var session = BrushesFor(gauge.SessionLeft);
        var weekly = BrushesFor(gauge.WeeklyLeft);

        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(density.UseDots
            ? new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = accentBrush,
                VerticalAlignment = VerticalAlignment.Center
            }
            : Text(gauge.ShortName, neutralBrush));

        line.Children.Add(Spaced(Text(FormatPercent(gauge.SessionShown), session.Text, FontWeights.SemiBold)));
        line.Children.Add(Spaced(Text("/", mutedBrush), 3));
        line.Children.Add(Spaced(Text(FormatPercent(gauge.WeeklyShown), weekly.Text, FontWeights.SemiBold), 3));
        if (gauge.SpeedText.Length > 0)
        {
            var speedBrush = gauge.Burn.Level switch
            {
                BurnLevel.WillRunOut => dangerBrush,
                BurnLevel.Close => warningBrush,
                _ => mutedBrush
            };
            line.Children.Add(Spaced(Text(gauge.SpeedText, speedBrush, FontWeights.SemiBold)));
        }

        var element = new StackPanel
        {
            Opacity = gauge.IsStale ? 0.55 : 1,
            Background = System.Windows.Media.Brushes.Transparent, // So the tooltip also opens between the letters
            ToolTip = gauge.Tooltip
        };
        ToolTipService.SetPlacement(element, PlacementMode.Top);
        element.Children.Add(line);
        element.Children.Add(BuildBar(gauge.SessionShown, session.Bar, density.BarWidth, neutral));
        element.Children.Add(BuildBar(gauge.WeeklyShown, weekly.Bar, density.BarWidth, neutral));
        return element;
    }

    private static Grid BuildBar(double? percent, MediaBrush fill, double width, MediaColor neutral)
    {
        var bar = new Grid
        {
            Width = width,
            Height = 4,
            Margin = new Thickness(0, 3, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        bar.Children.Add(new Border { Background = new SolidColorBrush(neutral) { Opacity = 0.2 }, CornerRadius = new CornerRadius(2) });
        if (percent is > 0 and { } filled)
        {
            bar.Children.Add(new Border
            {
                Width = Math.Max(2, width * Math.Min(filled, 100) / 100),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = fill,
                CornerRadius = new CornerRadius(2)
            });
        }
        return bar;
    }

    private static string FormatPercent(double? percent) => percent is { } known ? $"{known:0}%" : "—";

    private static TextBlock Text(string text, MediaBrush brush, FontWeight? weight = null) =>
        new() { Text = text, Foreground = brush, FontWeight = weight ?? FontWeights.Normal };

    private static TextBlock Spaced(TextBlock text, double gap = 5)
    {
        text.Margin = new Thickness(gap, 0, 0, 0);
        return text;
    }
}

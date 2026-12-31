using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using CliUsageWidget.Models;
using CliUsageWidget.Services.Sessions;
using Button = System.Windows.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Path = System.IO.Path;

namespace CliUsageWidget;

/// <summary>A CLI whose sessions can be listed. ExePath is null when its program was not found.</summary>
public sealed record SessionCli(string Id, string Name, string AccentHex, string? ExePath);

/// <summary>Lists saved sessions, newest first, each with a button that resumes it.</summary>
public partial class SessionsView : System.Windows.Controls.UserControl
{
    private const int PageSize = 30;
    private static readonly TimeSpan RelaunchDelay = TimeSpan.FromSeconds(2);

    private readonly SessionService _service;
    private readonly Action<SavedSession> _resume;
    private readonly Dictionary<Guid, Button> _resumeButtons = [];
    private readonly HashSet<Guid> _justLaunched = [];

    private IReadOnlyList<SessionCli> _clis = [];
    private WidgetTheme _theme = WidgetThemes.All[0];
    private string? _filterCliId;
    private int _count = PageSize;
    private int _latestLoad;
    private SessionPage? _page;

    /// <param name="service">Where the sessions come from.</param>
    /// <param name="resume">Opens a session in a terminal. Throws if that fails.</param>
    public SessionsView(SessionService service, Action<SavedSession> resume)
    {
        InitializeComponent();
        _service = service;
        _resume = resume;
        ShowMoreBtn.Style = PillStyle;
    }

    public event Action? StatusChanged;

    public string StatusText { get; private set; } = "";

    private static Style PillStyle =>
        (Style)System.Windows.Application.Current.Resources["SettingsOptionButton"];

    /// <summary>Redraws what is already loaded. Call <see cref="ReloadAsync"/> to read again.</summary>
    public void Configure(IReadOnlyList<SessionCli> clis, WidgetTheme theme)
    {
        _clis = clis;
        _theme = theme;
        if (clis.All(cli => cli.Id != _filterCliId)) _filterCliId = null;
        Draw();
    }

    public async Task ReloadAsync()
    {
        var load = ++_latestLoad;
        var cliIds = _clis.Select(cli => cli.Id).Where(id => _filterCliId is null || id == _filterCliId).ToList();
        var count = _count;

        var page = await Task.Run(() => _service.Load(cliIds, count));

        // A slow read must not replace the list of a filter chosen since.
        if (load != _latestLoad) return;
        _page = page;
        Draw();
    }

    private void Draw()
    {
        DrawFilters();

        // Hiding a CLI in Settings takes effect before the next read.
        var rows = (_page?.Sessions ?? [])
            .Select(session => (Session: session, Cli: _clis.FirstOrDefault(cli => cli.Id == session.CliId)))
            .Where(row => row.Cli is not null)
            .ToList();
        _resumeButtons.Clear();
        RowsHost.Children.Clear();
        foreach (var (session, cli) in rows) RowsHost.Children.Add(BuildRow(session, cli!));

        Scroller.MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 200, 120, 420);
        ShowMoreBtn.Visibility = _page?.HasMore == true ? Visibility.Visible : Visibility.Collapsed;

        SetText(MessageText,
            _page is null ? "Finding sessions…" : rows.Count == 0 ? "No saved sessions found." : null,
            _theme.SecondaryTextHex);

        var unreadable = _clis.Where(cli => _page?.UnreadableClis.Contains(cli.Id) == true).Select(cli => cli.Name).ToList();
        SetText(WarningText,
            unreadable.Count > 0 ? $"Couldn't read sessions from {string.Join(", ", unreadable)}." : null,
            _theme.MutedTextHex);

        StatusText = _page switch
        {
            null => "Finding sessions…",
            { HasMore: true } => $"{rows.Count} most recent",
            _ => rows.Count == 1 ? "1 session" : $"{rows.Count} sessions"
        };
        StatusChanged?.Invoke();
    }

    private void SetText(TextBlock block, string? text, string colorHex)
    {
        block.Text = text ?? "";
        block.Foreground = _theme.CreateBrush(colorHex);
        block.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DrawFilters()
    {
        FilterHost.Children.Clear();
        FilterHost.Visibility = _clis.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (_clis.Count < 2) return;

        AddFilter("All", null);
        foreach (var cli in _clis) AddFilter(cli.Name, cli.Id);
    }

    private void AddFilter(string name, string? cliId)
    {
        var pill = MainWindow.BuildOptionPill(_theme, name, _filterCliId == cliId, () =>
        {
            _filterCliId = cliId;
            _count = PageSize;
            Scroller.ScrollToTop();
            DrawFilters();
            _ = ReloadAsync();
        });
        pill.Margin = new Thickness(0, 0, 4, 4);
        FilterHost.Children.Add(pill);
    }

    private void ShowMoreBtn_Click(object sender, RoutedEventArgs e)
    {
        _count += PageSize;
        _ = ReloadAsync();
    }

    private Border BuildRow(SavedSession session, SessionCli cli)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < 3; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        void Place(UIElement element, int row, int column, int columnSpan = 1)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            Grid.SetColumnSpan(element, columnSpan);
            grid.Children.Add(element);
        }

        Place(new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = _theme.CreateBrush(cli.AccentHex),
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        }, 0, 0);

        var title = Line(session.Title, 12, _theme.PrimaryTextHex);
        title.FontWeight = FontWeights.SemiBold;
        Place(title, 0, 1);

        var age = Line(SessionText.Age(session.LastActive, DateTimeOffset.Now), 10.5, _theme.MutedTextHex);
        age.Margin = new Thickness(8, 0, 0, 0);
        Place(age, 0, 2);

        var secondLine = Line("", 11, _theme.SecondaryTextHex);
        SetText(secondLine, session.SecondLine, _theme.SecondaryTextHex);
        secondLine.Margin = new Thickness(0, 2, 0, 0);
        Place(secondLine, 1, 1, columnSpan: 2);

        Place(Line(FolderName(session.Folder), 10.5, _theme.MutedTextHex), 2, 1);
        Place(BuildResumeButton(session, cli, secondLine), 2, 2);

        return new Border
        {
            Child = grid,
            Background = _theme.CreateBrush(_theme.CardBackgroundHex),
            BorderBrush = _theme.CreateBrush(_theme.CardBorderHex),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 8, 7),
            Margin = new Thickness(0, 0, 0, 6),
            Opacity = session.FolderExists ? 1 : 0.55,
            ToolTip = BuildDetails(session)
        };
    }

    private Button BuildResumeButton(SavedSession session, SessionCli cli, TextBlock secondLine)
    {
        var problem =
            session.Folder is null ? "This session's folder was not saved, so it can't be resumed."
            : !session.FolderExists ? $"Folder not found: {session.Folder}"
            : cli.ExePath is null ? $"The {cli.Name} program was not found."
            : null;

        var button = new Button
        {
            Style = PillStyle,
            Content = "Resume",
            FontSize = 10.5,
            Padding = new Thickness(9, 2, 9, 2),
            Margin = new Thickness(8, 3, 0, 0),
            IsEnabled = problem is null && !_justLaunched.Contains(session.Id),
            ToolTip = problem ?? "Open this session in a terminal"
        };
        if (problem is not null) button.Opacity = 0.5;
        ToolTipService.SetShowOnDisabled(button, true);
        AutomationProperties.SetName(button, $"Resume {session.Title}");
        if (problem is not null) return button;

        _resumeButtons[session.Id] = button;
        button.Click += async (_, _) =>
        {
            // Guards against a double click opening two terminals, even if a reload redraws the row.
            _justLaunched.Add(session.Id);
            button.IsEnabled = false;
            try
            {
                _resume(session);
                SetText(secondLine, session.SecondLine, _theme.SecondaryTextHex);
                secondLine.ToolTip = null;
            }
            catch (Exception ex)
            {
                SetText(secondLine, $"Couldn't open the terminal: {ex.Message}", _theme.DangerTextHex);
                secondLine.ToolTip = ex.Message;
            }

            await Task.Delay(RelaunchDelay);
            _justLaunched.Remove(session.Id);
            if (_resumeButtons.TryGetValue(session.Id, out var current)) current.IsEnabled = true;
        };
        return button;
    }

    private static System.Windows.Controls.ToolTip BuildDetails(SavedSession session)
    {
        string?[] details =
            [session.Title, session.SecondLine, session.Folder, session.LastActive.LocalDateTime.ToString("g")];
        return new System.Windows.Controls.ToolTip
        {
            Content = new TextBlock
            {
                Text = string.Join("\n\n", details.Where(detail => detail is not null)),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 360
            }
        };
    }

    private TextBlock Line(string text, double fontSize, string colorHex) => new()
    {
        Text = text,
        FontSize = fontSize,
        Foreground = _theme.CreateBrush(colorHex),
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static string FolderName(string? folder)
    {
        if (folder is null) return "Unknown folder";
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        return name.Length > 0 ? name : folder;
    }
}

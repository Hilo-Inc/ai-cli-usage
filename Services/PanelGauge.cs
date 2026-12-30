using CliUsageWidget.Models;

namespace CliUsageWidget.Services;

/// <summary>What the taskbar panel shows for one CLI.</summary>
/// <param name="SessionLeft">Percent of the session left, or null when there is no data.</param>
/// <param name="WeeklyLeft">Percent of the week left in the pool with the least, or null when there is no data.</param>
public sealed record PanelGauge(
    string CliId,
    string ShortName,
    string AccentHex,
    double? SessionLeft,
    BurnReading Burn,
    double? WeeklyLeft,
    bool IsStale,
    string Tooltip,
    bool ShowUsed = false)
{
    /// <summary>From here down, the week counts when choosing the most urgent CLI.</summary>
    private const double LowWeek = 15.0;

    /// <summary>The session percentage as shown: left or used, as chosen in the settings.</summary>
    public double? SessionShown => ShowUsed ? 100 - SessionLeft : SessionLeft;

    public double? WeeklyShown => ShowUsed ? 100 - WeeklyLeft : WeeklyLeft;

    public string SpeedText => Burn.Level switch
    {
        BurnLevel.Calm => "›",
        BurnLevel.Close => "››",
        BurnLevel.WillRunOut => $"››› {FormatDuration(Burn.TimeToEmpty ?? TimeSpan.Zero)}",
        _ => string.Empty
    };

    public static PanelGauge From(CliUsageReport report, BurnRateTracker tracker, DateTimeOffset refreshStartedAt, DateTimeOffset now, bool showUsed = false)
    {
        var shortName = report.CliId switch
        {
            "claude" => "Claude",
            "codex" => "Codex",
            "agy" => "agy",
            _ => report.DisplayName
        };

        if (!report.IsSuccess)
        {
            return new PanelGauge(report.CliId, shortName, report.AccentHex, null, default, null, false,
                $"{report.DisplayName}: {report.ErrorMessage ?? "Unable to fetch usage"}");
        }

        var (pool, burn) = report.Groups
            .Where(g => g.FiveHour.IsKnown)
            .Select(g => (Pool: g, Burn: tracker.Evaluate(report.CliId, g, now)))
            .OrderBy(x => TimeUntilRunningOut(x.Burn))
            .ThenBy(x => x.Pool.FiveHour.RemainingPercent)
            .FirstOrDefault();
        var weekly = report.Groups.Where(g => g.Weekly.IsKnown).MinBy(g => g.Weekly.RemainingPercent)?.Weekly.RemainingPercent;

        return new PanelGauge(
            report.CliId,
            shortName,
            report.AccentHex,
            pool?.FiveHour.RemainingPercent,
            burn,
            weekly,
            report.UpdatedAt < refreshStartedAt,
            BuildTooltip(report, tracker, now, showUsed),
            showUsed);
    }

    /// <summary>The CLI closest to running out, for when only one fits.</summary>
    public static PanelGauge? MostUrgent(IReadOnlyList<PanelGauge> gauges) => gauges
        .OrderBy(g => TimeUntilRunningOut(g.Burn))
        .ThenBy(g => Math.Min(g.SessionLeft ?? double.MaxValue, g.WeeklyLeft is <= LowWeek and { } weekly ? weekly : double.MaxValue))
        .FirstOrDefault();

    private static TimeSpan TimeUntilRunningOut(BurnReading burn) =>
        burn is { Level: BurnLevel.WillRunOut, TimeToEmpty: { } timeToEmpty } ? timeToEmpty : TimeSpan.MaxValue;

    private static string BuildTooltip(CliUsageReport report, BurnRateTracker tracker, DateTimeOffset now, bool showUsed)
    {
        var lines = new List<string> { report.DisplayName };
        foreach (var group in report.Groups)
        {
            if (!string.IsNullOrWhiteSpace(group.GroupName))
            {
                lines.Add(string.Empty);
                lines.Add(group.GroupName);
            }

            lines.Add(Describe("Session", group.FiveHour, showUsed));
            var burn = tracker.Evaluate(report.CliId, group, now);
            if (burn is { Level: BurnLevel.WillRunOut, TimeToEmpty: { } timeToEmpty })
            {
                lines.Add($"Runs out in about {FormatDuration(timeToEmpty)} at this pace");
            }
            lines.Add(Describe("Weekly", group.Weekly, showUsed));
        }

        lines.Add(string.Empty);
        lines.Add($"Updated {report.UpdatedAt.ToLocalTime():h:mm tt}");
        return string.Join("\n", lines);
    }

    private static string Describe(string label, QuotaWindow window, bool showUsed) => window.IsKnown
        ? $"{label}: {(showUsed ? $"{window.UsedPercent:0.#}% used" : $"{window.RemainingPercent:0.#}% left")} · {window.FormatResetLocalTime()}"
        : $"{label}: no data";

    private static string FormatDuration(TimeSpan duration)
    {
        var total = Math.Max(1, (int)Math.Round(duration.TotalMinutes));
        var (hours, minutes) = (total / 60, total % 60);
        return hours == 0 ? $"{minutes}m" : minutes == 0 ? $"{hours}h" : $"{hours}h {minutes}m";
    }
}

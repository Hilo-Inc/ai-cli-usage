using CliUsageWidget.Models;

namespace CliUsageWidget.Services;

/// <summary>What the taskbar panel shows for one CLI.</summary>
/// <param name="SessionLeft">Percent of the session left, or null when there is no data.</param>
/// <param name="WeeklyWarning">Percent of the week left, set only when it is low enough to warn about.</param>
public sealed record PanelGauge(
    string CliId,
    string ShortName,
    string AccentHex,
    double? SessionLeft,
    BurnReading Burn,
    double? WeeklyWarning,
    bool IsStale,
    string Tooltip)
{
    private const double WeeklyWarningThreshold = 15.0;

    public string SpeedText => Burn.Level switch
    {
        BurnLevel.Calm => "›",
        BurnLevel.Close => "››",
        BurnLevel.WillRunOut => $"››› {FormatDuration(Burn.TimeToEmpty ?? TimeSpan.Zero)}",
        _ => string.Empty
    };

    public static PanelGauge From(CliUsageReport report, BurnRateTracker tracker, DateTimeOffset refreshStartedAt, DateTimeOffset now)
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

        var tightest = report.Groups.Where(g => g.FiveHour.IsKnown).MinBy(g => g.FiveHour.RemainingPercent);
        var weekly = report.Groups.Where(g => g.Weekly.IsKnown).MinBy(g => g.Weekly.RemainingPercent)?.Weekly.RemainingPercent;

        return new PanelGauge(
            report.CliId,
            shortName,
            report.AccentHex,
            tightest?.FiveHour.RemainingPercent,
            tightest is null ? default : tracker.Evaluate(report.CliId, tightest, now),
            weekly <= WeeklyWarningThreshold ? weekly : null,
            report.UpdatedAt < refreshStartedAt,
            BuildTooltip(report, tracker, now));
    }

    /// <summary>The CLI closest to running out, for when only one fits.</summary>
    public static PanelGauge? MostUrgent(IReadOnlyList<PanelGauge> gauges) => gauges
        .OrderBy(g => g.Burn.Level == BurnLevel.WillRunOut ? g.Burn.TimeToEmpty : TimeSpan.MaxValue)
        .ThenBy(g => Math.Min(g.SessionLeft ?? double.MaxValue, g.WeeklyWarning ?? double.MaxValue))
        .FirstOrDefault();

    private static string BuildTooltip(CliUsageReport report, BurnRateTracker tracker, DateTimeOffset now)
    {
        var lines = new List<string> { report.DisplayName };
        foreach (var group in report.Groups)
        {
            if (!string.IsNullOrWhiteSpace(group.GroupName))
            {
                lines.Add(string.Empty);
                lines.Add(group.GroupName);
            }

            lines.Add(Describe("Session", group.FiveHour));
            var burn = tracker.Evaluate(report.CliId, group, now);
            if (burn is { Level: BurnLevel.WillRunOut, TimeToEmpty: { } timeToEmpty })
            {
                lines.Add($"Runs out in about {FormatDuration(timeToEmpty)} at this pace");
            }
            lines.Add(Describe("Weekly", group.Weekly));
        }

        lines.Add(string.Empty);
        lines.Add($"Updated {report.UpdatedAt.ToLocalTime():h:mm tt}");
        return string.Join("\n", lines);
    }

    private static string Describe(string label, QuotaWindow window) => window.IsKnown
        ? $"{label}: {window.RemainingPercent:0.#}% left · {window.FormatResetLocalTime()}"
        : $"{label}: no data";

    private static string FormatDuration(TimeSpan duration)
    {
        var total = Math.Max(1, (int)Math.Round(duration.TotalMinutes));
        var (hours, minutes) = (total / 60, total % 60);
        return hours == 0 ? $"{minutes}m" : minutes == 0 ? $"{hours}h" : $"{hours}h {minutes}m";
    }
}

using CliUsageWidget.Models;

namespace CliUsageWidget.Services;

public enum BurnLevel
{
    /// <summary>Not being used, or not enough data to say.</summary>
    None,
    /// <summary>Lasts comfortably past the reset.</summary>
    Calm,
    /// <summary>Lasts until the reset, but not by much.</summary>
    Close,
    /// <summary>Runs out before the reset.</summary>
    WillRunOut
}

public readonly record struct BurnReading(BurnLevel Level, TimeSpan? TimeToEmpty);

/// <summary>Works out how fast each session quota is being used, from successive usage reports.</summary>
public sealed class BurnRateTracker
{
    private static readonly TimeSpan SessionLength = TimeSpan.FromHours(5);
    private static readonly TimeSpan RecentPeriod = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan MinimumSpan = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan NewSessionThreshold = TimeSpan.FromMinutes(10);
    private const double CloseRatio = 1.5;

    private readonly record struct Sample(DateTimeOffset At, double Used, DateTimeOffset? ResetsAt);

    private readonly Dictionary<(string CliId, string Pool), List<Sample>> _history = [];

    public void Record(CliUsageReport report)
    {
        if (!report.IsSuccess) return;

        foreach (var group in report.Groups)
        {
            var window = group.FiveHour;
            if (!window.IsKnown) continue;

            var key = Key(report.CliId, group);
            if (!_history.TryGetValue(key, out var samples))
            {
                _history[key] = samples = [];
            }

            var sample = new Sample(report.UpdatedAt, window.UsedPercent, window.ResetsAt);
            if (samples.Count > 0)
            {
                // Providers hand back their last good report, with its old timestamp, when a refresh fails
                if (sample.At <= samples[^1].At) continue;
                if (IsNewSession(samples[^1], sample)) samples.Clear();
            }

            samples.Add(sample);
            samples.RemoveAll(s => s.At < sample.At - RecentPeriod);
        }
    }

    public BurnReading Evaluate(string cliId, QuotaGroup group, DateTimeOffset now)
    {
        var window = group.FiveHour;
        if (!window.IsKnown || window.RemainingPercent <= 0) return default;
        if (window.ResetsAt is not { } resetsAt || resetsAt <= now) return default;

        var ratePerHour = RecentRate(Key(cliId, group), now) ?? SessionAverageRate(window, resetsAt, now);
        if (ratePerHour is not > 0) return default;

        // Compared as numbers first: at a tiny rate the time until empty is too long for a TimeSpan
        var hoursToEmpty = window.RemainingPercent / ratePerHour.Value;
        var ratio = hoursToEmpty / (resetsAt - now).TotalHours;
        if (ratio > CloseRatio) return new BurnReading(BurnLevel.Calm, null);

        return new BurnReading(ratio < 1 ? BurnLevel.WillRunOut : BurnLevel.Close, TimeSpan.FromHours(hoursToEmpty));
    }

    private double? RecentRate((string, string) key, DateTimeOffset now)
    {
        if (!_history.TryGetValue(key, out var samples)) return null;

        var recent = samples.Where(s => s.At >= now - RecentPeriod).ToList();
        if (recent.Count < 2) return null;

        var span = recent[^1].At - recent[0].At;
        return span >= MinimumSpan ? (recent[^1].Used - recent[0].Used) / span.TotalHours : null;
    }

    private static double? SessionAverageRate(QuotaWindow window, DateTimeOffset resetsAt, DateTimeOffset now)
    {
        var elapsed = now - (resetsAt - SessionLength);
        return elapsed >= MinimumSpan ? window.UsedPercent / elapsed.TotalHours : null;
    }

    private static bool IsNewSession(Sample previous, Sample next) =>
        next.Used < previous.Used
        || (previous.ResetsAt is { } before && next.ResetsAt is { } after && (after - before).Duration() > NewSessionThreshold);

    private static (string, string) Key(string cliId, QuotaGroup group) => (cliId, group.GroupName ?? string.Empty);
}

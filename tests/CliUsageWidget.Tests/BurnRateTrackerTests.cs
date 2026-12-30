using CliUsageWidget.Models;
using CliUsageWidget.Services;

namespace CliUsageWidget.Tests;

public class BurnRateTrackerTests
{
    private static readonly DateTimeOffset T = new(2026, 1, 5, 9, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset Min(double minutes) => T.AddMinutes(minutes);

    private static QuotaGroup Group(double used, DateTimeOffset? reset, string? name = null, bool known = true) => new()
    {
        GroupName = name,
        FiveHour = new QuotaWindow { Label = "5h Session", RemainingPercent = 100 - used, ResetsAt = reset, IsKnown = known }
    };

    private static CliUsageReport Report(DateTimeOffset at, params QuotaGroup[] groups) => new()
    {
        CliId = "claude",
        IsInstalled = true,
        IsSuccess = true,
        UpdatedAt = at,
        Groups = [.. groups]
    };

    private static CliUsageReport Report(DateTimeOffset at, double used, DateTimeOffset? reset) => Report(at, Group(used, reset));

    /// <summary>Records every report, then evaluates the last one's only pool.</summary>
    private static BurnReading Evaluate(DateTimeOffset now, params CliUsageReport[] reports)
    {
        var tracker = new BurnRateTracker();
        foreach (var r in reports) tracker.Record(r);
        return tracker.Evaluate("claude", reports[^1].Groups[0], now);
    }

    private static void AssertRunsOutIn(double minutes, BurnReading reading)
    {
        Assert.Equal(BurnLevel.WillRunOut, reading.Level);
        Assert.Equal(minutes, reading.TimeToEmpty!.Value.TotalMinutes, precision: 3);
    }

    [Fact]
    public void RecentReadings_Calm() =>
        Assert.Equal(BurnLevel.Calm, Evaluate(Min(20), Report(T, 10, Min(180)), Report(Min(20), 12, Min(180))).Level);

    [Fact]
    public void RecentReadings_Close() =>
        Assert.Equal(BurnLevel.Close, Evaluate(Min(20), Report(T, 40, Min(170)), Report(Min(20), 46, Min(170))).Level);

    [Fact]
    public void RecentReadings_WillRunOut() =>
        AssertRunsOutIn(40, Evaluate(Min(20), Report(T, 40, Min(180)), Report(Min(20), 60, Min(180))));

    [Fact]
    public void Idle_ShowsNothing() =>
        Assert.Equal(BurnLevel.None, Evaluate(Min(20), Report(T, 40, Min(180)), Report(Min(20), 40, Min(180))).Level);

    [Fact]
    public void AlmostIdle_IsCalm() =>
        Assert.Equal(BurnLevel.Calm, Evaluate(Min(20), Report(T, 40, Min(180)), Report(Min(20), 40 + 1e-9, Min(180))).Level);

    [Fact]
    public void OneReading_UsesSessionAverage() =>
        AssertRunsOutIn(60, Evaluate(T, Report(T, 50, Min(240))));

    [Fact]
    public void SessionUnderTenMinutes_None() =>
        Assert.Equal(BurnLevel.None, Evaluate(T, Report(T, 5, Min(295))).Level);

    [Fact]
    public void CachedReading_Ignored() =>
        AssertRunsOutIn(40, Evaluate(Min(30),
            Report(T, 40, Min(180)), Report(Min(20), 60, Min(180)), Report(Min(20), 60, Min(180))));

    [Fact]
    public void UsageDrop_ClearsHistory() =>
        Assert.Equal(BurnLevel.None, Evaluate(Min(20), Report(T, 90, Min(20)), Report(Min(20), 2, Min(320))).Level);

    [Fact]
    public void ResetJitter_KeepsHistory() =>
        AssertRunsOutIn(40, Evaluate(Min(20),
            Report(T, 40, Min(180)), Report(Min(20), 60, Min(180).AddSeconds(5))));

    [Fact]
    public void ResetPassed_None() =>
        Assert.Equal(BurnLevel.None, Evaluate(Min(30), Report(T, 40, Min(25)), Report(Min(20), 60, Min(25))).Level);

    [Fact]
    public void NoReset_None() =>
        Assert.Equal(BurnLevel.None, Evaluate(T, Report(T, 0, null)).Level);

    [Fact]
    public void Empty_None() =>
        Assert.Equal(BurnLevel.None, Evaluate(Min(20), Report(T, 90, Min(180)), Report(Min(20), 100, Min(180))).Level);

    [Fact]
    public void UnknownWindow_None() =>
        Assert.Equal(BurnLevel.None, Evaluate(T, Report(T, Group(50, Min(180), known: false))).Level);

    [Fact]
    public void PoolsAreTrackedSeparately()
    {
        var tracker = new BurnRateTracker();
        tracker.Record(Report(T, Group(10, Min(180), "Gemini"), Group(40, Min(180), "Claude & GPT")));
        var latest = Report(Min(20), Group(10, Min(180), "Gemini"), Group(60, Min(180), "Claude & GPT"));
        tracker.Record(latest);

        Assert.Equal(BurnLevel.None, tracker.Evaluate("claude", latest.Groups[0], Min(20)).Level);
        AssertRunsOutIn(40, tracker.Evaluate("claude", latest.Groups[1], Min(20)));
    }
}

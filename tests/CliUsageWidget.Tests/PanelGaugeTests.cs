using CliUsageWidget.Models;
using CliUsageWidget.Services;

namespace CliUsageWidget.Tests;

public class PanelGaugeTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 5, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Reset = Now.AddHours(3);

    private static QuotaWindow Left(double percent) =>
        new() { Label = "w", RemainingPercent = percent, ResetsAt = Reset };

    private static QuotaGroup Pool(double? session, double? weekly = 90, string? name = null) => new()
    {
        GroupName = name,
        FiveHour = session is { } s ? Left(s) : QuotaWindow.Unknown("5h Session"),
        Weekly = weekly is { } w ? Left(w) : QuotaWindow.Unknown("Weekly")
    };

    private static CliUsageReport Report(DateTimeOffset at, params QuotaGroup[] pools) => new()
    {
        CliId = "agy",
        DisplayName = "Antigravity",
        AccentHex = "#5B9BFF",
        IsInstalled = true,
        IsSuccess = true,
        UpdatedAt = at,
        Groups = [.. pools]
    };

    private static PanelGauge Gauge(params QuotaGroup[] pools) =>
        PanelGauge.From(Report(Now, pools), new BurnRateTracker(), Now, Now);

    private static PanelGauge Sample(string id, double? left, BurnReading burn = default, double? weekly = null) =>
        new(id, id, "#FFFFFF", left, burn, weekly, false, "");

    [Fact]
    public void PicksPoolWithLeastSessionLeft() => Assert.Equal(18, Gauge(Pool(80), Pool(18)).SessionLeft);

    [Fact]
    public void PicksPoolThatRunsOutBeforeItsReset()
    {
        // Lowest, but resets in 10 minutes. The others are 2 hours in: 60% used lasts 80 more minutes, 65% about 65
        var resetsSoon = new QuotaGroup
        {
            FiveHour = new() { Label = "w", RemainingPercent = 30, ResetsAt = Now.AddMinutes(10) },
            Weekly = Left(90)
        };
        var gauge = Gauge(resetsSoon, Pool(40), Pool(35));
        Assert.Equal(35, gauge.SessionLeft);
        Assert.Equal(BurnLevel.WillRunOut, gauge.Burn.Level);
    }

    [Fact]
    public void IgnoresUnknownPools() => Assert.Equal(80, Gauge(Pool(null), Pool(80)).SessionLeft);

    [Fact]
    public void NoKnownSession_IsNull() => Assert.Null(Gauge(Pool(null)).SessionLeft);

    [Fact]
    public void ShortName_MatchesCompactStrip() => Assert.Equal("agy", Gauge(Pool(80)).ShortName);

    [Fact]
    public void CustomLabel_ReplacesNameAndTooltipTitle()
    {
        var gauge = PanelGauge.From(Report(Now, Pool(80)), new BurnRateTracker(), Now, Now, label: "Home");
        Assert.Equal("Home", gauge.ShortName);
        Assert.StartsWith("Home\n", gauge.Tooltip);
    }

    [Fact]
    public void FailedReport_IsNullWithError()
    {
        var report = new CliUsageReport { CliId = "claude", DisplayName = "Claude Code", IsInstalled = true, ErrorMessage = "Token expired" };
        var gauge = PanelGauge.From(report, new BurnRateTracker(), Now, Now);
        Assert.Null(gauge.SessionLeft);
        Assert.Contains("Token expired", gauge.Tooltip);
    }

    [Fact]
    public void WeeklyLeft_IsLowestKnownWeek()
    {
        Assert.Equal(90, Gauge(Pool(80, 90)).WeeklyLeft);
        Assert.Null(Gauge(Pool(80, null)).WeeklyLeft);
        Assert.Equal(8, Gauge(Pool(20, 60), Pool(80, 8)).WeeklyLeft);
    }

    [Fact]
    public void Stale_WhenOlderThanRefresh()
    {
        var tracker = new BurnRateTracker();
        Assert.True(PanelGauge.From(Report(Now.AddMinutes(-3), Pool(80)), tracker, Now, Now).IsStale);
        Assert.False(PanelGauge.From(Report(Now.AddSeconds(1), Pool(80)), tracker, Now, Now).IsStale);
    }

    [Theory]
    [InlineData(BurnLevel.None, null, "")]
    [InlineData(BurnLevel.Calm, 600.0, "›")]
    [InlineData(BurnLevel.Close, 200.0, "››")]
    [InlineData(BurnLevel.WillRunOut, 40.0, "››› 40m")]
    [InlineData(BurnLevel.WillRunOut, 65.0, "››› 1h 5m")]
    [InlineData(BurnLevel.WillRunOut, 59.8, "››› 1h")]
    public void SpeedText_Formats(BurnLevel level, double? minutes, string expected) =>
        Assert.Equal(expected, Sample("x", 50, new BurnReading(level, minutes is { } m ? TimeSpan.FromMinutes(m) : null)).SpeedText);

    [Fact]
    public void Tooltip_ListsEveryPool()
    {
        // 80% used 2 hours into the session: 40% an hour, so the last 20% goes in 30 minutes
        var gauge = Gauge(Pool(95, 70, "Gemini"), Pool(20, 60, "Claude & GPT"));
        foreach (var expected in new[] { "Gemini", "95%", "70%", "Claude & GPT", "20%", "60%", Left(20).FormatResetLocalTime(), "Runs out in about 30m at this pace" })
        {
            Assert.Contains(expected, gauge.Tooltip);
        }
    }

    [Fact]
    public void ShowUsed_SwitchesEveryPercentage()
    {
        var gauge = PanelGauge.From(Report(Now, Pool(20, 8)), new BurnRateTracker(), Now, Now, showUsed: true);
        Assert.Equal(80, gauge.SessionShown);
        Assert.Equal(92, gauge.WeeklyShown);
        Assert.Contains("Session: 80% used", gauge.Tooltip);
        Assert.Contains("Weekly: 92% used", gauge.Tooltip);
        // Colors and urgency still go by what is left
        Assert.Equal(20, gauge.SessionLeft);
        Assert.Equal("››› 30m", gauge.SpeedText);
    }

    [Fact]
    public void ShowLeft_ShowsWhatIsLeft()
    {
        var gauge = Gauge(Pool(20, 8));
        Assert.Equal(20, gauge.SessionShown);
        Assert.Equal(8, gauge.WeeklyShown);
        Assert.Contains("Session: 20% left", gauge.Tooltip);
    }

    [Fact]
    public void ShowUsed_NoData_StaysUnknown() =>
        Assert.Null(PanelGauge.From(Report(Now, Pool(null)), new BurnRateTracker(), Now, Now, showUsed: true).SessionShown);

    [Fact]
    public void MostUrgent_PrefersRunningOutSoonest()
    {
        var low = Sample("low", 5);
        var soon = Sample("soon", 40, new BurnReading(BurnLevel.WillRunOut, TimeSpan.FromMinutes(30)));
        var later = Sample("later", 30, new BurnReading(BurnLevel.WillRunOut, TimeSpan.FromMinutes(60)));
        Assert.Same(soon, PanelGauge.MostUrgent([low, later, soon]));
    }

    [Fact]
    public void MostUrgent_FallsBackToLowestLimit()
    {
        var healthy = Sample("healthy", 50);
        var weekly = Sample("weekly", 90, weekly: 4);
        var unknown = Sample("unknown", null);
        Assert.Same(weekly, PanelGauge.MostUrgent([unknown, healthy, weekly]));
        Assert.Null(PanelGauge.MostUrgent([]));
    }

    [Fact]
    public void MostUrgent_IgnoresWeekThatIsNotLow()
    {
        var session = Sample("session", 50, weekly: 90);
        var weekly = Sample("weekly", 90, weekly: 30);
        Assert.Same(session, PanelGauge.MostUrgent([weekly, session]));
    }
}

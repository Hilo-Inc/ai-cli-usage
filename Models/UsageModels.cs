namespace CliUsageWidget.Models;

public sealed class QuotaWindow
{
    public string Label { get; init; } = string.Empty;
    public double RemainingPercent { get; init; }
    public double UsedPercent => Math.Clamp(100.0 - RemainingPercent, 0.0, 100.0);
    public DateTimeOffset? ResetsAt { get; init; }
    public bool IsKnown { get; init; } = true;

    public static QuotaWindow FromUsed(string label, double usedPercent, DateTimeOffset? resetsAt)
    {
        var effectiveUsed = usedPercent;
        if (resetsAt.HasValue && resetsAt.Value <= DateTimeOffset.UtcNow)
        {
            effectiveUsed = 0.0;
        }

        var clampedUsed = Math.Clamp(effectiveUsed, 0.0, 100.0);
        return new QuotaWindow
        {
            Label = label,
            RemainingPercent = Math.Clamp(100.0 - clampedUsed, 0.0, 100.0),
            ResetsAt = resetsAt,
            IsKnown = true
        };
    }

    public static QuotaWindow FromRemaining(string label, double remainingPercent, DateTimeOffset? resetsAt)
    {
        var effectiveRemaining = remainingPercent;
        if (resetsAt.HasValue && resetsAt.Value <= DateTimeOffset.UtcNow)
        {
            effectiveRemaining = 100.0;
        }

        return new QuotaWindow
        {
            Label = label,
            RemainingPercent = Math.Clamp(effectiveRemaining, 0.0, 100.0),
            ResetsAt = resetsAt,
            IsKnown = true
        };
    }

    public static QuotaWindow Unknown(string label) => new()
    {
        Label = label,
        RemainingPercent = 0,
        IsKnown = false
    };

    public string FormatResetCountdown()
    {
        if (!IsKnown) return "—";
        if (!ResetsAt.HasValue)
        {
            return RemainingPercent >= 99.5 ? "Full" : "—";
        }

        var delta = ResetsAt.Value - DateTimeOffset.UtcNow;
        if (delta <= TimeSpan.Zero)
        {
            return "Resets soon";
        }

        if (delta.TotalDays >= 1)
        {
            var days = (int)delta.TotalDays;
            var hours = delta.Hours;
            return hours > 0 ? $"{days}d {hours}h" : $"{days}d";
        }

        if (delta.TotalHours >= 1)
        {
            var hours = (int)delta.TotalHours;
            var minutes = delta.Minutes;
            return minutes > 0 ? $"{hours}h {minutes}m" : $"{hours}h";
        }

        var mins = Math.Max(1, (int)Math.Ceiling(delta.TotalMinutes));
        return $"{mins}m";
    }

    public string FormatResetLocalTime()
    {
        if (!ResetsAt.HasValue)
        {
            return RemainingPercent >= 99.5 ? "No active window (100% available)" : "Reset time unavailable";
        }

        var local = ResetsAt.Value.ToLocalTime();
        var today = DateTimeOffset.Now.Date;
        if (local.Date == today)
        {
            return $"Resets today at {local:h:mm tt}";
        }

        if (local.Date == today.AddDays(1))
        {
            return $"Resets tomorrow at {local:h:mm tt}";
        }

        return $"Resets {local:ddd, MMM d} at {local:h:mm tt}";
    }
}

public sealed class QuotaGroup
{
    public string? GroupName { get; init; }
    public QuotaWindow FiveHour { get; init; } = QuotaWindow.Unknown("5h Session");
    public QuotaWindow Weekly { get; init; } = QuotaWindow.Unknown("Weekly");
}

public sealed class CliUsageReport
{
    public string CliId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    /// <summary>The default name where space is short.</summary>
    public string ShortName => CliId switch
    {
        "claude" => "Claude",
        "codex" => "Codex",
        "agy" => "agy",
        _ => DisplayName
    };
    public string PlanBadge { get; init; } = string.Empty;
    public string AccentHex { get; init; } = "#4F8CFF";
    public bool IsInstalled { get; init; }
    public bool IsSuccess { get; init; }
    public string SourceLabel { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
    public string? ExtraTooltip { get; init; }
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;
    public List<QuotaGroup> Groups { get; init; } = [];
}

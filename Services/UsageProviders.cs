using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CliUsageWidget.Models;

namespace CliUsageWidget.Services;

public interface ICliUsageProvider
{
    string CliId { get; }
    string AccentHex { get; }
    bool IsInstalled();
    Task<CliUsageReport> FetchAsync(CancellationToken ct);
}

public sealed class ClaudeUsageProvider : ICliUsageProvider
{
    private readonly HttpClient _http;
    private CliUsageReport? _lastGood;
    private DateTimeOffset _backoffUntil = DateTimeOffset.MinValue;

    public string CliId => "claude";
    public string AccentHex => "#E08256";

    public ClaudeUsageProvider(HttpClient http)
    {
        _http = http;
    }

    private static string CredentialsPath =>
        Path.Combine(CliDetector.HomeDir, ".claude", ".credentials.json");

    public bool IsInstalled() =>
        CliDetector.FindClaudeExe() is not null || File.Exists(CredentialsPath);

    public async Task<CliUsageReport> FetchAsync(CancellationToken ct)
    {
        if (!IsInstalled())
        {
            return NotInstalledReport();
        }

        if (!File.Exists(CredentialsPath))
        {
            return ErrorReport("Not signed in", "Run `claude` to sign in");
        }

        string? accessToken;
        string planBadge;

        try
        {
            var raw = await File.ReadAllTextAsync(CredentialsPath, ct);
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("claudeAiOauth", out var oauth))
            {
                return ErrorReport("No OAuth", "Run `claude` to sign in");
            }

            accessToken = oauth.TryGetProperty("accessToken", out var tokEl) ? tokEl.GetString() : null;
            var subType = oauth.TryGetProperty("subscriptionType", out var st) ? st.GetString() : null;
            var tier = oauth.TryGetProperty("rateLimitTier", out var rt) ? rt.GetString() : null;
            planBadge = FormatClaudePlan(subType, tier);
        }
        catch (Exception ex)
        {
            return ErrorReport("Creds", $"Could not read Claude credentials: {ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return ErrorReport(planBadge, "Missing OAuth token — run `claude`");
        }

        if (DateTimeOffset.UtcNow < _backoffUntil && _lastGood is not null)
        {
            return CloneWithSource(_lastGood, "Cached (rate limit backoff)");
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/api/oauth/usage");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            req.Headers.Add("anthropic-beta", "oauth-2025-04-20");
            req.Headers.UserAgent.ParseAdd("claude-code/2.1");

            using var resp = await _http.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retryAfter = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(3);
                _backoffUntil = DateTimeOffset.UtcNow.Add(retryAfter);
                return _lastGood is not null
                    ? CloneWithSource(_lastGood, "Cached (rate limited)")
                    : ErrorReport(planBadge, "Rate limited — retrying shortly");
            }

            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return ErrorReport(planBadge, "Token expired — run `claude` to refresh");
            }

            resp.EnsureSuccessStatusCode();
            var body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            var fiveHour = ParseClaudeWindow(root, "five_hour", "session", "5h Session");
            var weekly = ParseClaudeWindow(root, "seven_day", "weekly_all", "Weekly");

            string? extraTooltip = null;
            if (root.TryGetProperty("limits", out var limits) && limits.ValueKind == JsonValueKind.Array)
            {
                var extraLines = new List<string>();
                foreach (var item in limits.EnumerateArray())
                {
                    if (item.TryGetProperty("kind", out var k) && k.GetString() == "weekly_scoped")
                    {
                        var modelName = item.TryGetProperty("scope", out var sc)
                            && sc.ValueKind == JsonValueKind.Object
                            && sc.TryGetProperty("model", out var m)
                            && m.ValueKind == JsonValueKind.Object
                            && m.TryGetProperty("display_name", out var dn)
                            ? dn.GetString()
                            : null;
                        var pct = ReadDouble(item, "percent_precise") ?? ReadDouble(item, "percent");
                        if (!string.IsNullOrWhiteSpace(modelName) && pct.HasValue)
                        {
                            extraLines.Add($"{modelName} weekly: {100 - pct.Value:0.#}% left ({pct.Value:0.#}% used)");
                        }
                    }
                }
                if (extraLines.Count > 0)
                {
                    extraTooltip = string.Join(Environment.NewLine, extraLines);
                }
            }

            var report = new CliUsageReport
            {
                CliId = CliId,
                DisplayName = "Claude Code",
                PlanBadge = planBadge,
                AccentHex = AccentHex,
                IsInstalled = true,
                IsSuccess = true,
                SourceLabel = "Live API",
                ExtraTooltip = extraTooltip,
                UpdatedAt = DateTimeOffset.Now,
                Groups =
                [
                    new QuotaGroup
                    {
                        FiveHour = fiveHour,
                        Weekly = weekly
                    }
                ]
            };

            _lastGood = report;
            return report;
        }
        catch (Exception ex)
        {
            if (_lastGood is not null)
            {
                return CloneWithSource(_lastGood, "Cached (offline)");
            }
            return ErrorReport(planBadge, $"API error: {ex.Message}");
        }
    }

    private static QuotaWindow ParseClaudeWindow(JsonElement root, string propName, string limitKind, string label)
    {
        if (root.TryGetProperty(propName, out var obj) && obj.ValueKind == JsonValueKind.Object)
        {
            var used = ReadDouble(obj, "utilization_precise") ?? ReadDouble(obj, "utilization");
            var resetsAt = ReadIsoDate(obj, "resets_at");
            if (used.HasValue)
            {
                return QuotaWindow.FromUsed(label, used.Value, resetsAt);
            }
        }

        if (root.TryGetProperty("limits", out var limits) && limits.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in limits.EnumerateArray())
            {
                if (item.TryGetProperty("kind", out var kind) && kind.GetString() == limitKind)
                {
                    var used = ReadDouble(item, "percent_precise") ?? ReadDouble(item, "percent");
                    var resetsAt = ReadIsoDate(item, "resets_at");
                    if (used.HasValue)
                    {
                        return QuotaWindow.FromUsed(label, used.Value, resetsAt);
                    }
                }
            }
        }

        return QuotaWindow.Unknown(label);
    }

    private static string FormatClaudePlan(string? subType, string? tier)
    {
        if (!string.IsNullOrWhiteSpace(tier))
        {
            if (tier.Contains("max_20x", StringComparison.OrdinalIgnoreCase)) return "Max 20x";
            if (tier.Contains("max_5x", StringComparison.OrdinalIgnoreCase)) return "Max 5x";
            if (tier.Contains("max", StringComparison.OrdinalIgnoreCase)) return "Max";
            if (tier.Contains("pro", StringComparison.OrdinalIgnoreCase)) return "Pro";
            if (tier.Contains("team", StringComparison.OrdinalIgnoreCase)) return "Team";
        }

        if (!string.IsNullOrWhiteSpace(subType))
        {
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(subType.ToLowerInvariant());
        }

        return "Claude";
    }

    private static CliUsageReport CloneWithSource(CliUsageReport r, string source) => new()
    {
        CliId = r.CliId,
        DisplayName = r.DisplayName,
        PlanBadge = r.PlanBadge,
        AccentHex = r.AccentHex,
        IsInstalled = r.IsInstalled,
        IsSuccess = r.IsSuccess,
        SourceLabel = source,
        ExtraTooltip = r.ExtraTooltip,
        UpdatedAt = r.UpdatedAt,
        Groups = r.Groups
    };

    private CliUsageReport NotInstalledReport() => new()
    {
        CliId = CliId,
        DisplayName = "Claude Code",
        AccentHex = AccentHex,
        IsInstalled = false
    };

    private CliUsageReport ErrorReport(string badge, string message) => new()
    {
        CliId = CliId,
        DisplayName = "Claude Code",
        PlanBadge = badge,
        AccentHex = AccentHex,
        IsInstalled = true,
        IsSuccess = false,
        ErrorMessage = message,
        UpdatedAt = DateTimeOffset.Now
    };

    internal static double? ReadDouble(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var val)) return null;
        if (val.ValueKind == JsonValueKind.Number && val.TryGetDouble(out var d)) return d;
        return null;
    }

    internal static DateTimeOffset? ReadIsoDate(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var val) || val.ValueKind != JsonValueKind.String) return null;
        var s = val.GetString();
        if (string.IsNullOrWhiteSpace(s)) return null;
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : null;
    }
}

public sealed class CodexUsageProvider : ICliUsageProvider
{
    private readonly HttpClient _http;
    private CliUsageReport? _lastGood;

    public string CliId => "codex";
    public string AccentHex => "#10B981";

    public CodexUsageProvider(HttpClient http)
    {
        _http = http;
    }

    private static string AuthPath => Path.Combine(CliDetector.HomeDir, ".codex", "auth.json");
    private static string SessionsDir => Path.Combine(CliDetector.HomeDir, ".codex", "sessions");

    public bool IsInstalled() =>
        CliDetector.FindCodexExe() is not null || File.Exists(AuthPath);

    public async Task<CliUsageReport> FetchAsync(CancellationToken ct)
    {
        if (!IsInstalled())
        {
            return new CliUsageReport
            {
                CliId = CliId,
                DisplayName = "Codex CLI",
                AccentHex = AccentHex,
                IsInstalled = false
            };
        }

        // 1) Try live ChatGPT WHAM usage endpoint using Codex OAuth credentials
        var liveReport = await TryFetchLiveAsync(ct);
        if (liveReport is not null)
        {
            _lastGood = liveReport;
            return liveReport;
        }

        // 2) Fall back to latest local session rollout JSONL rate_limits snapshot
        var localReport = TryReadLatestLocalSession();
        if (localReport is not null)
        {
            return localReport;
        }

        if (_lastGood is not null)
        {
            return new CliUsageReport
            {
                CliId = _lastGood.CliId,
                DisplayName = _lastGood.DisplayName,
                PlanBadge = _lastGood.PlanBadge,
                AccentHex = _lastGood.AccentHex,
                IsInstalled = true,
                IsSuccess = true,
                SourceLabel = "Cached",
                UpdatedAt = _lastGood.UpdatedAt,
                Groups = _lastGood.Groups
            };
        }

        return new CliUsageReport
        {
            CliId = CliId,
            DisplayName = "Codex CLI",
            PlanBadge = "Codex",
            AccentHex = AccentHex,
            IsInstalled = true,
            IsSuccess = false,
            ErrorMessage = File.Exists(AuthPath)
                ? "Could not reach Codex API — run `codex` to refresh"
                : "Not signed in — run `codex login`",
            UpdatedAt = DateTimeOffset.Now
        };
    }

    private async Task<CliUsageReport?> TryFetchLiveAsync(CancellationToken ct)
    {
        if (!File.Exists(AuthPath)) return null;

        try
        {
            var raw = await File.ReadAllTextAsync(AuthPath, ct);
            using var authDoc = JsonDocument.Parse(raw);
            if (!authDoc.RootElement.TryGetProperty("tokens", out var tokens)) return null;

            var accessToken = tokens.TryGetProperty("access_token", out var at) ? at.GetString() : null;
            var accountId = tokens.TryGetProperty("account_id", out var aid) ? aid.GetString() : null;
            if (string.IsNullOrWhiteSpace(accessToken)) return null;

            using var req = new HttpRequestMessage(HttpMethod.Get, "https://chatgpt.com/backend-api/wham/usage");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            if (!string.IsNullOrWhiteSpace(accountId))
            {
                req.Headers.Add("ChatGPT-Account-Id", accountId);
            }
            req.Headers.UserAgent.ParseAdd("codex-cli/0.179.0");

            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;

            var body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            var planType = root.TryGetProperty("plan_type", out var pt) ? pt.GetString() : null;
            var badge = FormatPlan(planType);

            if (!root.TryGetProperty("rate_limit", out var rl) || rl.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var primary = ParseWhamWindow(rl, "primary_window", "5h Session");
            var secondary = ParseWhamWindow(rl, "secondary_window", "Weekly");

            return new CliUsageReport
            {
                CliId = CliId,
                DisplayName = "Codex CLI",
                PlanBadge = badge,
                AccentHex = AccentHex,
                IsInstalled = true,
                IsSuccess = true,
                SourceLabel = "Live API",
                UpdatedAt = DateTimeOffset.Now,
                Groups =
                [
                    new QuotaGroup
                    {
                        FiveHour = primary,
                        Weekly = secondary
                    }
                ]
            };
        }
        catch
        {
            return null;
        }
    }

    private static QuotaWindow ParseWhamWindow(JsonElement rl, string propName, string label)
    {
        if (!rl.TryGetProperty(propName, out var win) || win.ValueKind != JsonValueKind.Object)
        {
            return QuotaWindow.Unknown(label);
        }

        var used = ClaudeUsageProvider.ReadDouble(win, "used_percent");
        DateTimeOffset? resetAt = null;
        if (win.TryGetProperty("reset_at", out var ra) && ra.ValueKind == JsonValueKind.Number && ra.TryGetInt64(out var unixSec) && unixSec > 0)
        {
            resetAt = DateTimeOffset.FromUnixTimeSeconds(unixSec);
        }
        else if (win.TryGetProperty("reset_after_seconds", out var ras) && ras.ValueKind == JsonValueKind.Number && ras.TryGetInt64(out var afterSec) && afterSec > 0)
        {
            resetAt = DateTimeOffset.UtcNow.AddSeconds(afterSec);
        }

        // If 0% used and reset_after_seconds equals the full window, there's no active countdown yet
        if (used is 0 && win.TryGetProperty("limit_window_seconds", out var lws) &&
            win.TryGetProperty("reset_after_seconds", out var ras2) &&
            lws.ValueKind == JsonValueKind.Number && ras2.ValueKind == JsonValueKind.Number &&
            Math.Abs(lws.GetInt64() - ras2.GetInt64()) <= 5)
        {
            resetAt = null;
        }

        return used.HasValue
            ? QuotaWindow.FromUsed(label, used.Value, resetAt)
            : QuotaWindow.Unknown(label);
    }

    private CliUsageReport? TryReadLatestLocalSession()
    {
        if (!Directory.Exists(SessionsDir)) return null;

        try
        {
            var files = Directory.EnumerateFiles(SessionsDir, "*.jsonl", SearchOption.AllDirectories)
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(5);

            foreach (var file in files)
            {
                using var fs = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs, Encoding.UTF8);

                string? lastRateLimitLine = null;
                string? line;
                while ((line = sr.ReadLine()) is not null)
                {
                    if (line.Contains("\"rate_limits\"", StringComparison.Ordinal))
                    {
                        lastRateLimitLine = line;
                    }
                }

                if (lastRateLimitLine is null) continue;

                using var doc = JsonDocument.Parse(lastRateLimitLine);
                if (!doc.RootElement.TryGetProperty("payload", out var payload)) continue;
                if (!payload.TryGetProperty("rate_limits", out var rl) || rl.ValueKind != JsonValueKind.Object) continue;

                var planType = rl.TryGetProperty("plan_type", out var pt) ? pt.GetString() : null;
                var primary = ParseLocalWindow(rl, "primary", "5h Session");
                var secondary = ParseLocalWindow(rl, "secondary", "Weekly");

                return new CliUsageReport
                {
                    CliId = CliId,
                    DisplayName = "Codex CLI",
                    PlanBadge = FormatPlan(planType),
                    AccentHex = AccentHex,
                    IsInstalled = true,
                    IsSuccess = true,
                    SourceLabel = "Local session log",
                    UpdatedAt = new DateTimeOffset(file.LastWriteTime),
                    Groups =
                    [
                        new QuotaGroup
                        {
                            FiveHour = primary,
                            Weekly = secondary
                        }
                    ]
                };
            }
        }
        catch
        {
            // Ignore local log parse failures
        }

        return null;
    }

    private static QuotaWindow ParseLocalWindow(JsonElement rl, string propName, string label)
    {
        if (!rl.TryGetProperty(propName, out var win) || win.ValueKind != JsonValueKind.Object)
        {
            return QuotaWindow.Unknown(label);
        }

        var used = ClaudeUsageProvider.ReadDouble(win, "used_percent");
        DateTimeOffset? resetAt = null;
        if (win.TryGetProperty("resets_at", out var ra) && ra.ValueKind == JsonValueKind.Number && ra.TryGetInt64(out var unixSec) && unixSec > 0)
        {
            resetAt = DateTimeOffset.FromUnixTimeSeconds(unixSec);
        }

        return used.HasValue
            ? QuotaWindow.FromUsed(label, used.Value, resetAt)
            : QuotaWindow.Unknown(label);
    }

    private static string FormatPlan(string? plan) => string.IsNullOrWhiteSpace(plan)
        ? "Codex"
        : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(plan.ToLowerInvariant());
}

public sealed class AgyUsageProvider : ICliUsageProvider
{
    private CliUsageReport? _lastGood;

    public string CliId => "agy";
    public string AccentHex => "#5B9BFF";

    public bool IsInstalled() => CliDetector.FindAgyExe() is not null;

    public async Task<CliUsageReport> FetchAsync(CancellationToken ct)
    {
        var exePath = CliDetector.FindAgyExe();
        if (exePath is null)
        {
            return new CliUsageReport
            {
                CliId = CliId,
                DisplayName = "Antigravity",
                AccentHex = AccentHex,
                IsInstalled = false
            };
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "usage --json",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return ErrorReport("Failed to launch `agy usage`");
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);

            await proc.WaitForExitAsync(timeoutCts.Token);
            var stdout = await stdoutTask;
            var stderr = await stderrTask;

            if (proc.ExitCode != 0 && string.IsNullOrWhiteSpace(stdout))
            {
                var errMsg = string.IsNullOrWhiteSpace(stderr) ? $"Exit code {proc.ExitCode}" : stderr.Trim();
                return _lastGood is not null ? _lastGood : ErrorReport(errMsg);
            }

            using var doc = JsonDocument.Parse(stdout);
            var root = doc.RootElement;
            var groups = new List<QuotaGroup>();

            if (root.TryGetProperty("command", out var cmd) &&
                cmd.TryGetProperty("data", out var data) &&
                data.TryGetProperty("groups", out var groupsEl) &&
                groupsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var g in groupsEl.EnumerateArray())
                {
                    var rawName = g.TryGetProperty("name", out var n) ? n.GetString() ?? "Models" : "Models";
                    var shortName = rawName
                        .Replace("Claude and GPT models", "Claude & GPT", StringComparison.OrdinalIgnoreCase)
                        .Replace("Gemini Models", "Gemini", StringComparison.OrdinalIgnoreCase);

                    QuotaWindow? fiveHour = null;
                    QuotaWindow? weekly = null;

                    if (g.TryGetProperty("buckets", out var buckets) && buckets.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var b in buckets.EnumerateArray())
                        {
                            var win = b.TryGetProperty("window", out var w) ? w.GetString() : null;
                            var remFrac = ClaudeUsageProvider.ReadDouble(b, "remaining_fraction");
                            var resetTime = ClaudeUsageProvider.ReadIsoDate(b, "reset_time");

                            if (remFrac.HasValue)
                            {
                                var pct = remFrac.Value * 100.0;
                                if (string.Equals(win, "5h", StringComparison.OrdinalIgnoreCase))
                                {
                                    fiveHour = QuotaWindow.FromRemaining("5h Session", pct, resetTime);
                                }
                                else if (string.Equals(win, "weekly", StringComparison.OrdinalIgnoreCase))
                                {
                                    weekly = QuotaWindow.FromRemaining("Weekly", pct, resetTime);
                                }
                            }
                        }
                    }

                    groups.Add(new QuotaGroup
                    {
                        GroupName = shortName,
                        FiveHour = fiveHour ?? QuotaWindow.Unknown("5h Session"),
                        Weekly = weekly ?? QuotaWindow.Unknown("Weekly")
                    });
                }
            }

            if (groups.Count == 0)
            {
                return ErrorReport("No quota groups returned by `agy usage`");
            }

            var report = new CliUsageReport
            {
                CliId = CliId,
                DisplayName = "Antigravity",
                PlanBadge = "agy",
                AccentHex = AccentHex,
                IsInstalled = true,
                IsSuccess = true,
                SourceLabel = "agy usage",
                UpdatedAt = DateTimeOffset.Now,
                Groups = groups
            };

            _lastGood = report;
            return report;
        }
        catch (Exception ex)
        {
            if (_lastGood is not null)
            {
                return _lastGood;
            }
            return ErrorReport($"Error: {ex.Message}");
        }
    }

    private CliUsageReport ErrorReport(string message) => new()
    {
        CliId = CliId,
        DisplayName = "Antigravity",
        PlanBadge = "agy",
        AccentHex = AccentHex,
        IsInstalled = true,
        IsSuccess = false,
        ErrorMessage = message,
        UpdatedAt = DateTimeOffset.Now
    };
}

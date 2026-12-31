using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace CliUsageWidget.Services;

public enum WidgetPinMode
{
    Float,
    TopMost,
    Desktop
}

public sealed class WidgetSettings
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public WidgetPinMode PinMode { get; set; } = WidgetPinMode.Float;
    public bool ShowUsedInsteadOfRemaining { get; set; }
    public bool IsCollapsed { get; set; }
    public bool ShowTaskbarPanel { get; set; }
    public int RefreshIntervalSeconds { get; set; } = 180;
    public string ThemeId { get; set; } = Models.WidgetThemes.DefaultThemeId;
    /// <summary>A TerminalChoice name. Null, or a name this platform does not know, means the default.</summary>
    public string? Terminal { get; set; }
    public Dictionary<string, string> CliLabels { get => _cliLabels; set => _cliLabels = value ?? []; }
    public List<string> HiddenClis { get => _hiddenClis; set => _hiddenClis = value ?? []; }

    private Dictionary<string, string> _cliLabels = [];
    private List<string> _hiddenClis = [];

    /// <summary>The user's own name for a CLI, or null to use the default.</summary>
    public string? LabelFor(string cliId) => CliLabels.GetValueOrDefault(cliId);

    public void SetLabel(string cliId, string label)
    {
        if (string.IsNullOrWhiteSpace(label)) CliLabels.Remove(cliId);
        else CliLabels[cliId] = label.Trim();
    }

    public bool IsVisible(string cliId) => !HiddenClis.Contains(cliId);

    public void SetVisible(string cliId, bool visible)
    {
        HiddenClis.Remove(cliId);
        if (!visible) HiddenClis.Add(cliId);
    }
}

public static class SettingsService
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "CliUsageWidget";

    public static string SettingsDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CliUsageWidget");

    public static string SettingsFilePath => Path.Combine(SettingsDirectory, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static WidgetSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var parsed = JsonSerializer.Deserialize<WidgetSettings>(json);
                if (parsed is not null)
                {
                    if (parsed.RefreshIntervalSeconds < 30)
                    {
                        parsed.RefreshIntervalSeconds = 180;
                    }
                    return parsed;
                }
            }
        }
        catch
        {
            // Fall back to defaults on corrupt file
        }

        return new WidgetSettings();
    }

    public static void Save(WidgetSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch
        {
            // Non-fatal
        }
    }

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            var value = key?.GetValue(RunValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public static void SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunRegistryPath);

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(RunValueName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry errors
        }
    }
}

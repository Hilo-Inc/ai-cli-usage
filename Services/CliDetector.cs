using System.IO;

namespace CliUsageWidget.Services;

public static class CliDetector
{
    public static string? FindExecutable(string commandName, params string[] fallbackPaths)
    {
        foreach (var path in fallbackPaths)
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                return path;
            }
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        var extensions = new[] { ".exe", ".cmd", ".bat", "" };
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = dir.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(trimmed)) continue;

            foreach (var ext in extensions)
            {
                var fileName = commandName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)
                    ? commandName
                    : commandName + ext;

                try
                {
                    var candidate = Path.Combine(trimmed, fileName);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch
                {
                    // Ignore malformed PATH entries
                }
            }
        }

        return null;
    }

    public static string HomeDir => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string? FindClaudeExe() => FindExecutable(
        "claude",
        Path.Combine(HomeDir, ".local", "bin", "claude.exe"));

    public static string? FindCodexExe() => FindExecutable(
        "codex",
        Path.Combine(LocalAppData, "Programs", "OpenAI", "Codex", "bin", "codex.exe"));

    public static string? FindAgyExe() => FindExecutable(
        "agy",
        Path.Combine(LocalAppData, "agy", "bin", "agy.exe"));
}

using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using CliUsageWidget.Services.Sessions;

namespace CliUsageWidget.Services;

/// <summary>Saved by name in settings.json, so renaming one loses the user's choice.</summary>
public enum TerminalChoice { Default, WindowsTerminal, PowerShell, CommandPrompt }

/// <summary>Full paths, so a file in a session's folder can never run in place of a terminal.</summary>
public sealed record TerminalPaths(string Cmd, string PowerShell, string? WindowsTerminal)
{
    public static TerminalPaths Find()
    {
        var system = Environment.SystemDirectory;
        return new TerminalPaths(
            Path.Combine(system, "cmd.exe"),
            CliDetector.FindExecutable("pwsh.exe")
                ?? Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe"),
            CliDetector.FindExecutable("wt.exe",
                Path.Combine(CliDetector.LocalAppData, "Microsoft", "WindowsApps", "wt.exe")));
    }
}

/// <summary>Builds the command that resumes a session. Starting it is up to the caller.</summary>
public static class TerminalLauncher
{
    public static string? FindCli(string cliId) => cliId switch
    {
        "claude" => CliDetector.FindClaudeExe(),
        "codex" => CliDetector.FindCodexExe(),
        "agy" => CliDetector.FindAgyExe(),
        _ => null
    };

    public static IReadOnlyList<TerminalChoice> Available(TerminalPaths paths) =>
        Enum.GetValues<TerminalChoice>()
            .Where(choice => choice != TerminalChoice.WindowsTerminal || paths.WindowsTerminal != null)
            .ToList();

    /// <summary>Default for anything unknown, such as a macOS terminal or one that was uninstalled.</summary>
    public static TerminalChoice Resolve(string? saved, TerminalPaths paths) =>
        Available(paths).FirstOrDefault(choice => choice.ToString() == saved);

    public static ProcessStartInfo Build(
        SavedSession session, string cliPath, TerminalChoice terminal, TerminalPaths paths)
    {
        var folder = session.Folder ?? throw new ArgumentException("The session has no folder.", nameof(session));
        string[] arguments = session.CliId switch
        {
            "claude" => ["--resume", $"{session.Id:D}"],
            "codex" => ["resume", $"{session.Id:D}"],
            "agy" => ["--conversation", $"{session.Id:D}"],
            _ => throw new ArgumentException($"Unknown CLI: {session.CliId}", nameof(session))
        };
        // cmd needs the outer quotes, and its own quoting rules rule out ArgumentList.
        var cmdCommand = $"\"\"{cliPath}\" {string.Join(' ', arguments)}\"";
        var isScript = Path.GetExtension(cliPath).ToLowerInvariant() is ".cmd" or ".bat";

        var start = terminal switch
        {
            TerminalChoice.WindowsTerminal => new ProcessStartInfo(
                paths.WindowsTerminal ?? throw new ArgumentException("Windows Terminal was not found.", nameof(paths)),
                ["-d", EscapeForWt(folder),
                 // Without call, cmd drops the quotes around a path containing & or parentheses.
                 .. isScript ? new[] { paths.Cmd, "/c", "call" } : [],
                 EscapeForWt(cliPath), .. arguments]),
            TerminalChoice.PowerShell => new ProcessStartInfo(
                paths.PowerShell,
                ["-NoExit", "-Command", $"& '{EscapeForPowerShell(cliPath)}' {string.Join(' ', arguments)}"]),
            TerminalChoice.CommandPrompt => new ProcessStartInfo(paths.Cmd, $"/s /k {cmdCommand}"),
            _ when isScript => new ProcessStartInfo(paths.Cmd, $"/s /c {cmdCommand}"),
            _ => new ProcessStartInfo(cliPath, arguments)
        };
        start.WorkingDirectory = folder;
        start.UseShellExecute = false;
        return start;
    }

    /// <summary>Windows Terminal treats ; as a command separator, even inside quotes.</summary>
    private static string EscapeForWt(string text) => text.Replace(";", @"\;");

    /// <summary>PowerShell also ends a quoted string at a curly quote.</summary>
    private static string EscapeForPowerShell(string text) => Regex.Replace(text, "['\u2018-\u201B]", "$0$0");
}

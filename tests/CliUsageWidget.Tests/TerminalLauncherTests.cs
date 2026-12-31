using System.IO;
using CliUsageWidget.Services;
using CliUsageWidget.Services.Sessions;

namespace CliUsageWidget.Tests;

public class TerminalLauncherTests
{
    private static readonly Guid Id = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly TerminalPaths Paths = new(@"C:\sys\cmd.exe", @"C:\ps\pwsh.exe", @"C:\apps\wt.exe");

    private static SavedSession Session(string cliId = "claude", string folder = @"C:\dev\app") =>
        new(cliId, Id, "title", null, folder, DateTimeOffset.UnixEpoch);

    public static TheoryData<string, string> ClisWithArguments => new()
    {
        { "claude", $"--resume {Id}" },
        { "codex", $"resume {Id}" },
        { "agy", $"--conversation {Id}" }
    };

    [Theory, MemberData(nameof(ClisWithArguments))]
    public void Default_RunsExeDirectly(string cliId, string arguments)
    {
        var start = TerminalLauncher.Build(Session(cliId), @"C:\bin\cli.exe", TerminalChoice.Default, Paths);

        Assert.Equal(@"C:\bin\cli.exe", start.FileName);
        Assert.Equal(arguments.Split(' '), start.ArgumentList);
        Assert.Equal(@"C:\dev\app", start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
    }

    [Theory]
    [InlineData(@"C:\my bin\cli.cmd")]
    [InlineData(@"C:\my bin\cli.BAT")]
    public void Default_RunsScriptThroughCmd(string cli)
    {
        var start = TerminalLauncher.Build(Session(), cli, TerminalChoice.Default, Paths);

        Assert.Equal(Paths.Cmd, start.FileName);
        Assert.Equal($"/s /c \"\"{cli}\" --resume {Id}\"", start.Arguments);
        Assert.Equal(@"C:\dev\app", start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
    }

    [Theory, MemberData(nameof(ClisWithArguments))]
    public void WindowsTerminal_OpensFolder(string cliId, string arguments)
    {
        var start = TerminalLauncher.Build(Session(cliId), @"C:\bin\cli.exe", TerminalChoice.WindowsTerminal, Paths);

        Assert.Equal(Paths.WindowsTerminal, start.FileName);
        Assert.Equal(["-d", @"C:\dev\app", @"C:\bin\cli.exe", .. arguments.Split(' ')], start.ArgumentList);
        Assert.Equal(@"C:\dev\app", start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
    }

    [Fact]
    public void WindowsTerminal_RunsScriptThroughCmd()
    {
        var start = TerminalLauncher.Build(Session(), @"C:\bin\cli.cmd", TerminalChoice.WindowsTerminal, Paths);

        Assert.Equal(["-d", @"C:\dev\app", Paths.Cmd, "/c", "call", @"C:\bin\cli.cmd", "--resume", $"{Id}"], start.ArgumentList);
    }

    [Theory, MemberData(nameof(ClisWithArguments))]
    public void PowerShell_StaysOpen(string cliId, string arguments)
    {
        foreach (var cli in new[] { @"C:\my bin\cli.exe", @"C:\my bin\cli.cmd" })
        {
            var start = TerminalLauncher.Build(Session(cliId), cli, TerminalChoice.PowerShell, Paths);

            Assert.Equal(Paths.PowerShell, start.FileName);
            Assert.Equal(["-NoExit", "-Command", $"& '{cli}' {arguments}"], start.ArgumentList);
            Assert.Equal(@"C:\dev\app", start.WorkingDirectory);
            Assert.False(start.UseShellExecute);
        }
    }

    [Theory, MemberData(nameof(ClisWithArguments))]
    public void CommandPrompt_StaysOpen(string cliId, string arguments)
    {
        foreach (var cli in new[] { @"C:\my bin\cli.exe", @"C:\my bin\cli.cmd" })
        {
            var start = TerminalLauncher.Build(Session(cliId), cli, TerminalChoice.CommandPrompt, Paths);

            Assert.Equal(Paths.Cmd, start.FileName);
            Assert.Equal($"/s /k \"\"{cli}\" {arguments}\"", start.Arguments);
            Assert.Equal(@"C:\dev\app", start.WorkingDirectory);
            Assert.False(start.UseShellExecute);
        }
    }

    [Theory]
    [InlineData(TerminalChoice.Default)]
    [InlineData(TerminalChoice.WindowsTerminal)]
    [InlineData(TerminalChoice.PowerShell)]
    [InlineData(TerminalChoice.CommandPrompt)]
    public void AwkwardFolder_IsNeverShellText(TerminalChoice terminal)
    {
        const string folder = @"C:\R&D; Bob's app";

        var start = TerminalLauncher.Build(Session(folder: folder), @"C:\bin\cli.exe", terminal, Paths);

        Assert.Equal(folder, start.WorkingDirectory);
        var arguments = start.ArgumentList.Append(start.Arguments).Where(a => a.Contains("R&D"));
        Assert.Equal(terminal == TerminalChoice.WindowsTerminal ? [@"C:\R&D\; Bob's app"] : [], arguments);
    }

    [Fact]
    public void SemicolonInCliPath_IsEscapedForWindowsTerminal()
    {
        var start = TerminalLauncher.Build(Session(), @"C:\a;b\cli.exe", TerminalChoice.WindowsTerminal, Paths);

        Assert.Equal(@"C:\a\;b\cli.exe", start.ArgumentList[2]);
    }

    [Theory]
    [InlineData(@"C:\Bob's\claude.exe", @"C:\Bob''s\claude.exe")]
    [InlineData("C:\\Bob\u2019s\\claude.exe", "C:\\Bob\u2019\u2019s\\claude.exe")]
    public void QuoteInCliPath_IsDoubledForPowerShell(string cli, string quoted)
    {
        var start = TerminalLauncher.Build(Session(), cli, TerminalChoice.PowerShell, Paths);

        Assert.Equal($"& '{quoted}' --resume {Id}", start.ArgumentList[2]);
    }

    [Fact]
    public void DefaultTerminal_RunsCmdShim()
    {
        var root = Directory.CreateTempSubdirectory("launch-");
        try
        {
            var folder = root.CreateSubdirectory("a & b;c's").FullName;
            var cli = Path.Combine(folder, "fake cli.cmd");
            File.WriteAllText(cli, "@>out.txt echo %*");

            var start = TerminalLauncher.Build(Session(folder: folder), cli, TerminalChoice.Default, TerminalPaths.Find());
            start.CreateNoWindow = true;
            using var process = System.Diagnostics.Process.Start(start)!;
            Assert.True(process.WaitForExit(10_000));

            Assert.Equal($"--resume {Id}", File.ReadAllText(Path.Combine(folder, "out.txt")).Trim());
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(null, TerminalChoice.Default)]
    [InlineData("", TerminalChoice.Default)]
    [InlineData("iTerm", TerminalChoice.Default)]
    [InlineData("7", TerminalChoice.Default)]
    [InlineData("2", TerminalChoice.Default)]
    [InlineData("PowerShell", TerminalChoice.PowerShell)]
    [InlineData("WindowsTerminal", TerminalChoice.WindowsTerminal)]
    public void Resolve_FallsBackToDefault(string? saved, TerminalChoice expected) =>
        Assert.Equal(expected, TerminalLauncher.Resolve(saved, Paths));

    [Fact]
    public void WindowsTerminalNotInstalled_IsNotOffered()
    {
        var paths = Paths with { WindowsTerminal = null };

        Assert.Equal(TerminalChoice.Default, TerminalLauncher.Resolve("WindowsTerminal", paths));
        Assert.Equal([TerminalChoice.Default, TerminalChoice.PowerShell, TerminalChoice.CommandPrompt],
            TerminalLauncher.Available(paths));
        Assert.Equal(4, TerminalLauncher.Available(Paths).Count);
    }

    [Fact]
    public void Find_ReturnsFullPathsThatExist()
    {
        var paths = TerminalPaths.Find();

        Assert.All([paths.Cmd, paths.PowerShell], path =>
        {
            Assert.True(Path.IsPathFullyQualified(path));
            Assert.True(File.Exists(path));
        });
    }

    [Fact]
    public void UnknownCli_IsNotFound() => Assert.Null(TerminalLauncher.FindCli("other"));
}

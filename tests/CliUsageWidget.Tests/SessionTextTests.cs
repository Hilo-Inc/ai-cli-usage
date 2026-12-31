using CliUsageWidget.Services.Sessions;

namespace CliUsageWidget.Tests;

public class SessionTextTests
{
    [Theory]
    [InlineData("  a\r\n\t b  ", "a b")]
    [InlineData(null, "")]
    public void Clean_CollapsesWhitespace(string? text, string expected) =>
        Assert.Equal(expected, SessionText.Clean(text));

    [Theory]
    [InlineData(" Fix\nlogin ", "x", "Fix login")]
    [InlineData("  ", "\n one two three four five six seven", "one two three four five six…")]
    [InlineData(null, "one two\nmore", "one two…")]
    [InlineData(null, "one two\n", "one two")]
    [InlineData(null, " \n ", "Untitled")]
    [InlineData(null, null, "Untitled")]
    public void Title_PrefersSavedThenOpeningWords(string? saved, string? prompt, string expected) =>
        Assert.Equal(expected, SessionText.Title(saved, prompt));

    [Fact]
    public void Request_BlankIsNull() => Assert.Null(SessionText.Request(" \n "));

    [Fact]
    public void Request_IsCappedAt500() =>
        Assert.Equal(new string('a', 500) + "…", SessionText.Request(new string('a', 600)));

    [Fact]
    public void Request_NeverSplitsAnEmoji() =>
        Assert.Equal(new string('a', 499) + "…", SessionText.Request(new string('a', 499) + "😀b"));

    [Theory]
    [InlineData(30, "just now")]
    [InlineData(5 * 60, "5m ago")]
    [InlineData(2 * 3600, "2h ago")]
    [InlineData(26 * 3600, "1d ago")]
    [InlineData(10 * 86400, "10d ago")]
    [InlineData(-60, "just now")]
    public void Age_UsesLargestUnit(int secondsAgo, string expected)
    {
        var now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, SessionText.Age(now.AddSeconds(-secondsAgo), now));
    }
}

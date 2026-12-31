namespace CliUsageWidget.Services.Sessions;

public static class SessionText
{
    private const int TitleWords = 6;
    private const int MaxRequestLength = 500;

    /// <summary>Turns line breaks and repeated spaces into single spaces.</summary>
    public static string Clean(string? text) => string.Join(' ', Words(text));

    /// <summary>The saved title, or the opening words of the first prompt.</summary>
    public static string Title(string? savedTitle, string? openingPrompt)
    {
        var saved = Clean(savedTitle);
        if (saved.Length > 0) return saved;

        var allWords = Words(openingPrompt);
        if (allWords.Length == 0) return "Untitled";

        var firstLine = openingPrompt!.Split('\n', '\r').First(line => !string.IsNullOrWhiteSpace(line));
        var words = Words(firstLine).Take(TitleWords).ToArray();
        return string.Join(' ', words) + (words.Length < allWords.Length ? "…" : "");
    }

    public static string? Request(string? text)
    {
        var clean = Clean(text);
        if (clean.Length == 0) return null;
        if (clean.Length <= MaxRequestLength) return clean;

        int end = char.IsHighSurrogate(clean[MaxRequestLength - 1]) ? MaxRequestLength - 1 : MaxRequestLength;
        return clean[..end] + "…";
    }

    public static string Age(DateTimeOffset then, DateTimeOffset now)
    {
        var age = now - then;
        if (age.TotalMinutes < 1) return "just now";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes}m ago";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours}h ago";
        return $"{(int)age.TotalDays}d ago";
    }

    private static string[] Words(string? text) =>
        (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}

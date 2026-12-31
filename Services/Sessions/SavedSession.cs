namespace CliUsageWidget.Services.Sessions;

public sealed record SavedSession(
    string CliId, Guid Id, string Title, string? LastRequest, string? Folder, DateTimeOffset LastActive)
{
    /// <summary>Set by <see cref="SessionService"/>, so the UI thread never touches the disk.</summary>
    public bool FolderExists { get; init; }

    /// <summary>The last request, or null when it only repeats the title.</summary>
    public string? SecondLine => LastRequest == Title ? null : LastRequest;
}

public interface ISessionReader
{
    string CliId { get; }

    /// <summary>
    /// Newest first and lazy, so a caller that stops early costs no more reading.
    /// Empty when the CLI has no data. Throws when its data cannot be read.
    /// </summary>
    IEnumerable<SavedSession> Read();
}

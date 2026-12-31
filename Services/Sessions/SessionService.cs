using System.IO;

namespace CliUsageWidget.Services.Sessions;

public sealed record SessionPage(
    IReadOnlyList<SavedSession> Sessions, IReadOnlyList<string> UnreadableClis, bool HasMore);

/// <summary>Merges every CLI's saved sessions into one list, newest first.</summary>
public sealed class SessionService(IReadOnlyList<ISessionReader> readers)
{
    /// <summary>Reads files and databases, so call it off the UI thread.</summary>
    public SessionPage Load(IReadOnlyCollection<string> cliIds, int count)
    {
        var found = new List<SavedSession>();
        var unreadable = new List<string>();

        foreach (var reader in readers.Where(r => cliIds.Contains(r.CliId)))
        {
            try
            {
                // One more than a page, to know whether there are more.
                found.AddRange(reader.Read().Take(count + 1).ToList());
            }
            catch (Exception)
            {
                // A CLI update can change its format in any way. The other CLIs still list.
                unreadable.Add(reader.CliId);
            }
        }

        var page = found
            .OrderByDescending(s => s.LastActive)
            .Take(count)
            .Select(s => s with { FolderExists = Directory.Exists(s.Folder) })
            .ToList();
        return new SessionPage(page, unreadable, found.Count > count);
    }
}

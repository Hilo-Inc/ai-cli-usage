using System.Text.Json;

namespace CliUsageWidget.Services.Sessions;

internal static class SessionJson
{
    /// <summary>The named property if it is a string, otherwise null.</summary>
    public static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>The text parts of a message's content list, leaving out images and the like.</summary>
    public static IEnumerable<string?> TextParts(JsonElement content) =>
        content.EnumerateArray().Where(part => Text(part, "type") == "text").Select(part => Text(part, "text"));
}

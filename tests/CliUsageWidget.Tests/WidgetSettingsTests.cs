using System.Text.Json;
using CliUsageWidget.Services;

namespace CliUsageWidget.Tests;

public class WidgetSettingsTests
{
    [Fact]
    public void OldSettingsFile_KeepsLayout()
    {
        var settings = JsonSerializer.Deserialize<WidgetSettings>("""{ "IsCollapsed": true }""")!;
        Assert.True(settings.IsCollapsed);
        Assert.False(settings.ShowTaskbarPanel);
    }
}

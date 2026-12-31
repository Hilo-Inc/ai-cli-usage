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
        Assert.True(settings.IsVisible("claude"));
        Assert.Null(settings.LabelFor("claude"));
    }

    [Fact]
    public void LabelsAndVisibility_SurviveSaving()
    {
        var settings = new WidgetSettings();
        settings.SetLabel("claude", " Work ");
        settings.SetVisible("codex", false);

        var loaded = JsonSerializer.Deserialize<WidgetSettings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal("Work", loaded.LabelFor("claude"));
        Assert.False(loaded.IsVisible("codex"));
        Assert.True(loaded.IsVisible("claude"));
    }

    [Fact]
    public void NullLabelsAndVisibility_MeanDefaults()
    {
        var settings = JsonSerializer.Deserialize<WidgetSettings>("""{ "CliLabels": null, "HiddenClis": null }""")!;
        Assert.Null(settings.LabelFor("claude"));
        Assert.True(settings.IsVisible("claude"));
    }

    [Fact]
    public void BlankLabel_RestoresDefault()
    {
        var settings = new WidgetSettings();
        settings.SetLabel("claude", "Work");
        settings.SetLabel("claude", "  ");
        Assert.Null(settings.LabelFor("claude"));
    }

    [Fact]
    public void HiddenTwice_ShowsAgainAtOnce()
    {
        var settings = new WidgetSettings();
        settings.SetVisible("codex", false);
        settings.SetVisible("codex", false);
        settings.SetVisible("codex", true);
        Assert.True(settings.IsVisible("codex"));
    }

    [Fact]
    public void Terminal_IsOptionalAndNeverResetsOtherSettings()
    {
        Assert.Null(JsonSerializer.Deserialize<WidgetSettings>("""{ "IsCollapsed": true }""")!.Terminal);

        var fromMac = JsonSerializer.Deserialize<WidgetSettings>("""{ "Terminal": "iTerm", "IsCollapsed": true }""")!;
        Assert.Equal("iTerm", fromMac.Terminal);
        Assert.True(fromMac.IsCollapsed);
    }
}

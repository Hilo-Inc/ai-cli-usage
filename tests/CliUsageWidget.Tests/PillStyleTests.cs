using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using Button = System.Windows.Controls.Button;

namespace CliUsageWidget.Tests;

public class PillStyleTests
{
    /// <summary>Reads App.xaml itself, because loading it would start a second Application.</summary>
    private static Style AppStyle(string key, [CallerFilePath] string thisFile = "")
    {
        var appXaml = Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "App.xaml");
        XName keyName = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
        var style = XDocument.Load(appXaml).Descendants().Single(e => (string?)e.Attribute(keyName) == key);
        return (Style)XamlReader.Parse(style.ToString());
    }

    /// <summary>WPF lays out at the display's own scale, so this can only fail on one scaled like 125%.</summary>
    [Fact]
    public void OptionPill_DoesNotClipDescenders() => UiThread.Run(() =>
    {
        // As MainWindow.BuildOptionPill sets it up
        var pill = new Button
        {
            Style = AppStyle("SettingsOptionButton"),
            Content = "Antigravity",
            Padding = new Thickness(8, 3, 8, 3),
            FontSize = 10.5
        };
        var window = new Border { UseLayoutRounding = true, Child = new WrapPanel { Children = { pill } } };

        window.Measure(new System.Windows.Size(344, 100));
        window.Arrange(new Rect(0, 0, 344, 100));

        var border = (Border)VisualTreeHelper.GetChild(pill, 0);
        Assert.Null(LayoutInformation.GetLayoutClip((FrameworkElement)border.Child));
    });
}

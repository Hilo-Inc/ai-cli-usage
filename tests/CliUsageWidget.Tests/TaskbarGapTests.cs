using System.Drawing;
using CliUsageWidget.Native;

namespace CliUsageWidget.Tests;

public class TaskbarGapTests
{
    private const int TrayLeft = 2198;
    private static readonly Rectangle Taskbar = new(0, 1380, 2560, 60);

    private static Rectangle Button(int left, int right) => new(left, 1380, right - left, 60);

    private static (int Left, int Right)? Gap(bool centered, Rectangle? widgets, Rectangle? start, params Rectangle[] apps)
    {
        var buttons = new[] { widgets, start }.OfType<Rectangle>().Concat(apps).ToList();
        var gap = TaskbarLocator.ComputeGap(new TaskbarSnapshot(Taskbar, centered, widgets, start, TrayLeft, buttons));
        return gap is { } g ? (g.Left, g.Right) : null;
    }

    [Fact]
    public void Centered_BetweenWidgetsAndStart() =>
        Assert.Equal((198, 617), Gap(true, Button(8, 198), Button(617, 673), Button(676, 951)));

    [Fact]
    public void Centered_NoWidgets_StartsAtEdge() =>
        Assert.Equal((0, 617), Gap(true, null, Button(617, 673)));

    [Fact]
    public void Centered_NoStart_IsNull() =>
        Assert.Null(Gap(true, Button(8, 198), null, Button(676, 951)));

    [Fact]
    public void LeftAligned_BetweenLastButtonAndTray() =>
        Assert.Equal((900, TrayLeft), Gap(false, null, Button(0, 56), Button(60, 900)));

    [Fact]
    public void LeftAligned_WidgetsBesideTray() =>
        Assert.Equal((900, 2000), Gap(false, Button(2000, 2190), Button(0, 56), Button(60, 900)));

    [Fact]
    public void NoRoom_IsNull() =>
        Assert.Null(Gap(false, null, Button(0, 56), Button(60, TrayLeft)));

    [Fact]
    public void Gap_SpansTaskbarHeight()
    {
        var gap = TaskbarLocator.ComputeGap(new TaskbarSnapshot(Taskbar, true, null, Button(617, 673), TrayLeft, []));
        Assert.Equal((Taskbar.Top, Taskbar.Height), (gap!.Value.Top, gap.Value.Height));
    }
}

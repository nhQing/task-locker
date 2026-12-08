using TaskLocker.Core.Monitoring;

namespace TaskLocker.Core.Tests;

/// <summary>Số liệu lấy từ taskbar thật của người dùng (1920×48, căn giữa, có ô thời tiết).</summary>
public class TaskbarLayoutTests
{
    private static readonly TaskbarElement Frame = new(0, 1920, "TaskbarFrame", false);
    private static readonly TaskbarElement Widgets = new(6, 158, "WidgetsButton", false);
    private static readonly TaskbarElement WeatherText = new(16, 152, "", false); // nằm trong Widgets
    private static readonly TaskbarElement Start = new(474, 519, "StartButton", false);
    private static readonly TaskbarElement Tray = new(1653, 1685, "SystemTrayIcon", false);

    private static TaskbarElement[] Centered(int startLeft = 474) =>
        [Frame, Widgets, WeatherText, Start with { Left = startLeft, Right = startLeft + 45 }, Tray];

    [Fact]
    public void Place_RightOfWidgets_Full() =>
        Assert.Equal(new MeterPlacement(MeterMode.Full, 166, 200), TaskbarLayout.Place(0, 1920, Centered(), 200, 150));

    [Fact]
    public void Place_IgnoresOwnElement()
    {
        var withSelf = Centered().Append(new TaskbarElement(166, 366, "", IsOwn: true)).ToArray();
        Assert.Equal(new MeterPlacement(MeterMode.Full, 166, 200), TaskbarLayout.Place(0, 1920, withSelf, 200, 150));
    }

    [Fact]
    public void Place_IgnoresElementsSpanningHalfTheTaskbar() // TaskbarFrame không phải vật cản
    {
        var frameOnly = new[] { Frame, Widgets };
        Assert.Equal(new MeterPlacement(MeterMode.Full, 166, 200), TaskbarLayout.Place(0, 1920, frameOnly, 200, 150));
    }

    [Theory]
    [InlineData(380, MeterMode.Full)]     // khe 158→380 = 222 ≥ 200+16
    [InlineData(330, MeterMode.Compact)]  // khe 172: không đủ 216, đủ 150+16
    [InlineData(300, MeterMode.Hidden)]   // khe 142 < 166
    public void Place_ShrinksThenHides_WhenGapNarrows(int startLeft, MeterMode expected) =>
        Assert.Equal(expected, TaskbarLayout.Place(0, 1920, Centered(startLeft), 200, 150).Mode);

    [Fact]
    public void Place_Compact_UsesCompactWidth() =>
        Assert.Equal(new MeterPlacement(MeterMode.Compact, 166, 150), TaskbarLayout.Place(0, 1920, Centered(330), 200, 150));

    [Fact]
    public void Place_NoWidgets_UsesLeftEdge() =>
        Assert.Equal(new MeterPlacement(MeterMode.Full, 8, 200), TaskbarLayout.Place(0, 1920, [Frame, Start, Tray], 200, 150));

    [Fact]
    public void Place_LeftAligned_WidgetsNearTray_PlacesLeftOfWidgets()
    {
        // Taskbar căn trái: app kết thúc ở x=700, Widgets ở 1500→1600, khay ngay sau.
        var elements = new[]
        {
            Frame,
            new TaskbarElement(0, 700, "StartButton", false),
            new TaskbarElement(1500, 1600, "WidgetsButton", false),
            new TaskbarElement(1604, 1640, "SystemTrayIcon", false),
        };
        Assert.Equal(new MeterPlacement(MeterMode.Full, 1292, 200), TaskbarLayout.Place(0, 1920, elements, 200, 150));
    }

    [Fact]
    public void Place_ZeroWidths_Hidden() =>
        Assert.Equal(MeterMode.Hidden, TaskbarLayout.Place(0, 1920, Centered(), 0, 0).Mode);

    // ---- Anchors: phần tử quyết định vị trí ô — chỉ cần theo dõi chúng thay vì quét lại cả taskbar ----

    [Fact]
    public void Anchors_Centered_AreWidgetsAndNearestRightElement() =>
        Assert.Equal([1, 3], TaskbarLayout.Anchors(0, 1920, Centered()).Order());

    [Fact]
    public void Anchors_IncludeNearestLeftObstacle()
    {
        TaskbarElement[] elements =
        [
            Frame,
            new(1300, 1340, "App1", false),
            new(1400, 1440, "App2", false),
            new(1500, 1640, "WidgetsButton", false),
            new(1653, 1685, "SystemTrayIcon", false),
        ];
        Assert.Equal([2, 3, 4], TaskbarLayout.Anchors(0, 1920, elements).Order());
    }

    [Fact]
    public void Anchors_SkipOwnElementAndWidgetsChildren()
    {
        var withSelf = Centered().Append(new TaskbarElement(166, 366, "", IsOwn: true)).ToArray();
        Assert.Equal([1, 3], TaskbarLayout.Anchors(0, 1920, withSelf).Order());
    }

    [Fact]
    public void Anchors_NoWidgets_AreLeftmostElement() =>
        Assert.Equal([1], TaskbarLayout.Anchors(0, 1920, [Frame, Start, Tray]));

    [Fact]
    public void Anchors_Empty_WhenNoCandidates() =>
        Assert.Empty(TaskbarLayout.Anchors(0, 1920, [Frame]));
}

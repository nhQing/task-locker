using TaskLocker.Core.Monitoring;

namespace TaskLocker.Core.Tests;

public class TaskbarScanPolicyTests
{
    private static bool Needs(
        bool forced = false, bool hasSnapshot = true, int anchors = 2, long sinceAttach = 120_000, long sinceScan = 2_000, bool moved = false) =>
        TaskbarScanPolicy.NeedsFullScan(forced, hasSnapshot, anchors, sinceAttach, sinceScan, () => moved);

    [Fact]
    public void Settled_AndNothingMoved_NoScan() => Assert.False(Needs());

    [Fact]
    public void Forced_Scans() => Assert.True(Needs(forced: true));

    [Fact]
    public void NoSnapshot_Scans() => Assert.True(Needs(hasSnapshot: false));

    [Fact]
    public void AnchorsMoved_Scans() => Assert.True(Needs(moved: true));

    [Fact]
    public void SafetyInterval_Scans() => Assert.True(Needs(sinceScan: TaskbarScanPolicy.SafetyIntervalMs));

    [Fact] // Lúc đăng nhập / Explorer vừa khởi động lại: nút thời tiết có thể xuất hiện sau lần quét đầu.
    public void FirstMinuteAfterAttach_AlwaysScans() => Assert.True(Needs(sinceAttach: TaskbarScanPolicy.SettleMs - 1));

    [Fact]
    public void NoAnchors_KeepsScanning() => Assert.True(Needs(anchors: 0));

    [Fact]
    public void CheapCheck_SkippedWhenScanAlreadyDecided()
    {
        var calls = 0;
        TaskbarScanPolicy.NeedsFullScan(true, true, 2, 120_000, 2_000, () => ++calls > 0);
        Assert.Equal(0, calls); // không tốn lời gọi UIA khi đằng nào cũng quét
    }
}

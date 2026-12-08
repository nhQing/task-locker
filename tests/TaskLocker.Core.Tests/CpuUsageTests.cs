using TaskLocker.Core.Monitoring;

namespace TaskLocker.Core.Tests;

public class CpuUsageTests
{
    [Fact]
    public void Compute_NoPrevious_ReturnsNull() =>
        Assert.Null(CpuUsage.Compute(null, new CpuTimes(100, 200, 50)));

    [Fact]
    public void Compute_QuarterBusy() // Δidle 300, Δkernel 400 (gồm idle), Δuser 0 → bận 100/400
        => Assert.Equal(25, CpuUsage.Compute(new CpuTimes(0, 0, 0), new CpuTimes(300, 400, 0))!.Value, 3);

    [Fact]
    public void Compute_UserTimeCounts()
        => Assert.Equal(50, CpuUsage.Compute(new CpuTimes(0, 0, 0), new CpuTimes(200, 200, 200))!.Value, 3);

    [Fact]
    public void Compute_NoElapsedTime_ReturnsNull() =>
        Assert.Null(CpuUsage.Compute(new CpuTimes(5, 5, 5), new CpuTimes(5, 5, 5)));

    [Fact]
    public void Compute_CounterWentBackwards_ReturnsNull() => // ví dụ sau khi máy ngủ dậy
        Assert.Null(CpuUsage.Compute(new CpuTimes(500, 900, 100), new CpuTimes(100, 200, 50)));
}

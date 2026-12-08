using TaskLocker.Core.Monitoring;

namespace TaskLocker.Core.Tests;

public class MetricLevelsTests
{
    [Theory]
    [InlineData(85.0, MetricLevel.Normal)]
    [InlineData(85.1, MetricLevel.Warning)]
    [InlineData(95.0, MetricLevel.Warning)]
    [InlineData(95.1, MetricLevel.Critical)]
    public void ForUsage_Thresholds(double percent, MetricLevel expected) =>
        Assert.Equal(expected, MetricLevels.ForUsage(percent));

    [Fact]
    public void ForFreeSpace_UserDriveC_IsWarning() // 28,5 / 318,5 GB ≈ 8,9%
        => Assert.Equal(MetricLevel.Warning, MetricLevels.ForFreeSpace(28_500, 318_500));

    [Fact]
    public void ForFreeSpace_Below5Percent_IsCritical() =>
        Assert.Equal(MetricLevel.Critical, MetricLevels.ForFreeSpace(4, 100));

    [Fact]
    public void ForFreeSpace_Exactly10Percent_IsNormal() =>
        Assert.Equal(MetricLevel.Normal, MetricLevels.ForFreeSpace(10, 100));

    [Fact]
    public void ForFreeSpace_ZeroTotal_IsNormal() =>
        Assert.Equal(MetricLevel.Normal, MetricLevels.ForFreeSpace(0, 0));
}

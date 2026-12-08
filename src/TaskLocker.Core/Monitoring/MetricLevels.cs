namespace TaskLocker.Core.Monitoring;

public enum MetricLevel
{
    Normal,
    Warning,
    Critical,
}

/// <summary>Ngưỡng màu cảnh báo của ô taskbar.</summary>
public static class MetricLevels
{
    /// <summary>RAM/CPU: &gt; 85% → Warning, &gt; 95% → Critical.</summary>
    public static MetricLevel ForUsage(double percent) => percent switch
    {
        > 95 => MetricLevel.Critical,
        > 85 => MetricLevel.Warning,
        _ => MetricLevel.Normal,
    };

    /// <summary>Ổ cứng: còn trống &lt; 10% → Warning, &lt; 5% → Critical.</summary>
    public static MetricLevel ForFreeSpace(long freeBytes, long totalBytes)
    {
        if (totalBytes <= 0)
        {
            return MetricLevel.Normal;
        }

        var ratio = (double)freeBytes / totalBytes;
        return ratio switch
        {
            < 0.05 => MetricLevel.Critical,
            < 0.10 => MetricLevel.Warning,
            _ => MetricLevel.Normal,
        };
    }
}

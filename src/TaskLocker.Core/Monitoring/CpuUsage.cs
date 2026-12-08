namespace TaskLocker.Core.Monitoring;

/// <summary>Thời gian CPU tích lũy (đơn vị 100 ns) như GetSystemTimes trả về: <see cref="Kernel"/> ĐÃ gồm <see cref="Idle"/>.</summary>
public readonly record struct CpuTimes(ulong Idle, ulong Kernel, ulong User);

public static class CpuUsage
{
    /// <summary>% CPU (mọi nhân) giữa hai mẫu; null nếu chưa có mẫu trước, không có thời gian trôi qua hoặc bộ đếm bị lùi.</summary>
    public static double? Compute(CpuTimes? previous, CpuTimes current)
    {
        if (previous is not { } prev
            || current.Idle < prev.Idle || current.Kernel < prev.Kernel || current.User < prev.User)
        {
            return null;
        }

        var idle = current.Idle - prev.Idle;
        var total = (current.Kernel - prev.Kernel) + (current.User - prev.User);
        if (total == 0 || idle > total)
        {
            return null;
        }

        return Math.Clamp((total - idle) * 100d / total, 0, 100);
    }
}

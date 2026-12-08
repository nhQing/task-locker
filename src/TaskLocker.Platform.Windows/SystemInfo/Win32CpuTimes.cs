using TaskLocker.Core.Monitoring;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.SystemInfo;

/// <summary>Thời gian CPU tích lũy của toàn hệ thống (GetSystemTimes) — lấy hai mẫu rồi tính % bằng <see cref="CpuUsage"/>.</summary>
public static class Win32CpuTimes
{
    public static CpuTimes Read() =>
        Kernel32.GetSystemTimes(out var idle, out var kernel, out var user)
            ? new CpuTimes(idle, kernel, user)
            : default;
}

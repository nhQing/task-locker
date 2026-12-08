namespace TaskLocker.Core.Monitoring;

/// <summary>Dung lượng một ổ cứng. <see cref="Name"/> dạng "C:".</summary>
public sealed record DiskSpace(string Name, long FreeBytes, long TotalBytes);

/// <summary>Ảnh chụp số liệu hệ thống hiển thị trên ô taskbar.</summary>
/// <param name="CpuPercent">null khi chưa đủ hai mẫu để tính.</param>
/// <param name="LockedRunningApps">Số app ĐANG CHẠY thuộc danh sách khóa của hồ sơ hiện tại.</param>
public sealed record SystemMetrics(
    long RamUsedBytes,
    long RamTotalBytes,
    double? CpuPercent,
    IReadOnlyList<DiskSpace> Disks,
    int RunningApps,
    int LockedRunningApps,
    string ActiveProfile)
{
    public double RamPercent => RamTotalBytes <= 0 ? 0 : RamUsedBytes * 100d / RamTotalBytes;
}

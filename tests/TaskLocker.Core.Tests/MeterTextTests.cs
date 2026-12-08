using TaskLocker.Core.Monitoring;

namespace TaskLocker.Core.Tests;

public class MeterTextTests
{
    private const long GB = 1L << 30;

    // Icon hiện thành "[Ram]", "[Cpu]", "[Apps]" để so sánh được bằng chuỗi.
    private static string Text(IEnumerable<MeterSegment> segments) =>
        string.Concat(segments.Select(s => s.Icon == MeterIcon.None ? s.Text : $"[{s.Icon}]"));

    private static SystemMetrics Sample(double? cpu = 14, IReadOnlyList<DiskSpace>? disks = null) => new(
        RamUsedBytes: 62 * GB / 10,
        RamTotalBytes: 10 * GB,
        CpuPercent: cpu,
        Disks: disks ?? [new("C:", (long)(28.5 * GB), (long)(318.5 * GB)), new("D:", (long)(79.4 * GB), (long)(144.6 * GB))],
        RunningApps: 12,
        LockedRunningApps: 3,
        ActiveProfile: "Mặc định");

    [Fact]
    public void Build_Line1_Text() =>
        Assert.Equal("[Ram] 62%   [Cpu] 14%   [Apps] 3/12", Text(MeterText.Build(Sample()).Line1));

    [Fact]
    public void Build_LockedCount_IsYellowSegment()
    {
        var line = MeterText.Build(Sample()).Line1;
        Assert.Contains(line, s => s is { Text: "3", Tone: MeterTone.Locked });
        Assert.Contains(line, s => s is { Text: "/12", Tone: MeterTone.Value });
    }

    [Fact]
    public void Build_Line2_Text() =>
        Assert.Equal("C: 28,5 GB · D: 79,4 GB", Text(MeterText.Build(Sample()).Line2));

    [Fact]
    public void Build_LowDisk_IsWarningTone() =>
        Assert.Contains(MeterText.Build(Sample()).Line2, s => s is { Text: "28,5 GB", Tone: MeterTone.Warning });

    [Fact]
    public void Build_HighRam_IsCriticalTone()
    {
        var metrics = Sample() with { RamUsedBytes = 97 * GB / 10 };
        Assert.Contains(MeterText.Build(metrics).Line1, s => s is { Text: "97%", Tone: MeterTone.Critical });
    }

    [Fact]
    public void Build_CpuUnknown_ShowsDashes() =>
        Assert.Contains("[Cpu] --", Text(MeterText.Build(Sample(cpu: null)).Line1));

    [Fact]
    public void Build_NoDisks_ShowsDash() =>
        Assert.Equal("—", Text(MeterText.Build(Sample(disks: [])).Line2));

    [Fact]
    public void Build_RoundsPercent() =>
        Assert.Contains("[Cpu] 100%", Text(MeterText.Build(Sample(cpu: 99.6)).Line1));

    [Fact]
    public void FormatSize_Terabytes() => Assert.Equal("1,5 TB", MeterText.FormatSize(1536 * GB));

    [Fact]
    public void Build_Tooltip_HasDetails()
    {
        var tooltip = MeterText.Build(Sample()).Tooltip;
        Assert.Equal(
            [
                "RAM: 6,2 / 10,0 GB (62%)",
                "CPU: 14%",
                "C: trống 28,5 / 318,5 GB",
                "D: trống 79,4 / 144,6 GB",
                "Ứng dụng đang mở: 12 · đang khóa: 3",
                "Hồ sơ: Mặc định",
                "Bấm: mở TaskLocker · Chuột phải: menu",
            ],
            tooltip);
    }
}

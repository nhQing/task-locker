using System.Globalization;

namespace TaskLocker.Core.Monitoring;

/// <summary>Vai trò màu của một đoạn chữ; bảng màu cụ thể do lớp vẽ quyết định theo theme.</summary>
public enum MeterTone
{
    Label,
    Value,
    Locked,
    Warning,
    Critical,
}

/// <summary>Icon nhỏ đứng trước số liệu (thay cho nhãn chữ RAM/CPU/App).</summary>
public enum MeterIcon
{
    None,
    Ram,
    Cpu,
    Apps,
}

/// <summary>Một đoạn chữ, hoặc một icon khi <see cref="Icon"/> khác None (lúc đó <see cref="Text"/> rỗng).</summary>
public sealed record MeterSegment(string Text, MeterTone Tone, MeterIcon Icon = MeterIcon.None)
{
    public static MeterSegment FromIcon(MeterIcon icon) => new(string.Empty, MeterTone.Label, icon);
}

/// <summary>Nội dung ô taskbar: hai dòng (Line1 cũng là bản gọn 1 dòng) và các dòng tooltip.</summary>
public sealed record MeterContent(
    IReadOnlyList<MeterSegment> Line1,
    IReadOnlyList<MeterSegment> Line2,
    IReadOnlyList<string> Tooltip);

/// <summary>Dựng chuỗi hiển thị cho ô taskbar từ số liệu.</summary>
public static class MeterText
{
    private const double GB = 1024d * 1024d * 1024d;
    private const double TB = GB * 1024d;
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public static MeterContent Build(SystemMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);

        var ram = metrics.RamPercent;
        var line1 = new List<MeterSegment>
        {
            MeterSegment.FromIcon(MeterIcon.Ram),
            new(" ", MeterTone.Label),
            new(Percent(ram), UsageTone(ram)),
            new("   ", MeterTone.Label),
            MeterSegment.FromIcon(MeterIcon.Cpu),
            new(" ", MeterTone.Label),
            metrics.CpuPercent is { } cpu ? new(Percent(cpu), UsageTone(cpu)) : new("--", MeterTone.Value),
            new("   ", MeterTone.Label),
            MeterSegment.FromIcon(MeterIcon.Apps),
            new(" ", MeterTone.Label),
            new(metrics.LockedRunningApps.ToString(Vietnamese), MeterTone.Locked),
            new("/" + metrics.RunningApps.ToString(Vietnamese), MeterTone.Value),
        };

        var line2 = new List<MeterSegment>();
        foreach (var disk in metrics.Disks)
        {
            if (line2.Count > 0)
            {
                line2.Add(new(" · ", MeterTone.Label));
            }

            line2.Add(new(disk.Name + " ", MeterTone.Label));
            line2.Add(new(FormatSize(disk.FreeBytes), ToTone(MetricLevels.ForFreeSpace(disk.FreeBytes, disk.TotalBytes))));
        }

        if (line2.Count == 0)
        {
            line2.Add(new("—", MeterTone.Label));
        }

        var tooltip = new List<string>
        {
            $"RAM: {FormatPair(metrics.RamUsedBytes, metrics.RamTotalBytes)} ({Percent(ram)})",
            metrics.CpuPercent is { } c ? "CPU: " + Percent(c) : "CPU: đang đo…",
        };
        tooltip.AddRange(metrics.Disks.Select(d => $"{d.Name} trống {FormatPair(d.FreeBytes, d.TotalBytes)}"));
        tooltip.Add(string.Create(Vietnamese, $"Ứng dụng đang mở: {metrics.RunningApps} · đang khóa: {metrics.LockedRunningApps}"));
        tooltip.Add("Hồ sơ: " + metrics.ActiveProfile);
        tooltip.Add("Bấm: mở TaskLocker · Chuột phải: menu");

        return new MeterContent(line1, line2, tooltip);
    }

    /// <summary>"28,5 GB"; từ 1024 GB trở lên: "1,5 TB".</summary>
    public static string FormatSize(long bytes) => bytes >= TB
        ? (bytes / TB).ToString("0.0", Vietnamese) + " TB"
        : (bytes / GB).ToString("0.0", Vietnamese) + " GB";

    /// <summary>"6,2 / 10,0 GB" — cả hai số theo đơn vị của tổng.</summary>
    private static string FormatPair(long part, long total)
    {
        var (unit, name) = total >= TB ? (TB, "TB") : (GB, "GB");
        return (part / unit).ToString("0.0", Vietnamese) + " / " + (total / unit).ToString("0.0", Vietnamese) + " " + name;
    }

    private static string Percent(double value) =>
        Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", Vietnamese) + "%";

    private static MeterTone UsageTone(double percent) => ToTone(MetricLevels.ForUsage(percent));

    private static MeterTone ToTone(MetricLevel level) => level switch
    {
        MetricLevel.Critical => MeterTone.Critical,
        MetricLevel.Warning => MeterTone.Warning,
        _ => MeterTone.Value,
    };
}

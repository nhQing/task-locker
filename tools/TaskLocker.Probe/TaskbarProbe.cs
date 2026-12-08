using System.Diagnostics;
using TaskLocker.Core.Monitoring;
using TaskLocker.Platform.Windows.Taskbar;

namespace TaskLocker.Probe;

/// <summary>
///   --taskbar                                   In các phần tử taskbar đọc được qua UI Automation và chỗ ô sẽ đặt.
///   --taskbar-meter [--opaque] [--seconds N]    Gắn thử ô chỉ số (số liệu giả) vào taskbar trong N giây (mặc định 30).
/// </summary>
internal static class TaskbarProbe
{
    private const long GB = 1L << 30;

    public static int Dump()
    {
        var stopwatch = Stopwatch.StartNew();
        var snapshot = TaskbarLocator.Locate();
        stopwatch.Stop();
        if (snapshot is null)
        {
            Console.WriteLine("Không đọc được taskbar (Shell_TrayWnd).");
            return 1;
        }

        Console.WriteLine($"Taskbar: x {snapshot.Left}, y {snapshot.Top}, {snapshot.Width}×{snapshot.Height}, DPI {snapshot.Dpi} — Locate() {stopwatch.Elapsed.TotalMilliseconds:F0} ms");
        foreach (var element in snapshot.Elements.OrderBy(e => e.Left))
        {
            var id = string.IsNullOrEmpty(element.AutomationId) ? "(không id)" : element.AutomationId;
            Console.WriteLine($"  {id,-40} {element.Left,5}–{element.Right,-5}{(element.IsOwn ? "  [TaskLocker]" : string.Empty)}");
        }

        var placement = TaskbarLayout.Place(snapshot.Left, snapshot.Left + snapshot.Width, snapshot.Elements, 200, 150);
        Console.WriteLine($"Place: {placement.Mode} @ {placement.Left} w {placement.Width}");
        return 0;
    }

    public static int RunMeter(string[] args)
    {
        var opaque = args.Contains("--opaque");
        var secondsIndex = Array.IndexOf(args, "--seconds");
        var seconds = secondsIndex >= 0 && secondsIndex + 1 < args.Length && int.TryParse(args[secondsIndex + 1], out var s) ? s : 30;

        var snapshot = TaskbarLocator.Locate();
        if (snapshot is null)
        {
            Console.WriteLine("Không đọc được taskbar (Shell_TrayWnd).");
            return 1;
        }

        using var meter = new TaskbarMeterWindow(MeterTheme.FromSystem(opaque));
        meter.LeftClick += (_, _) => Console.WriteLine("Click trái");
        meter.RightClick += (_, _) => Console.WriteLine("Click phải");
        meter.TaskbarChanged += (_, _) => Console.WriteLine("Taskbar thay đổi (shell hook)");
        meter.Detached += (_, _) => Console.WriteLine("Detached (taskbar mất)");

        if (!meter.Attach(out var error))
        {
            Console.WriteLine("Không gắn được: " + error);
            return 1;
        }

        Console.WriteLine($"Attached — {(opaque ? "nền đặc" : "nền trong suốt")}, quyền {(TaskLocker.Platform.Windows.Windowing.Win32WindowSource.IsSelfElevated ? "Admin" : "thường")}, {seconds} giây.");
        meter.Update(MeterText.Build(new SystemMetrics(
            RamUsedBytes: 62 * GB / 10,
            RamTotalBytes: 10 * GB,
            CpuPercent: 14,
            Disks: [new("C:", (long)(28.5 * GB), (long)(318.5 * GB)), new("D:", (long)(79.4 * GB), (long)(144.6 * GB))],
            RunningApps: 12,
            LockedRunningApps: 3,
            ActiveProfile: "Mặc định")));

        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline && meter.IsAttached)
        {
            if (TaskbarLocator.Locate() is { } current)
            {
                meter.UpdateLayout(current);
            }

            Thread.Sleep(500);
            if (meter.LastError is { } drawError)
            {
                Console.WriteLine("Lỗi vẽ: " + drawError);
            }

            Console.Write($"\rChế độ: {meter.CurrentMode,-8}");
            Thread.Sleep(2500);
        }

        Console.WriteLine();
        meter.Dispose();
        Console.WriteLine(meter.IsAttached ? "Vẫn còn gắn (lỗi gỡ)!" : "Detached cleanly");
        return 0;
    }
}

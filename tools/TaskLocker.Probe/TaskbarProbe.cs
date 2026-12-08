using System.Diagnostics;
using TaskLocker.Core.Monitoring;
using TaskLocker.Platform.Windows.Taskbar;

namespace TaskLocker.Probe;

/// <summary>
///   --taskbar                                   In các phần tử taskbar đọc được qua UI Automation và chỗ ô sẽ đặt.
///   --taskbar-meter [--opaque] [--seconds N]    Gắn thử ô chỉ số (số liệu giả) vào taskbar trong N giây (mặc định 30).
///   --bench-taskbar [--no-uia]                  Đo CPU (của ta và Explorer) cho từng việc định kỳ của ô chỉ số.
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

    // ---- --bench-taskbar [--no-uia] ------------------------------------------------------------

    /// <summary>
    /// Đo CPU (đếm chu kỳ — chính xác hơn GetProcessTimes vốn chỉ lấy mẫu theo tick 15,6 ms) cho từng việc định kỳ
    /// của ô chỉ số, cả phía ta lẫn phía Explorer. Mỗi phép đo chạy khởi động trước để JIT không lẫn vào số liệu.
    /// --no-uia: bỏ các phép đo UI Automation, đặt ô bằng bố cục giả (đo riêng phần vẽ).
    /// </summary>
    public static int Bench(bool noUia)
    {
        using var self = Process.GetCurrentProcess();
        using var explorer = Process.GetProcessesByName("explorer").FirstOrDefault();
        var clock = new CycleClock();

        TaskbarSnapshot? snapshot;
        if (noUia)
        {
            var bar = FindWindowW(TaskbarLocator.TaskbarClassName, null);
            GetWindowRect(bar, out var r);
            snapshot = new TaskbarSnapshot(bar, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 96,
                [new TaskbarElement(r.Left, r.Left + 300, TaskbarLayout.WidgetsButtonId, false)]);
        }
        else
        {
            Measure(clock, "Locate() — quét cả taskbar", 20, () => TaskbarLocator.Locate(), self, explorer);
            snapshot = TaskbarLocator.Locate();
            if (snapshot is not null)
            {
                Console.WriteLine($"  HasChanged() khi taskbar đứng yên: {TaskbarLocator.HasChanged(snapshot)} (phải là False)");
                Measure(clock, "HasChanged() — chỉ phần tử neo", 30, () => TaskbarLocator.HasChanged(snapshot), self, explorer);
            }

            var filter = new TaskLocker.Core.Filtering.WindowFilter(
                new TaskLocker.Core.Filtering.WindowFilterOptions { OwnProcessId = Environment.ProcessId });
            var apps = new TaskLocker.Core.Services.RunningAppsService(new TaskLocker.Platform.Windows.Windowing.Win32WindowSource(), filter);
            Measure(clock, "GetRunningApps()", 20, () => apps.GetRunningApps(), self, explorer);
        }

        using var meter = new TaskbarMeterWindow(MeterTheme.FromSystem(false));
        if (snapshot is null || !meter.Attach(out _))
        {
            Console.WriteLine("Không gắn được ô vào taskbar.");
            return 1;
        }

        meter.UpdateLayout(snapshot);
        Thread.Sleep(500);
        var meterThread = GetWindowThreadProcessId(
            FindWindowExW(snapshot.TaskbarHandle, 0, "TaskLocker.TaskbarMeter", null), out _);

        var cpu = 0;
        Measure(clock, "Update() + vẽ lại", 30, () =>
        {
            meter.Update(MeterText.Build(Sample(++cpu % 100)));
            Thread.Sleep(30);
        }, self, explorer, sleepMs: 30, focusThread: meterThread);
        Measure(clock, "UpdateLayout() không đổi", 30, () =>
        {
            meter.UpdateLayout(snapshot);
            Thread.Sleep(30);
        }, self, explorer, sleepMs: 30, focusThread: meterThread);

        self.Refresh();
        Console.WriteLine($"Bộ nhớ Probe: WS {self.WorkingSet64 / 1048576.0:F1} MB, private {self.PrivateMemorySize64 / 1048576.0:F1} MB");
        return 0;
    }

    private static SystemMetrics Sample(double cpu) => new(
        62 * GB / 10, 10 * GB, cpu,
        [new("C:", (long)(28.5 * GB), (long)(318.5 * GB)), new("D:", (long)(79.4 * GB), (long)(144.6 * GB))],
        12, 3, "Mặc định");

    private static void Measure(
        CycleClock clock, string name, int count, Action action, Process self, Process? explorer, int sleepMs = 0, uint focusThread = 0)
    {
        for (var i = 0; i < 40; i++)
        {
            action(); // khởi động (JIT) — không tính
        }

        var own = clock.ProcessMs(self);
        var other = explorer is null ? 0 : clock.ProcessMs(explorer);
        var thread = focusThread == 0 ? 0 : clock.ThreadMs(focusThread);
        var wall = Stopwatch.StartNew();
        for (var i = 0; i < count; i++)
        {
            action();
        }

        wall.Stop();
        var line = $"{name,-32} thời gian {(wall.Elapsed.TotalMilliseconds / count) - sleepMs,5:F2} ms | CPU ta {(clock.ProcessMs(self) - own) / count,5:F2} ms";
        if (focusThread != 0)
        {
            line += $" (luồng ô {(clock.ThreadMs(focusThread) - thread) / count,5:F2} ms)";
        }

        if (explorer is not null)
        {
            line += $" | CPU Explorer {(clock.ProcessMs(explorer) - other) / count,5:F2} ms";
        }

        Console.WriteLine(line + " — mỗi lần");
    }

    /// <summary>CPU theo chu kỳ, quy ra ms bằng cách hiệu chỉnh với một vòng bận 200 ms.</summary>
    private sealed class CycleClock
    {
        private readonly double _cyclesPerMs;

        public CycleClock()
        {
            using var self = Process.GetCurrentProcess();
            QueryProcessCycleTime(self.Handle, out var c0);
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 200)
            {
            }

            QueryProcessCycleTime(self.Handle, out var c1);
            _cyclesPerMs = (c1 - c0) / sw.Elapsed.TotalMilliseconds;
        }

        public double ProcessMs(Process process) =>
            QueryProcessCycleTime(process.Handle, out var cycles) ? cycles / _cyclesPerMs : 0;

        public double ThreadMs(uint threadId)
        {
            var handle = OpenThread(ThreadQueryLimitedInformation, false, threadId);
            try
            {
                return handle != 0 && QueryThreadCycleTime(handle, out var cycles) ? cycles / _cyclesPerMs : 0;
            }
            finally
            {
                CloseHandle(handle);
            }
        }
    }

    private const uint ThreadQueryLimitedInformation = 0x0800;

#pragma warning disable SYSLIB1054 // Công cụ dò lỗi — DllImport cho gọn.
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint FindWindowW(string? className, string? windowName);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint FindWindowExW(nint parent, nint after, string? className, string? windowName);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out Rect rect);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool QueryProcessCycleTime(nint process, out ulong cycles);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern nint OpenThread(uint access, bool inherit, uint threadId);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
#pragma warning restore SYSLIB1054

    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Filtering;
using TaskLocker.Core.Models;
using TaskLocker.Core.Services;
using TaskLocker.Platform.Windows.Icons;
using TaskLocker.Platform.Windows.Windowing;

namespace TaskLocker.Probe;

/// <summary>
/// Cách dùng:
///   TaskLocker.Probe                   Liệt kê app đang mở (giống những gì widget sẽ hiển thị)
///   TaskLocker.Probe --icons [dir]     Xuất icon 32px + 48px ra PNG (mặc định ./probe-icons)
///   TaskLocker.Probe --all             Liệt kê MỌI cửa sổ hiển thị kèm lý do bị loại (debug bộ lọc)
///   TaskLocker.Probe --bench           Đo thời gian quét 20 lần
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--test-window")
        {
            return RunTestWindow(stubborn: args[1] == "stubborn");
        }

        Console.OutputEncoding = Encoding.UTF8;

        if (args.Contains("--taskbar-meter"))
        {
            return TaskbarProbe.RunMeter(args);
        }

        if (args.Contains("--bench-taskbar"))
        {
            return TaskbarProbe.Bench(args.Contains("--no-uia"));
        }

        if (args.Contains("--taskbar"))
        {
            return TaskbarProbe.Dump();
        }

        if (args.Contains("--selftest"))
        {
            return SelfTest.RunAsync().GetAwaiter().GetResult();
        }

        var source = new Win32WindowSource();
        var filter = new WindowFilter(new WindowFilterOptions { OwnProcessId = Environment.ProcessId });
        var service = new RunningAppsService(source, filter);

        Console.WriteLine($"TaskLocker Probe — chạy với quyền {(Win32WindowSource.IsSelfElevated ? "ADMIN" : "thường")}");
        Console.WriteLine();

        if (args.Contains("--all"))
        {
            PrintDiagnosis(service);
            return 0;
        }

        if (args.Contains("--bench"))
        {
            Benchmark(service);
            return 0;
        }

        if (args.Contains("--bench-scan"))
        {
            using var processSource = new TaskLocker.Platform.Windows.Processes.Win32ProcessSource();
            var timings = new List<double>();
            for (var i = 0; i < 15; i++)
            {
                var sw = Stopwatch.StartNew();
                var tree = new ProcessTree(processSource.CaptureProcesses());
                var openApps = service.GetRunningApps();
                BackgroundTaskClassifier.Classify(tree, new BackgroundScanContext
                {
                    OwnProcessId = Environment.ProcessId,
                    OwnSessionId = 1,
                    WindowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    LockedAppIds = new HashSet<string>(),
                    OpenAppProcessIds = openApps.SelectMany(a => a.ProcessIds).ToHashSet(),
                });
                timings.Add(sw.Elapsed.TotalMilliseconds);
            }

            Console.WriteLine($"Quét toàn hệ thống (cửa sổ + tiến trình + phân loại): lần đầu {timings[0]:F1} ms, median các lần sau {timings.Skip(1).Order().ElementAt(7):F1} ms");
            return 0;
        }

        if (args.Contains("--background"))
        {
            PrintBackground(service);
            return 0;
        }

        var stopwatch = Stopwatch.StartNew();
        var apps = service.GetRunningApps();
        stopwatch.Stop();

        PrintApps(apps);
        Console.WriteLine();
        Console.WriteLine($"Quét xong {apps.Count} app trong {stopwatch.Elapsed.TotalMilliseconds:F1} ms (lần đầu, chưa có cache).");

        var iconsIndex = Array.IndexOf(args, "--icons");
        if (iconsIndex >= 0)
        {
            var dir = iconsIndex + 1 < args.Length && !args[iconsIndex + 1].StartsWith("--", StringComparison.Ordinal)
                ? args[iconsIndex + 1]
                : "probe-icons";
            ExportIcons(apps, Path.GetFullPath(dir));
        }

        PrintMemory();
        return 0;
    }

    /// <summary>
    /// Cửa sổ test cho --selftest. "stubborn" huỷ mọi yêu cầu đóng — giả lập app đang hỏi "Lưu thay đổi?".
    /// </summary>
    private static int RunTestWindow(bool stubborn)
    {
        var app = new System.Windows.Application();
        var window = new System.Windows.Window
        {
            Title = stubborn ? "TaskLocker Test (stubborn)" : "TaskLocker Test",
            Width = 320,
            Height = 160,
            Content = new System.Windows.Controls.TextBlock
            {
                Text = stubborn ? "Cửa sổ test: từ chối đóng (giả lập hộp thoại lưu)" : "Cửa sổ test: đóng bình thường",
                Margin = new System.Windows.Thickness(16),
            },
        };
        if (stubborn)
        {
            window.Closing += (_, e) => e.Cancel = true;
        }

        return app.Run(window);
    }

    private static void PrintApps(IReadOnlyList<RunningApp> apps)
    {
        Console.WriteLine($"{"#",-3} {"Ứng dụng",-32} {"Exe",-26} {"Cửa sổ",6}  {"PID",-14} Quyền");
        Console.WriteLine(new string('-', 100));

        for (var i = 0; i < apps.Count; i++)
        {
            var app = apps[i];
            var access = app.Access switch
            {
                ProcessAccess.Accessible => "OK",
                ProcessAccess.RequiresElevation => "CẦN ADMIN",
                _ => "?",
            };

            Console.WriteLine(
                $"{i + 1,-3} {Truncate(app.DisplayName, 32),-32} {Truncate(app.ExecutableName, 26),-26} " +
                $"{app.Windows.Count,6}  {Truncate(string.Join(",", app.ProcessIds), 14),-14} {access}");

            foreach (var window in app.Windows)
            {
                var state = window.IsMinimized ? " [thu nhỏ]" : string.Empty;
                Console.WriteLine($"      └ 0x{window.Handle:X8} {Truncate(window.Title, 70)}{state}");
            }
        }
    }

    private static void PrintDiagnosis(RunningAppsService service)
    {
        var rows = service.Diagnose();

        Console.WriteLine($"{"Kết quả",-18} {"Exe",-28} {"Class",-34} Tiêu đề");
        Console.WriteLine(new string('-', 120));
        foreach (var (window, reason) in rows)
        {
            var verdict = reason == WindowRejectReason.None ? "✔ HIỂN THỊ" : $"✘ {reason}";
            Console.WriteLine(
                $"{verdict,-18} {Truncate(window.Process.ExecutableName, 28),-28} " +
                $"{Truncate(window.ClassName, 34),-34} {Truncate(window.Title, 50)}");
        }

        Console.WriteLine();
        Console.WriteLine($"{rows.Count} cửa sổ visible, {rows.Count(r => r.Reason == WindowRejectReason.None)} được chấp nhận.");
    }

    /// <summary>Quét toàn hệ thống như widget: đo thời gian từng bước, in tiến trình nền ứng viên và được bảo vệ.</summary>
    private static void PrintBackground(RunningAppsService service)
    {
        using var processSource = new TaskLocker.Platform.Windows.Processes.Win32ProcessSource();

        var sw = Stopwatch.StartNew();
        var processes = processSource.CaptureProcesses();
        Console.WriteLine($"CaptureProcesses: {processes.Count} tiến trình trong {sw.Elapsed.TotalMilliseconds:F1} ms");
        sw.Restart();
        processes = processSource.CaptureProcesses();
        Console.WriteLine($"CaptureProcesses lần 2 (có cache): {sw.Elapsed.TotalMilliseconds:F1} ms");
        var me = processes.Single(p => p.ProcessId == Environment.ProcessId);
        using (var parent = Process.GetProcessById(me.ParentProcessId))
        {
            Console.WriteLine($"Tự kiểm: {me.ExecutableName} session={me.SessionId} RAM riêng={me.WorkingSetBytes / 1048576.0:F1} MB, cha={parent.ProcessName} (pid {me.ParentProcessId}), console={me.IsConsoleApplication}");
        }

        sw.Restart();
        var tree = new ProcessTree(processes);
        var apps = service.GetRunningApps();
        using var self = Process.GetCurrentProcess();
        var verdicts = BackgroundTaskClassifier.Classify(tree, new BackgroundScanContext
        {
            OwnProcessId = Environment.ProcessId,
            OwnSessionId = self.SessionId,
            WindowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            LockedAppIds = new HashSet<string>(),
            OpenAppProcessIds = apps.SelectMany(a => a.ProcessIds).ToHashSet(),
        });
        Console.WriteLine($"Classify: {sw.Elapsed.TotalMilliseconds:F1} ms");
        Console.WriteLine();

        Console.WriteLine("ỨNG VIÊN DỌN NỀN:");
        foreach (var group in verdicts.Where(v => v.IsCandidate).GroupBy(v => v.Process.AppId).OrderByDescending(g => g.Sum(v => v.Process.WorkingSetBytes)))
        {
            var first = group.First().Process;
            Console.WriteLine($"  {first.ExecutableName,-34} x{group.Count(),-3} {group.Sum(v => v.Process.WorkingSetBytes) / 1048576.0,7:F0} MB  {first.ExecutablePath}");
        }

        Console.WriteLine();
        Console.WriteLine("ĐƯỢC BẢO VỆ (theo lý do):");
        foreach (var byReason in verdicts.Where(v => !v.IsCandidate).GroupBy(v => v.Protection).OrderBy(g => g.Key))
        {
            var names = byReason.Select(v => v.Process.ExecutableName).Distinct(StringComparer.OrdinalIgnoreCase).Take(12);
            Console.WriteLine($"  {byReason.Key,-18} {byReason.Count(),4}: {string.Join(", ", names)}");
        }

        sw.Restart();
        var provider = new Win32IconProvider();
        foreach (var group in verdicts.Where(v => v.IsCandidate).GroupBy(v => v.Process.AppId))
        {
            var p = group.First().Process;
            provider.GetIcon(p.AppId, p.ExecutablePath, [], 32);
            processSource.GetDescription(p.ExecutablePath!);
        }

        Console.WriteLine();
        Console.WriteLine($"Icon + mô tả cho ứng viên: {sw.Elapsed.TotalMilliseconds:F1} ms");
    }

    private static void Benchmark(RunningAppsService service)
    {
        service.GetRunningApps(); // warm-up: JIT + cache FileDescription

        const int runs = 20;
        var timings = new double[runs];
        for (var i = 0; i < runs; i++)
        {
            var sw = Stopwatch.StartNew();
            service.GetRunningApps();
            timings[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(timings);
        Console.WriteLine($"{runs} lần quét: min {timings[0]:F2} ms | median {timings[runs / 2]:F2} ms | max {timings[^1]:F2} ms");
        PrintMemory();
    }

    private static void ExportIcons(IReadOnlyList<RunningApp> apps, string directory)
    {
        Directory.CreateDirectory(directory);
        var provider = new Win32IconProvider();
        var stopwatch = Stopwatch.StartNew();
        var exported = 0;

        Console.WriteLine();
        foreach (var app in apps)
        {
            foreach (var size in new[] { 32, 48 })
            {
                var icon = provider.GetIcon(app, size);
                if (icon is null)
                {
                    Console.WriteLine($"  ! Không lấy được icon {size}px cho {app.ExecutableName}");
                    continue;
                }

                var file = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(app.AppId)}_{size}.png");
                SavePng(icon, file);
                exported++;
            }
        }

        Console.WriteLine($"Đã xuất {exported} icon vào {directory} trong {stopwatch.Elapsed.TotalMilliseconds:F1} ms.");
    }

    /// <summary>AppIcon (Pbgra32) → BitmapSource → PNG. Widget WPF sẽ dùng đúng BitmapSource.Create này.</summary>
    private static void SavePng(AppIcon icon, string file)
    {
        var bitmap = BitmapSource.Create(
            icon.Width, icon.Height, 96, 96, PixelFormats.Pbgra32, null, icon.Pixels, icon.Stride);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    private static void PrintMemory()
    {
        using var self = Process.GetCurrentProcess();
        Console.WriteLine($"RAM (working set) của Probe: {self.WorkingSet64 / 1024.0 / 1024.0:F1} MB");
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : string.Concat(value.AsSpan(0, max - 1), "…");
}

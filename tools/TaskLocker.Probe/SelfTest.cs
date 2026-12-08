using System.Diagnostics;
using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Filtering;
using TaskLocker.Core.Models;
using TaskLocker.Core.Services;
using TaskLocker.Platform.Windows.Processes;
using TaskLocker.Platform.Windows.SystemInfo;
using TaskLocker.Platform.Windows.Windowing;

namespace TaskLocker.Probe;

/// <summary>
/// Kiểm thử tích hợp với Win32 THẬT, chỉ trên các cửa sổ test do chính Probe sinh ra
/// (không bao giờ đụng vào app của người dùng).
/// </summary>
internal static class SelfTest
{
    private const string TestExe = "TaskLocker.Probe.exe";
    private static int _failures;

    public static async Task<int> RunAsync()
    {
        var exe = Environment.ProcessPath!;
        using var normal = Process.Start(exe, "--test-window normal")!;
        using var stubborn = Process.Start(exe, "--test-window stubborn")!;
        using var victim = Process.Start(exe, "--test-window normal")!;

        try
        {
            var source = new Win32WindowSource();
            var service = new RunningAppsService(source, new WindowFilter(new WindowFilterOptions { OwnProcessId = Environment.ProcessId }));
            var windows = await WaitForWindowsAsync(service, normal.Id, stubborn.Id, victim.Id);

            var locks = new LockService(new MemoryStore());
            var controller = new Win32ProcessController();
            var cleanup = new CleanupService(controller, new Win32SystemMemory(), locks);

            Console.WriteLine("1) Phát hiện cửa sổ test");
            Check("thấy đủ 3 cửa sổ test", windows.Count == 3);

            Console.WriteLine("2) Đóng an toàn (WM_CLOSE)");
            var report = await cleanup.CloseAppsAsync([windows[normal.Id], windows[stubborn.Id]], CloseMode.Graceful, TimeSpan.FromSeconds(3));
            normal.WaitForExit(2000);
            Check("cửa sổ thường đã đóng", report.Items[0].Outcome == CleanupOutcome.Closed && normal.HasExited);
            Check("cửa sổ 'hỏi lưu' được để nguyên (WaitingForUser), không bị kill",
                report.Items[1].Outcome == CleanupOutcome.WaitingForUser && !stubborn.HasExited);

            Console.WriteLine("3) App đang khóa không bao giờ bị đóng");
            locks.SetLocked(TestExe, true);
            report = await cleanup.CloseAppsAsync([windows[stubborn.Id]], CloseMode.Force, TimeSpan.FromSeconds(1));
            Check("Force Kill bị bỏ qua vì đang khóa", report.Items[0].Outcome == CleanupOutcome.Skipped && !stubborn.HasExited);
            locks.SetLocked(TestExe, false);

            Console.WriteLine("4) Chống kill nhầm khi PID bị tái sử dụng");
            Check("Kill với tên exe sai → NotFound, tiến trình còn sống",
                controller.Kill(victim.Id, "notepad.exe") == KillResult.NotFound && !victim.HasExited);

            Console.WriteLine("5) Force Kill");
            report = await cleanup.CloseAppsAsync([windows[stubborn.Id]], CloseMode.Force, TimeSpan.FromSeconds(1));
            stubborn.WaitForExit(2000);
            Check("cửa sổ cứng đầu bị kết thúc", report.Items[0].Outcome == CleanupOutcome.Closed && stubborn.HasExited);

            Console.WriteLine("6) Tiến trình nền: kill theo nhóm, kiểm tra tên");
            var group = new BackgroundGroup(TestExe, "Test", TestExe, exe,
                [new ProcessSnapshot(victim.Id, Environment.ProcessId, TestExe, exe, 1, 0, ProcessAccess.Accessible)],
                BackgroundProtection.None);
            report = await cleanup.KillBackgroundAsync([group]);
            victim.WaitForExit(2000);
            Check("tiến trình nền bị dừng", report.Items[0].Outcome == CleanupOutcome.Closed && victim.HasExited);

            Console.WriteLine("7) Tiến trình hệ thống không bao giờ bị kill");
            var explorerPid = Process.GetProcessesByName("explorer").FirstOrDefault()?.Id ?? 0;
            var explorerGroup = new BackgroundGroup("explorer.exe", "Explorer", "explorer.exe", null,
                [new ProcessSnapshot(explorerPid, 0, "explorer.exe", null, 1, 0, ProcessAccess.Accessible)],
                BackgroundProtection.None);
            report = await cleanup.KillBackgroundAsync([explorerGroup]);
            Check("explorer.exe bị từ chối kill", report.Items[0].Outcome == CleanupOutcome.Skipped);
        }
        finally
        {
            foreach (var p in new[] { normal, stubborn, victim })
            {
                if (!p.HasExited)
                {
                    p.Kill();
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "TẤT CẢ ĐẠT" : $"{_failures} KIỂM TRA THẤT BẠI");
        return _failures == 0 ? 0 : 1;
    }

    /// <summary>Tách mỗi tiến trình test thành một RunningApp riêng (cả 3 cùng exe nên bình thường bị gom chung).</summary>
    private static async Task<Dictionary<int, RunningApp>> WaitForWindowsAsync(RunningAppsService service, params int[] pids)
    {
        for (var i = 0; i < 100; i++)
        {
            var app = service.GetRunningApps().FirstOrDefault(a => a.AppId == AppIdentity.FromExecutableName(TestExe));
            var result = new Dictionary<int, RunningApp>();
            foreach (var pid in pids)
            {
                var windows = app?.Windows.Where(w => w.ProcessId == pid).ToList() ?? [];
                if (windows.Count > 0)
                {
                    result[pid] = app! with { Windows = windows, ProcessIds = [pid] };
                }
            }

            if (result.Count == pids.Length)
            {
                return result;
            }

            await Task.Delay(100);
        }

        return [];
    }

    private static void Check(string name, bool ok)
    {
        Console.WriteLine($"   {(ok ? "✔" : "✘")} {name}");
        if (!ok)
        {
            _failures++;
        }
    }

    private sealed class MemoryStore : ISettingsStore
    {
        public AppSettings Load() => new();
        public void Save(AppSettings settings) { }
    }
}

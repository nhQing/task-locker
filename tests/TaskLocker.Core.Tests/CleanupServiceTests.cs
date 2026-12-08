using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Filtering;
using TaskLocker.Core.Models;
using TaskLocker.Core.Services;
using static TaskLocker.Core.Tests.TestWindows;

namespace TaskLocker.Core.Tests;

public class CleanupServiceTests
{
    private static readonly CleanupTimings FastTimings = new(TimeSpan.FromMilliseconds(5), TimeSpan.Zero);

    private readonly FakeController _controller = new();
    private readonly LockService _locks = new(new MemorySettingsStore());

    private CleanupService CreateService() => new(_controller, new FakeMemory(), _locks, FastTimings);

    private static SystemScan Scan(params RunningApp[] apps) => new(
        apps,
        apps.ToDictionary(a => a.AppId, _ => 100L),
        [],
        [],
        new HashSet<string>(),
        DateTimeOffset.Now);

    [Fact]
    public void PlanApps_ExcludesLocked_AndSeparatesElevated()
    {
        _locks.SetLocked("code.exe", true);
        var elevated = App("cmd.exe", 3) with { Access = ProcessAccess.RequiresElevation };

        var plan = CreateService().PlanApps(Scan(App("chrome.exe", 1), App("code.exe", 2), elevated));

        Assert.Equal(["chrome.exe"], plan.Targets.Select(a => a.AppId));
        Assert.Equal(["cmd.exe"], plan.SkippedElevated.Select(a => a.AppId));
        Assert.Equal(100, plan.EstimatedBytes);
    }

    [Fact]
    public async Task GracefulClose_SendsWmCloseToEveryWindow_AndReportsClosed()
    {
        var app = App("chrome.exe", 1, 2);
        _controller.ClosesImmediately = true;

        var report = await CreateService().CloseAppsAsync([app], CloseMode.Graceful, TimeSpan.FromSeconds(1));

        Assert.Equal(2, _controller.CloseRequests.Count);
        Assert.Equal(CleanupOutcome.Closed, Assert.Single(report.Items).Outcome);
        Assert.Empty(_controller.Kills); // Graceful tuyệt đối không kill.
    }

    [Fact]
    public async Task GracefulClose_AppAskingToSave_IsReportedWaiting_NeverKilled()
    {
        _controller.ClosesImmediately = false; // App hiện hộp thoại "Lưu thay đổi?" và không đóng.

        var report = await CreateService().CloseAppsAsync([App("WINWORD.EXE", 1)], CloseMode.Graceful, TimeSpan.FromMilliseconds(50));

        Assert.Equal(CleanupOutcome.WaitingForUser, Assert.Single(report.Items).Outcome);
        Assert.Empty(_controller.Kills);
    }

    [Fact]
    public async Task LockedApp_IsSkipped_EvenIfLockedAfterPlanning()
    {
        var plan = CreateService().PlanApps(Scan(App("chrome.exe", 1)));
        _locks.SetLocked("chrome.exe", true); // Người dùng khóa trong lúc hộp xác nhận đang mở.

        var report = await CreateService().CloseAppsAsync(plan.Targets, CloseMode.Graceful, TimeSpan.FromSeconds(1));

        Assert.Equal(CleanupOutcome.Skipped, Assert.Single(report.Items).Outcome);
        Assert.Empty(_controller.CloseRequests);
    }

    [Fact]
    public async Task ForceClose_KillsEveryProcessWithExpectedName()
    {
        var report = await CreateService().CloseAppsAsync([App("hung.exe", 7, 8)], CloseMode.Force, TimeSpan.FromSeconds(1));

        Assert.Equal([(7, "hung.exe"), (8, "hung.exe")], _controller.Kills);
        Assert.Equal(CleanupOutcome.Closed, Assert.Single(report.Items).Outcome);
    }

    [Fact]
    public async Task CriticalProcess_IsNeverKilled()
    {
        var explorer = App("explorer.exe", 5);

        var report = await CreateService().CloseAppsAsync([explorer], CloseMode.Force, TimeSpan.FromSeconds(1));

        Assert.Empty(_controller.Kills);
        Assert.Equal(CleanupOutcome.Skipped, Assert.Single(report.Items).Outcome);
    }

    [Fact]
    public async Task AccessDenied_IsReported()
    {
        _controller.CloseResult = CloseRequestResult.AccessDenied;

        var report = await CreateService().CloseAppsAsync([App("admin.exe", 1)], CloseMode.Graceful, TimeSpan.FromSeconds(1));

        Assert.Equal(CleanupOutcome.AccessDenied, Assert.Single(report.Items).Outcome);
    }

    [Fact]
    public async Task KillBackground_SkipsLockedGroups()
    {
        _locks.SetLocked("onedrive.exe", true);
        var groups = new List<BackgroundGroup>
        {
            Group("zalo.exe", 10, 11),
            Group("onedrive.exe", 20),
        };

        var report = await CreateService().KillBackgroundAsync(groups);

        Assert.Equal([(10, "zalo.exe"), (11, "zalo.exe")], _controller.Kills);
        Assert.Equal(CleanupOutcome.Skipped, report.Items.Single(i => i.AppId == "onedrive.exe").Outcome);
    }

    private static BackgroundGroup Group(string exe, params int[] pids) => new(
        exe, exe, exe, $@"C:\Apps\{exe}", pids.Select(p => Process(p, exe)).ToList(), BackgroundProtection.None);

    private sealed class FakeController : IProcessController
    {
        public bool ClosesImmediately { get; set; } = true;
        public CloseRequestResult CloseResult { get; set; } = CloseRequestResult.Sent;
        public List<nint> CloseRequests { get; } = [];
        public List<(int, string)> Kills { get; } = [];

        public CloseRequestResult RequestClose(nint windowHandle)
        {
            CloseRequests.Add(windowHandle);
            return CloseResult;
        }

        public bool IsWindowOpen(nint windowHandle) => !ClosesImmediately;

        public KillResult Kill(int processId, string expectedExecutableName)
        {
            Kills.Add((processId, expectedExecutableName));
            return KillResult.Killed;
        }
    }

    private sealed class FakeMemory : ISystemMemory
    {
        public long AvailablePhysicalBytes => 1_000;
        public long TotalPhysicalBytes => 10_000;
    }
}

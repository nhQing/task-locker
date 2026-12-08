using System.Diagnostics;
using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Filtering;
using TaskLocker.Core.Models;

namespace TaskLocker.Core.Services;

public enum CloseMode
{
    /// <summary>Gửi WM_CLOSE — app được phép hỏi lưu dữ liệu. Mặc định.</summary>
    Graceful,

    /// <summary>TerminateProcess — dành cho app bị treo. Mất dữ liệu chưa lưu.</summary>
    Force,
}

public enum CleanupOutcome
{
    Closed,

    /// <summary>App vẫn mở sau thời gian chờ — thường đang hiện hộp thoại "Lưu thay đổi?".</summary>
    WaitingForUser,

    /// <summary>Bỏ qua (đang khóa, hoặc là tiến trình hệ thống).</summary>
    Skipped,

    /// <summary>Không đủ quyền (app chạy Admin).</summary>
    AccessDenied,

    Failed,
}

public sealed record CleanupItemResult(string AppId, string DisplayName, CleanupOutcome Outcome);

public sealed record CleanupReport(IReadOnlyList<CleanupItemResult> Items, long MemoryFreedBytes)
{
    public int Count(CleanupOutcome outcome) => Items.Count(i => i.Outcome == outcome);
}

/// <summary>Kế hoạch dọn dẹp — hiển thị cho người dùng xác nhận trước khi chạy.</summary>
public sealed record AppCleanupPlan(
    IReadOnlyList<RunningApp> Targets,
    IReadOnlyList<RunningApp> SkippedElevated,
    long EstimatedBytes);

public sealed record BackgroundCleanupPlan(IReadOnlyList<BackgroundGroup> Targets, long EstimatedBytes);

public sealed record CleanupTimings(TimeSpan PollInterval, TimeSpan MemorySettleDelay)
{
    public static CleanupTimings Default { get; } = new(TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(900));
}

/// <summary>
/// Use case "Dọn dẹp": đóng app chưa khóa và/hoặc kết thúc tiến trình nền.
/// Mọi đường thực thi đều kiểm tra lại trạng thái khóa NGAY TRƯỚC khi hành động,
/// vì người dùng có thể khóa thêm app trong lúc hộp thoại xác nhận đang mở.
/// </summary>
public sealed class CleanupService
{
    private readonly IProcessController _controller;
    private readonly ISystemMemory _memory;
    private readonly LockService _locks;
    private readonly CleanupTimings _timings;

    public CleanupService(IProcessController controller, ISystemMemory memory, LockService locks, CleanupTimings? timings = null)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(locks);
        _controller = controller;
        _memory = memory;
        _locks = locks;
        _timings = timings ?? CleanupTimings.Default;
    }

    public AppCleanupPlan PlanApps(SystemScan scan)
    {
        ArgumentNullException.ThrowIfNull(scan);

        var unlocked = scan.Apps.Where(a => !_locks.IsLocked(a.AppId)).ToList();
        var targets = unlocked.Where(a => !a.RequiresElevation).ToList();
        var skipped = unlocked.Where(a => a.RequiresElevation).ToList();
        var estimate = targets.Sum(a => scan.AppMemoryBytes.GetValueOrDefault(a.AppId));
        return new AppCleanupPlan(targets, skipped, estimate);
    }

    public BackgroundCleanupPlan PlanBackground(SystemScan scan)
    {
        ArgumentNullException.ThrowIfNull(scan);

        var targets = scan.BackgroundCandidates.Where(g => !_locks.IsLocked(g.AppId)).ToList();
        return new BackgroundCleanupPlan(targets, targets.Sum(g => g.WorkingSetBytes));
    }

    /// <summary>Đóng các app. Graceful: chờ tối đa <paramref name="timeout"/> để app tự đóng.</summary>
    public async Task<CleanupReport> CloseAppsAsync(
        IReadOnlyList<RunningApp> apps, CloseMode mode, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(apps);

        var memoryBefore = _memory.AvailablePhysicalBytes;
        var results = new List<CleanupItemResult>();
        var pending = new List<(RunningApp App, List<nint> Windows)>();

        foreach (var app in apps)
        {
            if (_locks.IsLocked(app.AppId) || SystemCatalog.CriticalProcesses.Contains(app.ExecutableName))
            {
                results.Add(Result(app, CleanupOutcome.Skipped));
                continue;
            }

            if (mode == CloseMode.Force)
            {
                results.Add(Result(app, KillAll(app.ProcessIds.Select(pid => (pid, app.ExecutableName)))));
                continue;
            }

            var sent = new List<nint>();
            var denied = false;
            foreach (var window in app.Windows)
            {
                switch (_controller.RequestClose(window.Handle))
                {
                    case CloseRequestResult.Sent:
                        sent.Add(window.Handle);
                        break;
                    case CloseRequestResult.AccessDenied:
                        denied = true;
                        break;
                }
            }

            if (sent.Count > 0)
            {
                pending.Add((app, sent));
            }
            else
            {
                results.Add(Result(app, denied ? CleanupOutcome.AccessDenied : CleanupOutcome.Closed));
            }
        }

        // Chờ các app tự đóng. App nào còn cửa sổ sau timeout = đang hỏi người dùng (lưu file...).
        // Tuyệt đối KHÔNG tự leo thang sang kill: đó chính là dữ liệu người dùng cần bảo vệ.
        var stopwatch = Stopwatch.StartNew();
        while (pending.Count > 0 && stopwatch.Elapsed < timeout)
        {
            await Task.Delay(_timings.PollInterval, cancellationToken).ConfigureAwait(false);
            pending.RemoveAll(p =>
            {
                p.Windows.RemoveAll(h => !_controller.IsWindowOpen(h));
                if (p.Windows.Count > 0)
                {
                    return false;
                }

                results.Add(Result(p.App, CleanupOutcome.Closed));
                return true;
            });
        }

        results.AddRange(pending.Select(p => Result(p.App, CleanupOutcome.WaitingForUser)));
        return new CleanupReport(results, await MeasureFreedAsync(memoryBefore, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Kết thúc các nhóm tiến trình nền.</summary>
    public async Task<CleanupReport> KillBackgroundAsync(
        IReadOnlyList<BackgroundGroup> groups, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(groups);

        var memoryBefore = _memory.AvailablePhysicalBytes;
        var results = new List<CleanupItemResult>();

        foreach (var group in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var outcome = _locks.IsLocked(group.AppId) || SystemCatalog.CriticalProcesses.Contains(group.ExecutableName)
                ? CleanupOutcome.Skipped
                : KillAll(group.Processes.Select(p => (p.ProcessId, p.ExecutableName)));
            results.Add(new CleanupItemResult(group.AppId, group.DisplayName, outcome));
        }

        return new CleanupReport(results, await MeasureFreedAsync(memoryBefore, cancellationToken).ConfigureAwait(false));
    }

    private CleanupOutcome KillAll(IEnumerable<(int Pid, string ExecutableName)> processes)
    {
        var denied = false;
        var failed = false;
        foreach (var (pid, exe) in processes)
        {
            switch (_controller.Kill(pid, exe))
            {
                case KillResult.AccessDenied:
                    denied = true;
                    break;
                case KillResult.Failed:
                    failed = true;
                    break;
            }
        }

        return denied ? CleanupOutcome.AccessDenied : failed ? CleanupOutcome.Failed : CleanupOutcome.Closed;
    }

    /// <summary>
    /// RAM giải phóng thực tế = RAM khả dụng tăng thêm. Chờ một chút để Windows thu hồi trang nhớ.
    /// Có thể lệch do các app khác cùng lúc cấp phát bộ nhớ — đây là số đo, không phải ước tính.
    /// </summary>
    private async Task<long> MeasureFreedAsync(long before, CancellationToken cancellationToken)
    {
        await Task.Delay(_timings.MemorySettleDelay, cancellationToken).ConfigureAwait(false);
        return Math.Max(0, _memory.AvailablePhysicalBytes - before);
    }

    private static CleanupItemResult Result(RunningApp app, CleanupOutcome outcome) =>
        new(app.AppId, app.DisplayName, outcome);
}

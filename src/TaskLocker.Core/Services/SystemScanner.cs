using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Filtering;
using TaskLocker.Core.Models;

namespace TaskLocker.Core.Services;

/// <summary>Một nhóm tiến trình nền cùng file exe (ví dụ 8 tiến trình msedgewebview2.exe).</summary>
public sealed record BackgroundGroup(
    string AppId,
    string DisplayName,
    string ExecutableName,
    string? ExecutablePath,
    IReadOnlyList<ProcessSnapshot> Processes,
    BackgroundProtection Protection)
{
    public long WorkingSetBytes => Processes.Sum(p => p.WorkingSetBytes);
}

/// <summary>Kết quả một lần quét toàn hệ thống.</summary>
public sealed record SystemScan(
    IReadOnlyList<RunningApp> Apps,
    IReadOnlyDictionary<string, long> AppMemoryBytes,
    IReadOnlyList<BackgroundGroup> BackgroundCandidates,
    IReadOnlyList<BackgroundGroup> ProtectedBackground,
    IReadOnlySet<string> LockedAppIds,
    DateTimeOffset Timestamp);

public sealed record SystemScannerOptions
{
    public required int OwnProcessId { get; init; }
    public required int OwnSessionId { get; init; }
    public required string WindowsDirectory { get; init; }
}

/// <summary>
/// Quét cửa sổ + tiến trình một lượt, gộp thành <see cref="SystemScan"/> cho UI và CleanupService.
/// </summary>
public sealed class SystemScanner
{
    private readonly RunningAppsService _apps;
    private readonly IProcessSource _processes;
    private readonly LockService _locks;
    private readonly SystemScannerOptions _options;

    public SystemScanner(RunningAppsService apps, IProcessSource processes, LockService locks, SystemScannerOptions options)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(locks);
        ArgumentNullException.ThrowIfNull(options);
        _apps = apps;
        _processes = processes;
        _locks = locks;
        _options = options;
    }

    public SystemScan Scan()
    {
        var apps = _apps.GetRunningApps();
        var tree = new ProcessTree(_processes.CaptureProcesses());
        var locked = _locks.GetLockedAppIds();

        // RAM của một app = tiến trình có cửa sổ + toàn bộ con cháu (renderer Chrome, terminal trong IDE...).
        var appMemory = apps.ToDictionary(
            a => a.AppId,
            a => tree.SumWorkingSet(tree.DescendantsAndSelf(a.ProcessIds)),
            StringComparer.Ordinal);

        var verdicts = BackgroundTaskClassifier.Classify(tree, new BackgroundScanContext
        {
            OwnProcessId = _options.OwnProcessId,
            OwnSessionId = _options.OwnSessionId,
            WindowsDirectory = _options.WindowsDirectory,
            LockedAppIds = locked,
            OpenAppProcessIds = apps.SelectMany(a => a.ProcessIds).ToHashSet(),
            IncludeConsolePrograms = _locks.Settings.BackgroundIncludeConsolePrograms,
        });

        var candidates = Group(verdicts.Where(v => v.IsCandidate), withDescription: true);

        // Chỉ liệt kê tiến trình được bảo vệ "đáng quan tâm" của người dùng — bỏ dịch vụ session khác
        // và linh kiện Windows (hàng trăm dòng, không giúp ích gì).
        var protectedGroups = Group(
            verdicts.Where(v => v.Protection is not (BackgroundProtection.None or BackgroundProtection.OtherSession
                or BackgroundProtection.WindowsComponent or BackgroundProtection.OpenApp)),
            withDescription: false);

        return new SystemScan(apps, appMemory, candidates, protectedGroups, locked, DateTimeOffset.Now);
    }

    private List<BackgroundGroup> Group(IEnumerable<BackgroundVerdict> verdicts, bool withDescription) =>
        verdicts
            .GroupBy(v => v.Process.AppId, StringComparer.Ordinal)
            .Select(g =>
            {
                var processes = g.Select(v => v.Process).ToList();
                var first = processes[0];
                var path = processes.Select(p => p.ExecutablePath).FirstOrDefault(p => p is not null);
                var description = withDescription && path is not null ? _processes.GetDescription(path) : null;
                return new BackgroundGroup(
                    g.Key,
                    description ?? Path.GetFileNameWithoutExtension(first.ExecutableName),
                    first.ExecutableName,
                    path,
                    processes,
                    g.Min(v => v.Protection));
            })
            .OrderByDescending(g => g.WorkingSetBytes)
            .ToList();
}

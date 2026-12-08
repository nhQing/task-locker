using TaskLocker.Core.Models;
using TaskLocker.Core.Services;

namespace TaskLocker.Core.Filtering;

/// <summary>Lý do một tiến trình nền được bảo vệ (không bị dọn).</summary>
public enum BackgroundProtection
{
    /// <summary>Không được bảo vệ → ứng viên để dọn.</summary>
    None = 0,
    Self,
    /// <summary>Tiến trình cha/ông của TaskLocker (terminal đã mở TaskLocker...).</summary>
    AncestorOfSelf,
    /// <summary>Thuộc session khác (dịch vụ Windows ở session 0, người dùng khác).</summary>
    OtherSession,
    /// <summary>Có trong danh mục hệ thống/driver/bộ gõ/hạ tầng, hoặc nằm trong thư mục được bảo vệ.</summary>
    SystemProcess,
    /// <summary>File exe nằm trong thư mục Windows.</summary>
    WindowsComponent,
    /// <summary>Không có quyền (chạy Admin, protected process...).</summary>
    NoAccess,
    /// <summary>App đang được khóa.</summary>
    Locked,
    /// <summary>Tiến trình đang có cửa sổ ứng dụng (thuộc tab Ứng dụng, không phải "nền").</summary>
    OpenApp,
    /// <summary>Tiến trình con của một app đang khóa.</summary>
    ChildOfLockedApp,
    /// <summary>Tiến trình con của một app đang mở (helper, terminal trong IDE...).</summary>
    ChildOfOpenApp,
    /// <summary>Tiến trình con của một thành phần hệ thống (ví dụ WebView2 của Widgets/Search).</summary>
    ChildOfSystem,
    /// <summary>Chương trình dòng lệnh (node, python, dotnet, bash...) — thường là dev server/tác vụ người dùng tự chạy.</summary>
    ConsoleProgram,
}

public sealed record BackgroundVerdict(ProcessSnapshot Process, BackgroundProtection Protection)
{
    public bool IsCandidate => Protection == BackgroundProtection.None;
}

public sealed record BackgroundScanContext
{
    public required int OwnProcessId { get; init; }
    public required int OwnSessionId { get; init; }

    /// <summary>Ví dụ "C:\Windows".</summary>
    public required string WindowsDirectory { get; init; }

    public required IReadOnlySet<string> LockedAppIds { get; init; }

    /// <summary>PID đang sở hữu cửa sổ ứng dụng người dùng (đã qua WindowFilter).</summary>
    public required IReadOnlySet<int> OpenAppProcessIds { get; init; }

    /// <summary>Cho phép dọn cả chương trình dòng lệnh. Mặc định false.</summary>
    public bool IncludeConsolePrograms { get; init; }

    public IReadOnlySet<string> ProtectedProcesses { get; init; } = SystemCatalog.BackgroundProtectedProcesses;
}

/// <summary>
/// Phân loại tiến trình nền: cái nào được bảo vệ (và vì sao), cái nào được phép dọn.
/// Nguyên tắc: thà bỏ sót còn hơn kill nhầm — mọi điều kiện nghi ngờ đều nghiêng về bảo vệ.
/// </summary>
public static class BackgroundTaskClassifier
{
    public static IReadOnlyList<BackgroundVerdict> Classify(ProcessTree tree, BackgroundScanContext context)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(context);

        var evaluator = new Evaluator(tree, context);
        return tree.All.Select(p => new BackgroundVerdict(p, evaluator.Evaluate(p))).ToList();
    }

    private sealed class Evaluator(ProcessTree tree, BackgroundScanContext context)
    {
        private readonly HashSet<int> _selfAncestors = tree.Ancestors(context.OwnProcessId).Select(p => p.ProcessId).ToHashSet();
        private readonly string _windowsPrefix = context.WindowsDirectory.TrimEnd('\\') + "\\";
        private readonly Dictionary<int, bool> _systemListed = [];

        public BackgroundProtection Evaluate(ProcessSnapshot process)
        {
            if (process.ProcessId == context.OwnProcessId)
            {
                return BackgroundProtection.Self;
            }

            if (_selfAncestors.Contains(process.ProcessId))
            {
                return BackgroundProtection.AncestorOfSelf;
            }

            if (process.SessionId != context.OwnSessionId)
            {
                return BackgroundProtection.OtherSession;
            }

            if (IsSystemListed(process))
            {
                return BackgroundProtection.SystemProcess;
            }

            if (IsInWindowsDirectory(process))
            {
                return BackgroundProtection.WindowsComponent;
            }

            if (process.Access != ProcessAccess.Accessible || process.ExecutablePath is null)
            {
                return BackgroundProtection.NoAccess;
            }

            if (context.LockedAppIds.Contains(process.AppId))
            {
                return BackgroundProtection.Locked;
            }

            if (context.OpenAppProcessIds.Contains(process.ProcessId))
            {
                return BackgroundProtection.OpenApp;
            }

            if (EvaluateAncestors(process) is { } inherited)
            {
                return inherited;
            }

            if (process.IsConsoleApplication && !context.IncludeConsolePrograms)
            {
                return BackgroundProtection.ConsoleProgram;
            }

            return BackgroundProtection.None;
        }

        /// <summary>
        /// Đi ngược chuỗi cha. App khóa/app đang mở bảo vệ toàn bộ con cháu. Thành phần hệ thống cũng vậy,
        /// NHƯNG chỉ tới "trình khởi chạy" (explorer, cmd...) — con của explorer là app người dùng tự mở.
        /// </summary>
        private BackgroundProtection? EvaluateAncestors(ProcessSnapshot process)
        {
            var passedLauncher = false;
            foreach (var ancestor in tree.Ancestors(process.ProcessId))
            {
                if (context.LockedAppIds.Contains(ancestor.AppId))
                {
                    return BackgroundProtection.ChildOfLockedApp;
                }

                if (context.OpenAppProcessIds.Contains(ancestor.ProcessId))
                {
                    return BackgroundProtection.ChildOfOpenApp;
                }

                if (passedLauncher || ancestor.SessionId != context.OwnSessionId)
                {
                    continue;
                }

                if (SystemCatalog.LauncherProcesses.Contains(ancestor.ExecutableName))
                {
                    passedLauncher = true;
                }
                else if (IsSystemListed(ancestor) || IsInWindowsDirectory(ancestor))
                {
                    return BackgroundProtection.ChildOfSystem;
                }
            }

            return null;
        }

        /// <summary>Có memo: một tiến trình thường được hỏi nhiều lần (với tư cách tổ tiên của tiến trình khác).</summary>
        private bool IsSystemListed(ProcessSnapshot process)
        {
            if (!_systemListed.TryGetValue(process.ProcessId, out var listed))
            {
                listed = context.ProtectedProcesses.Contains(process.ExecutableName)
                    || SystemCatalog.CriticalProcesses.Contains(process.ExecutableName)
                    || SystemCatalog.IsInProtectedDirectory(process.ExecutablePath);
                _systemListed[process.ProcessId] = listed;
            }

            return listed;
        }

        private bool IsInWindowsDirectory(ProcessSnapshot process) =>
            process.ExecutablePath is { } path && path.StartsWith(_windowsPrefix, StringComparison.OrdinalIgnoreCase);
    }
}

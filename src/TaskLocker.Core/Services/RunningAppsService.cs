using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Filtering;
using TaskLocker.Core.Models;

namespace TaskLocker.Core.Services;

/// <summary>Kết quả chẩn đoán cho một cửa sổ (dùng cho tool debug).</summary>
public sealed record WindowDiagnosis(WindowSnapshot Window, WindowRejectReason Reason);

/// <summary>
/// Use case chính của bước 1: "Liệt kê các ứng dụng người dùng đang mở".
/// Kết hợp nguồn cửa sổ (Platform) + bộ lọc + gom nhóm theo ứng dụng.
/// </summary>
public sealed class RunningAppsService
{
    private readonly IWindowSource _source;
    private readonly WindowFilter _filter;

    public RunningAppsService(IWindowSource source, WindowFilter filter)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(filter);
        _source = source;
        _filter = filter;
    }

    /// <summary>Danh sách app đang mở, thứ tự giống Alt+Tab (app dùng gần nhất trước).</summary>
    public IReadOnlyList<RunningApp> GetRunningApps()
    {
        var accepted = _source.CaptureTopLevelWindows().Where(_filter.IsUserAppWindow);
        return RunningAppGrouper.Group(accepted);
    }

    /// <summary>Tất cả cửa sổ kèm lý do bị loại — phục vụ debug bộ lọc.</summary>
    public IReadOnlyList<WindowDiagnosis> Diagnose() =>
        _source.CaptureTopLevelWindows()
               .Select(w => new WindowDiagnosis(w, _filter.Evaluate(w)))
               .ToList();
}

/// <summary>
/// Gom các cửa sổ đã lọc thành các <see cref="RunningApp"/> theo <see cref="AppIdentity"/>.
/// </summary>
public static class RunningAppGrouper
{
    /// <param name="windows">Cửa sổ ĐÃ lọc, theo Z-order.</param>
    public static IReadOnlyList<RunningApp> Group(IEnumerable<WindowSnapshot> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);

        // Dictionary để tra cứu + List để giữ thứ tự xuất hiện đầu tiên (= Z-order của cửa sổ cao nhất).
        var builders = new Dictionary<string, Builder>(StringComparer.Ordinal);
        var order = new List<Builder>();

        foreach (var window in windows)
        {
            var appId = AppIdentity.FromExecutableName(window.Process.ExecutableName);
            if (!builders.TryGetValue(appId, out var builder))
            {
                builder = new Builder(appId);
                builders.Add(appId, builder);
                order.Add(builder);
            }

            builder.Add(window);
        }

        return order.Select(b => b.Build()).ToList();
    }

    private sealed class Builder(string appId)
    {
        private readonly List<WindowSnapshot> _windows = [];

        public void Add(WindowSnapshot window) => _windows.Add(window);

        public RunningApp Build()
        {
            var first = _windows[0];

            // Ưu tiên FileDescription ("Google Chrome") hơn tên exe ("chrome").
            var description = _windows
                .Select(w => w.Process.Description)
                .FirstOrDefault(d => !string.IsNullOrWhiteSpace(d));
            var displayName = description ?? Path.GetFileNameWithoutExtension(first.Process.ExecutableName);

            var path = _windows.Select(w => w.Process.ExecutablePath).FirstOrDefault(p => p is not null);

            return new RunningApp(
                AppId: appId,
                DisplayName: displayName,
                ExecutableName: first.Process.ExecutableName,
                ExecutablePath: path,
                Windows: _windows.Select(w => new AppWindow(w.Handle, w.Title, w.Process.ProcessId, w.IsMinimized)).ToList(),
                ProcessIds: _windows.Select(w => w.Process.ProcessId).Distinct().ToList(),
                Access: WorstAccess(_windows.Select(w => w.Process.Access)));
        }

        /// <summary>Lấy mức quyền "tệ nhất": RequiresElevation > Unknown > Accessible.</summary>
        private static ProcessAccess WorstAccess(IEnumerable<ProcessAccess> values)
        {
            var result = ProcessAccess.Accessible;
            foreach (var value in values)
            {
                if (value == ProcessAccess.RequiresElevation)
                {
                    return ProcessAccess.RequiresElevation;
                }

                if (value == ProcessAccess.Unknown)
                {
                    result = ProcessAccess.Unknown;
                }
            }

            return result;
        }
    }
}

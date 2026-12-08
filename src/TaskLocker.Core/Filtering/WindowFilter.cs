using TaskLocker.Core.Models;

namespace TaskLocker.Core.Filtering;

/// <summary>Lý do một cửa sổ bị loại (dùng cho chẩn đoán / chế độ debug).</summary>
public enum WindowRejectReason
{
    None = 0,
    NotVisible,
    Cloaked,
    EmptyTitle,
    OwnProcess,
    ShellWindowClass,
    ToolWindow,
    OwnedWindow,
    NoActivate,
    SystemProcess,
}

/// <summary>Cấu hình bộ lọc.</summary>
public sealed record WindowFilterOptions
{
    /// <summary>PID của chính TaskLocker — không bao giờ tự liệt kê/tự đóng mình.</summary>
    public required int OwnProcessId { get; init; }

    public IReadOnlySet<string> ExcludedProcesses { get; init; } = SystemCatalog.ExcludedProcesses;

    public IReadOnlySet<string> ExcludedWindowClasses { get; init; } = SystemCatalog.ExcludedWindowClasses;
}

/// <summary>
/// Quyết định một cửa sổ top-level có phải "ứng dụng người dùng" hay không.
/// Logic mô phỏng cách Windows chọn cửa sổ cho taskbar/Alt+Tab:
/// cửa sổ hiển thị, không bị DWM che, không phải tool window, không có owner
/// (trừ khi có WS_EX_APPWINDOW ép hiển thị), và không thuộc tiến trình hệ thống.
/// </summary>
public sealed class WindowFilter
{
    private readonly WindowFilterOptions _options;

    public WindowFilter(WindowFilterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public bool IsUserAppWindow(WindowSnapshot window) => Evaluate(window) == WindowRejectReason.None;

    /// <summary>
    /// Trả về lý do loại bỏ đầu tiên, hoặc <see cref="WindowRejectReason.None"/> nếu cửa sổ hợp lệ.
    /// Thứ tự kiểm tra: rẻ → đắt, và chắc chắn → heuristic.
    /// </summary>
    public WindowRejectReason Evaluate(WindowSnapshot window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!window.IsVisible)
        {
            return WindowRejectReason.NotVisible;
        }

        // Cửa sổ bị cloak vẫn "visible" theo WS_VISIBLE nhưng người dùng không nhìn thấy:
        // app UWP đã suspend, cửa sổ nền của Settings/Store... Đây là bộ lọc quan trọng nhất
        // để loại "app ma". Hạn chế đã biết: cửa sổ trên Virtual Desktop khác cũng bị cloak.
        if (window.IsCloaked)
        {
            return WindowRejectReason.Cloaked;
        }

        if (window.Process.ProcessId == _options.OwnProcessId)
        {
            return WindowRejectReason.OwnProcess;
        }

        if (_options.ExcludedWindowClasses.Contains(window.ClassName))
        {
            return WindowRejectReason.ShellWindowClass;
        }

        if (_options.ExcludedProcesses.Contains(window.Process.ExecutableName))
        {
            return WindowRejectReason.SystemProcess;
        }

        // WS_EX_APPWINDOW là tín hiệu rõ ràng "hãy hiện tôi trên taskbar" → ưu tiên hơn các heuristic dưới.
        if (!window.IsAppWindow)
        {
            if (window.IsToolWindow)
            {
                return WindowRejectReason.ToolWindow;
            }

            // Cửa sổ có owner = dialog/popup của một cửa sổ chính khác; cửa sổ chính đã đại diện cho app.
            if (window.HasOwner)
            {
                return WindowRejectReason.OwnedWindow;
            }

            if (window.IsNoActivate)
            {
                return WindowRejectReason.NoActivate;
            }
        }

        if (string.IsNullOrWhiteSpace(window.Title))
        {
            return WindowRejectReason.EmptyTitle;
        }

        return WindowRejectReason.None;
    }
}

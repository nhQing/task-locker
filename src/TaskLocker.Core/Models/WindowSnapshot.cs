namespace TaskLocker.Core.Models;

/// <summary>
/// Ảnh chụp "thô" của một cửa sổ top-level tại một thời điểm, do tầng Platform cung cấp.
/// Các cờ ở đây đã được dịch từ window style Win32 sang ngữ nghĩa thuần để Core
/// có thể quyết định lọc mà không cần biết hằng số Win32.
/// </summary>
public sealed record WindowSnapshot
{
    /// <summary>HWND của cửa sổ (dạng số).</summary>
    public required nint Handle { get; init; }

    public required string Title { get; init; }

    /// <summary>Tên window class, ví dụ "Chrome_WidgetWin_1", "ApplicationFrameWindow".</summary>
    public required string ClassName { get; init; }

    public required ProcessDetails Process { get; init; }

    /// <summary>WS_VISIBLE.</summary>
    public bool IsVisible { get; init; }

    /// <summary>
    /// DWM đang "che" cửa sổ (DWMWA_CLOAKED): app UWP bị suspend, cửa sổ nền của shell,
    /// hoặc cửa sổ nằm trên một Virtual Desktop khác.
    /// </summary>
    public bool IsCloaked { get; init; }

    public bool IsMinimized { get; init; }

    /// <summary>Có owner window (thường là dialog/popup con, không phải cửa sổ chính).</summary>
    public bool HasOwner { get; init; }

    /// <summary>WS_EX_TOOLWINDOW: cửa sổ công cụ, không xuất hiện trên taskbar.</summary>
    public bool IsToolWindow { get; init; }

    /// <summary>WS_EX_APPWINDOW: ép cửa sổ luôn xuất hiện trên taskbar.</summary>
    public bool IsAppWindow { get; init; }

    /// <summary>WS_EX_NOACTIVATE: cửa sổ không nhận focus (overlay, OSD...).</summary>
    public bool IsNoActivate { get; init; }

    /// <summary>Cửa sổ là khung ApplicationFrameHost của một app UWP và PID đã được phân giải.</summary>
    public bool IsHostedByFrame { get; init; }
}

namespace TaskLocker.Core.Models;

/// <summary>
/// Mức độ TaskLocker có thể điều khiển một tiến trình.
/// </summary>
public enum ProcessAccess
{
    /// <summary>Không xác định được (tiến trình vừa thoát, protected process...).</summary>
    Unknown = 0,

    /// <summary>Cùng mức quyền với TaskLocker: gửi WM_CLOSE / TerminateProcess được.</summary>
    Accessible = 1,

    /// <summary>
    /// Tiến trình chạy quyền Admin (High Integrity) trong khi TaskLocker chạy quyền thường.
    /// Do UIPI (User Interface Privilege Isolation), Windows sẽ chặn WM_CLOSE và TerminateProcess
    /// từ tiến trình quyền thấp hơn → UI cần hiển thị cảnh báo "cần quyền Admin".
    /// </summary>
    RequiresElevation = 2,
}

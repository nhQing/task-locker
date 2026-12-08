namespace TaskLocker.Core.Models;

/// <summary>
/// Một cửa sổ thuộc về <see cref="RunningApp"/>.
/// </summary>
public sealed record AppWindow(nint Handle, string Title, int ProcessId, bool IsMinimized);

/// <summary>
/// Một ứng dụng người dùng đang mở — đơn vị hiển thị trên widget và đơn vị để khóa.
/// Mọi cửa sổ cùng một file thực thi (Chrome nhiều cửa sổ, VS Code nhiều workspace)
/// được gom về một <see cref="RunningApp"/>.
/// </summary>
/// <param name="AppId">Khóa định danh ổn định để lưu trạng thái khóa (xem <see cref="AppIdentity"/>).</param>
/// <param name="DisplayName">Tên hiển thị thân thiện.</param>
/// <param name="ExecutableName">Tên file thực thi.</param>
/// <param name="ExecutablePath">Đường dẫn đầy đủ (có thể null).</param>
/// <param name="Windows">Các cửa sổ theo thứ tự Z-order (trên cùng trước).</param>
/// <param name="ProcessIds">Các PID sở hữu cửa sổ.</param>
/// <param name="Access">Mức quyền điều khiển tệ nhất trong số các tiến trình.</param>
public sealed record RunningApp(
    string AppId,
    string DisplayName,
    string ExecutableName,
    string? ExecutablePath,
    IReadOnlyList<AppWindow> Windows,
    IReadOnlyList<int> ProcessIds,
    ProcessAccess Access)
{
    public bool RequiresElevation => Access == ProcessAccess.RequiresElevation;
}

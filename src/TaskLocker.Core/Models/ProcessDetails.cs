namespace TaskLocker.Core.Models;

/// <summary>
/// Thông tin tiến trình sở hữu một cửa sổ.
/// </summary>
/// <param name="ProcessId">PID thật (với app UWP đã được phân giải ra khỏi ApplicationFrameHost).</param>
/// <param name="ExecutableName">Tên file thực thi, ví dụ "chrome.exe".</param>
/// <param name="ExecutablePath">Đường dẫn đầy đủ; null nếu không đọc được (protected process...).</param>
/// <param name="Description">FileDescription trong version resource, ví dụ "Google Chrome".</param>
/// <param name="Access">TaskLocker có điều khiển được tiến trình này không.</param>
public sealed record ProcessDetails(
    int ProcessId,
    string ExecutableName,
    string? ExecutablePath,
    string? Description,
    ProcessAccess Access);

namespace TaskLocker.Core.Models;

/// <summary>
/// Ảnh chụp một tiến trình bất kỳ (có hoặc không có cửa sổ) — dùng cho tính năng dọn tiến trình nền
/// và ước tính RAM.
/// </summary>
/// <param name="ProcessId">PID.</param>
/// <param name="ParentProcessId">PID tiến trình cha lúc nó được tạo (có thể đã chết / bị tái sử dụng).</param>
/// <param name="ExecutableName">Tên file thực thi, ví dụ "Discord.exe".</param>
/// <param name="ExecutablePath">Đường dẫn đầy đủ; null nếu không đọc được.</param>
/// <param name="SessionId">Session Windows. Session 0 = dịch vụ hệ thống.</param>
/// <param name="WorkingSetBytes">RAM riêng đang chiếm (private working set — cột "Bộ nhớ" của Task Manager).</param>
/// <param name="Access">TaskLocker có quyền điều khiển tiến trình này không.</param>
/// <param name="IsConsoleApplication">File exe thuộc subsystem console (node, python, dotnet, bash...).</param>
public sealed record ProcessSnapshot(
    int ProcessId,
    int ParentProcessId,
    string ExecutableName,
    string? ExecutablePath,
    int SessionId,
    long WorkingSetBytes,
    ProcessAccess Access,
    bool IsConsoleApplication = false)
{
    public string AppId => AppIdentity.FromExecutableName(ExecutableName);
}

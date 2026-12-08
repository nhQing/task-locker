using TaskLocker.Core.Models;

namespace TaskLocker.Core.Abstractions;

/// <summary>Nguồn danh sách tiến trình của hệ thống.</summary>
public interface IProcessSource
{
    /// <summary>Chụp mọi tiến trình đang chạy (mọi session).</summary>
    IReadOnlyList<ProcessSnapshot> CaptureProcesses();

    /// <summary>FileDescription của file exe (có cache), null nếu không có.</summary>
    string? GetDescription(string executablePath);
}

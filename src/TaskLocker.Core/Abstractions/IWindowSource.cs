using TaskLocker.Core.Models;

namespace TaskLocker.Core.Abstractions;

/// <summary>
/// Nguồn dữ liệu cửa sổ top-level. Implement bởi tầng Platform (Win32), giả lập trong test.
/// </summary>
public interface IWindowSource
{
    /// <summary>
    /// Chụp các cửa sổ top-level đang WS_VISIBLE theo Z-order, cửa sổ trên cùng đứng đầu.
    /// (Cửa sổ ẩn được bỏ ngay tại nguồn vì lý do hiệu năng.)
    /// Việc quyết định cửa sổ nào là "app người dùng" thuộc về <see cref="Filtering.WindowFilter"/>.
    /// </summary>
    IReadOnlyList<WindowSnapshot> CaptureTopLevelWindows();
}

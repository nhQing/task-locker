namespace TaskLocker.Core.Monitoring;

/// <summary>
/// Khi nào phải quét lại cả taskbar (UI Automation — tốn CPU của cả Explorer) thay vì chỉ kiểm tra rẻ các phần tử neo.
/// </summary>
public static class TaskbarScanPolicy
{
    /// <summary>
    /// Phút đầu sau khi gắn ô (lúc đăng nhập, Explorer vừa khởi động lại) taskbar còn đang dựng dần — nút thời tiết có thể
    /// xuất hiện sau lần quét đầu ngay chỗ ô đang đứng → quét đủ mỗi chu kỳ cho tới khi ổn định.
    /// </summary>
    public const long SettleMs = 60_000;

    /// <summary>Lưới an toàn cho thay đổi mà phần tử neo không bắt được.</summary>
    public const long SafetyIntervalMs = 30_000;

    /// <param name="forced">Có sự kiện (cửa sổ mở/đóng, đổi cài đặt/màn hình) hoặc ô vừa được gắn lại.</param>
    /// <param name="anchorCount">Số phần tử neo đang theo dõi (0 → không có gì để kiểm tra rẻ).</param>
    /// <param name="anchorsMoved">Kiểm tra rẻ (taskbar + phần tử neo) — chỉ gọi khi các điều kiện khác chưa quyết định.</param>
    public static bool NeedsFullScan(
        bool forced, bool hasSnapshot, int anchorCount, long msSinceAttach, long msSinceLastScan, Func<bool> anchorsMoved)
    {
        ArgumentNullException.ThrowIfNull(anchorsMoved);
        return forced
            || !hasSnapshot
            || anchorCount == 0
            || msSinceAttach < SettleMs
            || msSinceLastScan >= SafetyIntervalMs
            || anchorsMoved();
    }
}

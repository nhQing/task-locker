using Microsoft.Win32;

namespace TaskLocker.Platform.Windows.SystemInfo;

/// <summary>
/// Khởi động cùng Windows qua khóa HKCU\...\Run (không cần quyền Admin).
/// Lưu ý: người dùng có thể tắt mục này trong Task Manager → Startup apps; Windows ghi trạng thái đó vào
/// khóa StartupApproved, nên <see cref="IsEnabled"/> kiểm tra cả hai nơi.
/// </summary>
public static class AutoStartManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "TaskLocker";

    public static bool IsEnabled()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey);
        if (run?.GetValue(ValueName) is not string { Length: > 0 })
        {
            return false;
        }

        // Byte đầu của StartupApproved: số chẵn (02) = bật, số lẻ (03) = bị tắt trong Task Manager.
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } data || (data[0] & 1) == 0;
    }

    public static void Enable(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);

        using (var run = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            run.SetValue(ValueName, Command(executablePath));
        }

        // Xoá trạng thái "bị tắt" cũ (nếu có) để mục khởi động thực sự chạy.
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
        approved?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    public static void Disable()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        run?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>Nếu đang bật nhưng trỏ tới đường dẫn cũ (app đã bị di chuyển/cập nhật) → cập nhật.</summary>
    public static void RepairPath(string executablePath)
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (run?.GetValue(ValueName) is string current && current.Length > 0
            && !string.Equals(current, Command(executablePath), StringComparison.OrdinalIgnoreCase))
        {
            run.SetValue(ValueName, Command(executablePath));
        }
    }

    private static string Command(string executablePath) => $"\"{executablePath}\" --tray";
}

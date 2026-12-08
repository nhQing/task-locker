using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Services;

namespace TaskLocker.App.ViewModels;

/// <summary>Các dịch vụ Core mà ViewModel dùng.</summary>
public sealed record AppServices(
    LockService Locks,
    SystemScanner Scanner,
    CleanupService Cleanup,
    IAppIconProvider Icons,
    ISystemMemory Memory,
    IProcessController Controller);

/// <summary>
/// Các thao tác cấp ứng dụng (khay hệ thống, phím tắt, guard, quyền Admin) — implement bởi AppController.
/// Giúp ViewModel không phụ thuộc trực tiếp vào Win32.
/// </summary>
public interface IAppShell
{
    bool IsElevated { get; }

    string SettingsFolder { get; }

    /// <summary>Đăng ký lại phím tắt theo cấu hình; trả về trạng thái từng phím (theo tên).</summary>
    IReadOnlyDictionary<string, string> ApplyHotkeys();

    void ApplyGuard();

    void SyncGuardWindows(SystemScan scan);

    void Notify(string title, string message, bool warning = false);

    void ShowWidget();

    void HideWidget();

    void RestartElevated();

    void ExitApplication();
}

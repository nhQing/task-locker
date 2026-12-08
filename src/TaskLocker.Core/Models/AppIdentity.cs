namespace TaskLocker.Core.Models;

/// <summary>
/// Quy tắc tạo AppId — khóa dùng để lưu danh sách app đã khóa.
/// </summary>
/// <remarks>
/// Cố ý dùng <b>tên file thực thi</b> (chữ thường) thay vì đường dẫn đầy đủ, vì nhiều app
/// đổi thư mục sau mỗi lần cập nhật:
/// <list type="bullet">
///   <item>Discord/Slack (Squirrel): %LocalAppData%\Discord\app-1.0.9xxx\Discord.exe</item>
///   <item>App Store/UWP: C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_11.2411.1.0_x64__...\CalculatorApp.exe</item>
/// </list>
/// Nếu khóa theo đường dẫn, trạng thái khóa sẽ "mất" sau mỗi bản cập nhật.
/// Đánh đổi: các host chung (python.exe, java.exe) bị gom thành một app — chấp nhận ở MVP.
/// </remarks>
public static class AppIdentity
{
    public static string FromExecutableName(string executableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableName);
        return executableName.Trim().ToLowerInvariant();
    }
}

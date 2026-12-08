using TaskLocker.Core.Models;

namespace TaskLocker.Core.Abstractions;

/// <summary>
/// Lấy icon thật của ứng dụng.
/// </summary>
public interface IAppIconProvider
{
    /// <summary>
    /// Trả về icon kích thước <paramref name="sizePx"/> x <paramref name="sizePx"/>,
    /// hoặc null nếu không lấy được (UI tự hiển thị icon mặc định).
    /// Implementation phải cache kết quả theo AppId và an toàn khi gọi từ nhiều thread.
    /// </summary>
    /// <param name="appId">Khóa cache.</param>
    /// <param name="executablePath">File exe để trích icon (ưu tiên).</param>
    /// <param name="windowHandles">Cửa sổ của app, dùng làm nguồn dự phòng.</param>
    /// <param name="sizePx">Kích thước pixel.</param>
    AppIcon? GetIcon(string appId, string? executablePath, IReadOnlyList<nint> windowHandles, int sizePx);
}

public static class AppIconProviderExtensions
{
    public static AppIcon? GetIcon(this IAppIconProvider provider, RunningApp app, int sizePx)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(app);
        return provider.GetIcon(app.AppId, app.ExecutablePath, app.Windows.Select(w => w.Handle).ToList(), sizePx);
    }
}

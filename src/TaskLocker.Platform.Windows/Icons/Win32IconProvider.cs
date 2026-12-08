using System.Collections.Concurrent;
using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Models;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Icons;

/// <summary>
/// Lấy icon ứng dụng, theo thứ tự ưu tiên:
/// <list type="number">
///   <item>Icon nhúng trong file exe (SHDefExtractIcon) — sắc nét đúng kích thước, ổn định theo app.</item>
///   <item>Icon của cửa sổ (WM_GETICON) — cho app không đọc được exe (chạy Admin, protected...).</item>
///   <item>Icon của window class (GetClassLongPtr).</item>
/// </list>
/// Kết quả (kể cả "không có icon") được cache theo AppId + kích thước. Thread-safe.
/// </summary>
public sealed class Win32IconProvider : IAppIconProvider
{
    /// <summary>Thời gian tối đa chờ một cửa sổ trả lời WM_GETICON (app treo sẽ không làm treo TaskLocker).</summary>
    private const uint WindowIconTimeoutMs = 100;

    private readonly ConcurrentDictionary<(string AppId, int Size), AppIcon?> _cache = new();

    public AppIcon? GetIcon(string appId, string? executablePath, IReadOnlyList<nint> windowHandles, int sizePx)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentNullException.ThrowIfNull(windowHandles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizePx);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sizePx, 256);

        if (_cache.TryGetValue((appId, sizePx), out var cached))
        {
            return cached;
        }

        var icon = Load(executablePath, windowHandles, sizePx);

        // Không cache "không có icon" khi chưa có nguồn nào để thử (ví dụ chưa đọc được đường dẫn):
        // lần sau có thể thành công.
        if (icon is not null || executablePath is not null || windowHandles.Count > 0)
        {
            _cache[(appId, sizePx)] = icon;
        }

        return icon;
    }

    /// <summary>Xoá cache (ví dụ khi đổi DPI màn hình).</summary>
    public void ClearCache() => _cache.Clear();

    /// <summary>Icon của chính file exe dưới dạng HICON (dùng cho khay hệ thống). Người gọi phải DestroyIcon.</summary>
    public static nint LoadExecutableHIcon(string path, int size)
    {
        var hr = Shell32.SHDefExtractIcon(path, 0, 0, out var hIcon, 0, (uint)size);
        return hr == 0 ? hIcon : 0;
    }

    public static void DestroyHIcon(nint hIcon)
    {
        if (hIcon != 0)
        {
            User32.DestroyIcon(hIcon);
        }
    }

    private static AppIcon? Load(string? executablePath, IReadOnlyList<nint> windowHandles, int size)
    {
        if (executablePath is not null && FromExecutable(executablePath, size) is { } exeIcon)
        {
            return exeIcon;
        }

        foreach (var hwnd in windowHandles)
        {
            if (FromWindow(hwnd, size) is { } windowIcon)
            {
                return windowIcon;
            }
        }

        return null;
    }

    private static AppIcon? FromExecutable(string path, int size)
    {
        // LOWORD = kích thước icon lớn; không xin icon nhỏ (HIWORD = 0, phiconSmall = NULL).
        var hIcon = LoadExecutableHIcon(path, size);
        if (hIcon == 0)
        {
            return null;
        }

        try
        {
            return IconRasterizer.Rasterize(hIcon, size);
        }
        finally
        {
            // Icon do SHDefExtractIcon tạo ra thuộc về ta → bắt buộc giải phóng (tránh rò rỉ GDI handle).
            User32.DestroyIcon(hIcon);
        }
    }

    private static AppIcon? FromWindow(nint hwnd, int size)
    {
        // Thứ tự: icon lớn của cửa sổ → icon nhỏ do app đặt → icon nhỏ do hệ thống sinh → icon của class.
        // Các HICON này thuộc về tiến trình kia: chỉ đọc, KHÔNG DestroyIcon.
        var hIcon = GetWindowIcon(hwnd, User32.ICON_BIG);
        if (hIcon == 0) hIcon = GetWindowIcon(hwnd, User32.ICON_SMALL);
        if (hIcon == 0) hIcon = GetWindowIcon(hwnd, User32.ICON_SMALL2);
        if (hIcon == 0) hIcon = User32.GetClassLongPtr(hwnd, User32.GCLP_HICON);
        if (hIcon == 0) hIcon = User32.GetClassLongPtr(hwnd, User32.GCLP_HICONSM);

        return hIcon == 0 ? null : IconRasterizer.Rasterize(hIcon, size);
    }

    private static nint GetWindowIcon(nint hwnd, nint iconType)
    {
        var ok = User32.SendMessageTimeout(
            hwnd, User32.WM_GETICON, iconType, 0, User32.SMTO_ABORTIFHUNG, WindowIconTimeoutMs, out var result);
        return ok != 0 ? result : 0;
    }
}

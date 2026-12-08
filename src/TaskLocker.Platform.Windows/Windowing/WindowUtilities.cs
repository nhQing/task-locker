using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Windowing;

/// <summary>Vùng làm việc (trừ taskbar) của một màn hình, tính bằng pixel vật lý.</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

public static class WindowUtilities
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    public static nint GetForegroundWindow() => User32.GetForegroundWindow();

    /// <summary>Kích thước icon nhỏ chuẩn của hệ thống (16px ở 100%, 24px ở 150%...).</summary>
    public static int SmallIconSize => Math.Max(16, User32.GetSystemMetrics(User32.SM_CXSMICON));

    /// <summary>Vùng làm việc của màn hình chứa (hoặc gần nhất với) cửa sổ.</summary>
    public static PixelRect? GetWorkArea(nint hwnd)
    {
        var monitor = User32.MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new User32.MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<User32.MONITORINFO>() };
        if (monitor == 0 || !User32.GetMonitorInfo(monitor, ref info))
        {
            return null;
        }

        return new PixelRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
    }

    /// <summary>Khôi phục (nếu đang thu nhỏ) và đưa cửa sổ lên trước.</summary>
    public static void BringToFront(nint hwnd)
    {
        if (User32.IsIconic(hwnd))
        {
            User32.ShowWindow(hwnd, User32.SW_RESTORE);
        }

        User32.SetForegroundWindow(hwnd);
    }
}

using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Ui;

public enum BackdropType
{
    None = 1,
    Mica = 2,
    Acrylic = 3,
    MicaAlt = 4,
}

/// <summary>Hiệu ứng cửa sổ Windows 11 qua DWM: Mica/Acrylic, bo góc, thanh tiêu đề tối.</summary>
public static class WindowEffects
{
    private static readonly int Build = Environment.OSVersion.Version.Build;

    public static bool IsWindows11 => Build >= 22000;

    /// <summary>DWMWA_SYSTEMBACKDROP_TYPE có từ Windows 11 22H2 (build 22621).</summary>
    public static bool SupportsSystemBackdrop => Build >= 22621;

    public static void SetDarkMode(nint hwnd, bool dark)
    {
        var value = dark ? 1 : 0;
        Dwmapi.DwmSetWindowAttribute(hwnd, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
    }

    public static void SetRoundedCorners(nint hwnd)
    {
        if (!IsWindows11)
        {
            return;
        }

        var round = 2; // DWMWCP_ROUND
        Dwmapi.DwmSetWindowAttribute(hwnd, Dwmapi.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    /// <summary>
    /// Bật nền hệ thống. Cửa sổ WPF phải có nền trong suốt (Background = Transparent và
    /// HwndSource.CompositionTarget.BackgroundColor = Transparent) thì Mica mới lộ ra.
    /// </summary>
    /// <returns>false nếu hệ điều hành không hỗ trợ → caller dùng nền đặc.</returns>
    public static bool TrySetBackdrop(nint hwnd, BackdropType type)
    {
        if (!SupportsSystemBackdrop)
        {
            return false;
        }

        // Kéo khung DWM phủ toàn bộ cửa sổ để nền hệ thống hiển thị sau nội dung WPF.
        var margins = new Dwmapi.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        Dwmapi.DwmExtendFrameIntoClientArea(hwnd, ref margins);

        var value = (int)type;
        return Dwmapi.DwmSetWindowAttribute(hwnd, Dwmapi.DWMWA_SYSTEMBACKDROP_TYPE, ref value, sizeof(int)) == 0;
    }
}

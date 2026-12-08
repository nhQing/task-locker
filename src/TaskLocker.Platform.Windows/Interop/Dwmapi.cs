using System.Runtime.InteropServices;

namespace TaskLocker.Platform.Windows.Interop;

internal static partial class Dwmapi
{
    /// <summary>
    /// DWMWA_CLOAKED: khác 0 nếu cửa sổ bị DWM "che".
    /// Giá trị là bitmask: 1 = app tự cloak, 2 = shell cloak (UWP suspend, Virtual Desktop khác),
    /// 4 = kế thừa từ owner.
    /// </summary>
    internal const uint DWMWA_CLOAKED = 14;

    /// <summary>Thanh tiêu đề / viền tối (Win10 20H1+, Win11).</summary>
    internal const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    /// <summary>Kiểu bo góc (Win11): 2 = DWMWCP_ROUND.</summary>
    internal const uint DWMWA_WINDOW_CORNER_PREFERENCE = 33;

    /// <summary>Nền hệ thống (Win11 22H2+): 2 = Mica, 3 = Acrylic, 4 = Mica Alt.</summary>
    internal const uint DWMWA_SYSTEMBACKDROP_TYPE = 38;

    [StructLayout(LayoutKind.Sequential)]
    internal struct MARGINS
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(nint hwnd, uint dwAttribute, out int pvAttribute, int cbAttribute);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmSetWindowAttribute(nint hwnd, uint dwAttribute, ref int pvAttribute, int cbAttribute);

    /// <summary>Mở rộng khung kính DWM vào vùng client; margins = -1 → toàn bộ cửa sổ (để Mica phủ kín).</summary>
    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmExtendFrameIntoClientArea(nint hwnd, ref MARGINS pMarInset);
}

using System.Runtime.InteropServices;

namespace TaskLocker.Platform.Windows.Interop;

/// <summary>
/// P/Invoke cho user32.dll. Chỉ khai báo đúng những gì dùng tới.
/// HWND / HICON được biểu diễn bằng <see cref="nint"/>.
/// </summary>
internal static unsafe partial class User32
{
    // ---- Hằng số ----------------------------------------------------------------

    internal const int GWL_EXSTYLE = -20;

    internal const long WS_EX_TOOLWINDOW = 0x00000080;
    internal const long WS_EX_APPWINDOW = 0x00040000;
    internal const long WS_EX_NOACTIVATE = 0x08000000;
    internal const long WS_EX_NOPARENTNOTIFY = 0x00000004;

    internal const uint GW_HWNDPREV = 3;
    internal const uint GW_OWNER = 4;

    internal const uint WM_GETICON = 0x007F;
    internal const nint ICON_SMALL = 0;
    internal const nint ICON_BIG = 1;
    internal const nint ICON_SMALL2 = 2;

    internal const int GCLP_HICON = -14;
    internal const int GCLP_HICONSM = -34;

    /// <summary>Không chờ nếu thread nhận message đang treo (hung).</summary>
    internal const uint SMTO_ABORTIFHUNG = 0x0002;

    internal const uint DI_MASK = 0x0001;
    internal const uint DI_NORMAL = 0x0003;

    // ---- Duyệt cửa sổ --------------------------------------------------------------

    /// <summary>
    /// Duyệt mọi cửa sổ top-level theo Z-order (trên → dưới), gọi callback cho từng HWND.
    /// Callback là con trỏ hàm unmanaged trỏ tới method [UnmanagedCallersOnly]:
    /// trả về 1 (TRUE) để tiếp tục, 0 để dừng.
    /// </summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> lpEnumFunc, nint lParam);

    /// <summary>Duyệt cửa sổ con (đệ quy) của một cửa sổ cha.</summary>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumChildWindows(nint hWndParent, delegate* unmanaged<nint, nint, int> lpEnumFunc, nint lParam);

    // ---- Thuộc tính cửa sổ ---------------------------------------------------------

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsIconic(nint hWnd);

    /// <summary>
    /// Lưu ý: với cửa sổ của tiến trình KHÁC, GetWindowText đọc trực tiếp bộ đệm tiêu đề trong kernel
    /// mà không gửi WM_GETTEXT → không bao giờ bị treo bởi app đang "Not Responding".
    /// </summary>
    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW", SetLastError = true)]
    internal static partial int GetWindowTextLength(nint hWnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", SetLastError = true)]
    internal static partial int GetWindowText(nint hWnd, char* lpString, int nMaxCount);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", SetLastError = true)]
    internal static partial int GetClassName(nint hWnd, char* lpClassName, int nMaxCount);

    /// <summary>Trả về thread id tạo cửa sổ; PID được ghi vào <paramref name="lpdwProcessId"/>.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [LibraryImport("user32.dll")]
    internal static partial nint GetWindow(nint hWnd, uint uCmd);

    // GetWindowLongPtr/GetClassLongPtr chỉ tồn tại thật trên 64-bit; trên 32-bit chúng là macro
    // trỏ tới bản *Long. Hai wrapper bên dưới chọn đúng entry point theo kích thước con trỏ.
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr64(nint hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong32(nint hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
    private static partial nint GetClassLongPtr64(nint hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "GetClassLongW")]
    private static partial uint GetClassLong32(nint hWnd, int nIndex);

    internal static nint GetWindowLongPtr(nint hWnd, int nIndex) =>
        nint.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : GetWindowLong32(hWnd, nIndex);

    internal static nint GetClassLongPtr(nint hWnd, int nIndex) =>
        nint.Size == 8 ? GetClassLongPtr64(hWnd, nIndex) : (nint)GetClassLong32(hWnd, nIndex);

    // ---- Message -----------------------------------------------------------------

    /// <summary>
    /// Gửi message đồng bộ nhưng có timeout. Dùng thay SendMessage khi nói chuyện với cửa sổ
    /// của tiến trình khác: SendMessage tới một app bị treo sẽ treo luôn TaskLocker.
    /// Trả về 0 nếu timeout/thất bại.
    /// </summary>
    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    internal static partial nint SendMessageTimeout(
        nint hWnd, uint msg, nint wParam, nint lParam, uint fuFlags, uint uTimeout, out nint lpdwResult);

    // ---- Icon ----------------------------------------------------------------------

    /// <summary>
    /// Vẽ icon (có scale) lên device context. Với DIB 32bpp, kết quả DI_NORMAL đã là BGRA premultiplied.
    /// </summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DrawIconEx(
        nint hdc, int xLeft, int yTop, nint hIcon, int cxWidth, int cyWidth,
        uint istepIfAniCur, nint hbrFlickerFreeDraw, uint diFlags);

    /// <summary>
    /// Giải phóng icon. CHỈ gọi cho icon do chính ta tạo (SHDefExtractIcon, ExtractIconEx...).
    /// KHÔNG gọi cho icon lấy qua WM_GETICON/GetClassLongPtr — chúng thuộc về tiến trình kia.
    /// </summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyIcon(nint hIcon);
}

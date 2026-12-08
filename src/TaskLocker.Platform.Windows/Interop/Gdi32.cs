using System.Runtime.InteropServices;

namespace TaskLocker.Platform.Windows.Interop;

internal static partial class Gdi32
{
    internal const uint BI_RGB = 0;
    internal const uint DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    internal struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        /// <summary>Số âm = DIB "top-down" (hàng 0 ở trên cùng) — khớp thứ tự pixel của WPF.</summary>
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteDC(nint hdc);

    /// <summary>
    /// Tạo bitmap mà ta truy cập trực tiếp được bộ nhớ pixel qua <paramref name="ppvBits"/>.
    /// Bộ nhớ được khởi tạo bằng 0 → nền trong suốt (alpha = 0) sẵn.
    /// Với BI_RGB 32bpp không cần bảng màu nên truyền con trỏ BITMAPINFOHEADER là đủ.
    /// </summary>
    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial nint CreateDIBSection(
        nint hdc, in BITMAPINFOHEADER pbmi, uint usage, out nint ppvBits, nint hSection, uint offset);

    [LibraryImport("gdi32.dll")]
    internal static partial nint SelectObject(nint hdc, nint h);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteObject(nint ho);

    /// <summary>Đảm bảo mọi lệnh vẽ GDI đang xếp hàng đã ghi xong vào bộ nhớ DIB trước khi đọc.</summary>
    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GdiFlush();
}

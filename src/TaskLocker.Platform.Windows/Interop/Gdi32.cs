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

    // ---- Chữ (ô chỉ số trên taskbar) ------------------------------------------------

    internal const int FW_NORMAL = 400;
    internal const int FW_SEMIBOLD = 600;
    internal const uint DEFAULT_CHARSET = 1;
    internal const uint OUT_TT_PRECIS = 4;
    internal const uint CLIP_DEFAULT_PRECIS = 0;
    /// <summary>Khử răng cưa xám (không ClearType) — cần để lấy độ phủ làm kênh alpha.</summary>
    internal const uint ANTIALIASED_QUALITY = 4;
    internal const uint DEFAULT_PITCH = 0;
    internal const int TRANSPARENT = 1;

    [StructLayout(LayoutKind.Sequential)]
    internal struct TEXTMETRICW
    {
        public int tmHeight;
        public int tmAscent;
        public int tmDescent;
        public int tmInternalLeading;
        public int tmExternalLeading;
        public int tmAveCharWidth;
        public int tmMaxCharWidth;
        public int tmWeight;
        public int tmOverhang;
        public int tmDigitizedAspectX;
        public int tmDigitizedAspectY;
        public ushort tmFirstChar;
        public ushort tmLastChar;
        public ushort tmDefaultChar;
        public ushort tmBreakChar;
        public byte tmItalic;
        public byte tmUnderlined;
        public byte tmStruckOut;
        public byte tmPitchAndFamily;
        public byte tmCharSet;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SIZE
    {
        public int cx;
        public int cy;
    }

    /// <param name="cHeight">Số âm = chiều cao ký tự (em) tính bằng pixel.</param>
    [LibraryImport("gdi32.dll", EntryPoint = "CreateFontW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateFont(
        int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight,
        uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet, uint iOutPrecision,
        uint iClipPrecision, uint iQuality, uint iPitchAndFamily, string pszFaceName);

    [LibraryImport("gdi32.dll")]
    internal static partial uint SetTextColor(nint hdc, uint color);

    [LibraryImport("gdi32.dll")]
    internal static partial int SetBkMode(nint hdc, int mode);

    [LibraryImport("gdi32.dll", EntryPoint = "TextOutW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TextOut(nint hdc, int x, int y, string lpString, int c);

    [LibraryImport("gdi32.dll", EntryPoint = "GetTextExtentPoint32W", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetTextExtentPoint32(nint hdc, string lpString, int c, out SIZE psizl);

    [LibraryImport("gdi32.dll", EntryPoint = "GetTextMetricsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetTextMetrics(nint hdc, out TEXTMETRICW lptm);

    [LibraryImport("gdi32.dll", EntryPoint = "GetTextFaceW")]
    internal static unsafe partial int GetTextFace(nint hdc, int c, char* lpName);
}

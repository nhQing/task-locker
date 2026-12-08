using TaskLocker.Core.Models;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Icons;

/// <summary>
/// Chuyển HICON → <see cref="AppIcon"/> (Pbgra32) chỉ bằng GDI, không phụ thuộc WPF/System.Drawing.
/// </summary>
/// <remarks>
/// Cách làm: vẽ icon lên một DIB section 32bpp trong suốt bằng DrawIconEx, rồi đọc thẳng bộ nhớ pixel.
/// <list type="bullet">
///   <item>Icon hiện đại (32bpp có alpha): DrawIconEx alpha-blend lên nền 0 → kết quả chính là BGRA premultiplied.</item>
///   <item>Icon cũ (24bpp/8bpp + AND mask): kênh alpha sau khi vẽ toàn 0 → vẽ thêm lần nữa với DI_MASK
///   để biết pixel nào trong suốt (mask trắng) và đặt alpha = 255 cho pixel đặc (mask đen).</item>
/// </list>
/// </remarks>
internal static unsafe class IconRasterizer
{
    public static AppIcon? Rasterize(nint hIcon, int size)
    {
        if (hIcon == 0 || size <= 0)
        {
            return null;
        }

        var color = Render(hIcon, size, User32.DI_NORMAL);
        if (color is null)
        {
            return null;
        }

        if (!HasAnyAlpha(color))
        {
            var mask = Render(hIcon, size, User32.DI_MASK);
            ApplyMask(color, mask);
        }

        return new AppIcon(size, size, color);
    }

    private static byte[]? Render(nint hIcon, int size, uint drawFlags)
    {
        var header = new Gdi32.BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(Gdi32.BITMAPINFOHEADER),
            biWidth = size,
            biHeight = -size, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = Gdi32.BI_RGB,
        };

        var hdc = Gdi32.CreateCompatibleDC(0);
        if (hdc == 0)
        {
            return null;
        }

        try
        {
            var hBitmap = Gdi32.CreateDIBSection(hdc, in header, Gdi32.DIB_RGB_COLORS, out var bits, 0, 0);
            if (hBitmap == 0 || bits == 0)
            {
                return null;
            }

            try
            {
                var previous = Gdi32.SelectObject(hdc, hBitmap);
                try
                {
                    if (!User32.DrawIconEx(hdc, 0, 0, hIcon, size, size, 0, 0, drawFlags))
                    {
                        return null;
                    }

                    Gdi32.GdiFlush();
                    var pixels = new byte[size * size * 4];
                    new ReadOnlySpan<byte>((void*)bits, pixels.Length).CopyTo(pixels);
                    return pixels;
                }
                finally
                {
                    Gdi32.SelectObject(hdc, previous);
                }
            }
            finally
            {
                Gdi32.DeleteObject(hBitmap);
            }
        }
        finally
        {
            Gdi32.DeleteDC(hdc);
        }
    }

    private static bool HasAnyAlpha(byte[] bgra)
    {
        for (var i = 3; i < bgra.Length; i += 4)
        {
            if (bgra[i] != 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Áp AND mask: mask đen (0) = pixel đặc → alpha 255; mask trắng = trong suốt → xoá pixel.
    /// Nếu không vẽ được mask, coi toàn bộ icon là đặc.
    /// </summary>
    private static void ApplyMask(byte[] bgra, byte[]? mask)
    {
        for (var i = 0; i < bgra.Length; i += 4)
        {
            var opaque = mask is null || mask[i] < 128;
            if (opaque)
            {
                bgra[i + 3] = 255;
            }
            else
            {
                bgra[i] = bgra[i + 1] = bgra[i + 2] = bgra[i + 3] = 0;
            }
        }
    }
}

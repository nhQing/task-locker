using TaskLocker.Core.Models;
using TaskLocker.Core.Monitoring;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Taskbar;

/// <summary>Bitmap 32bpp (BGRA premultiplied) đã chọn vào một memory DC, sẵn sàng cho UpdateLayeredWindow.</summary>
internal sealed class MeterBitmap : IDisposable
{
    private readonly nint _oldBitmap;

    public MeterBitmap(nint dc, nint bitmap, nint oldBitmap, int width, int height)
    {
        Dc = dc;
        Bitmap = bitmap;
        _oldBitmap = oldBitmap;
        Width = width;
        Height = height;
    }

    public nint Dc { get; }
    public nint Bitmap { get; }
    public int Width { get; }
    public int Height { get; }

    public void Dispose()
    {
        Gdi32.SelectObject(Dc, _oldBitmap);
        Gdi32.DeleteObject(Bitmap);
        Gdi32.DeleteDC(Dc);
    }
}

/// <summary>
/// Vẽ chữ nhiều màu có kênh alpha thật bằng GDI — không cần WPF (giữ RAM thấp, chạy được trên luồng bất kỳ).
/// </summary>
/// <remarks>
/// GDI không ghi kênh alpha, nên: vẽ chữ TRẮNG trên nền ĐEN với khử răng cưa xám → độ sáng mỗi pixel chính là
/// độ phủ của chữ. Sau đó tô màu theo từng đoạn, dùng độ phủ làm alpha (premultiplied).
/// Chỉ dùng trên một luồng (luồng của ô).
/// </remarks>
internal sealed unsafe class MeterRenderer : IDisposable
{
    private const int BaseFontPixels = 12;

    private readonly nint _measureDc;
    private readonly MeterIconSet? _icons;
    private nint _font;
    private int _fontDpi;
    private int _lineHeight;

    public MeterRenderer(MeterIconSet? icons = null)
    {
        _icons = icons;
        _measureDc = Gdi32.CreateCompatibleDC(0);
    }

    public int LineHeight(int dpi)
    {
        EnsureFont(dpi);
        return _lineHeight;
    }

    /// <summary>Chiều rộng (px) của dòng dài nhất.</summary>
    public int Measure(IReadOnlyList<IReadOnlyList<MeterSegment>> lines, int dpi)
    {
        EnsureFont(dpi);
        var widest = 0;
        foreach (var line in lines)
        {
            var width = 0;
            foreach (var segment in line)
            {
                width += SegmentWidth(_measureDc, segment, dpi);
            }

            widest = Math.Max(widest, width);
        }

        return widest;
    }

    /// <param name="opaque">Tô nền đặc <paramref name="background"/>; không thì nền gần như trong suốt (alpha 1 để vẫn bắt chuột).</param>
    /// <param name="paddingX">Lề trái của chữ.</param>
    /// <param name="cornerRadius">Bo góc nền (0 = vuông); phần ngoài góc trong suốt hoàn toàn.</param>
    public MeterBitmap? Render(
        IReadOnlyList<IReadOnlyList<MeterSegment>> lines, int width, int height, int dpi, MeterTheme theme,
        bool opaque, uint background, int paddingX = 0, int cornerRadius = 0)
    {
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        EnsureFont(dpi);
        var header = new Gdi32.BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(Gdi32.BITMAPINFOHEADER),
            biWidth = width,
            biHeight = -height, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = Gdi32.BI_RGB,
        };

        var dc = Gdi32.CreateCompatibleDC(0);
        var bitmap = Gdi32.CreateDIBSection(dc, header, Gdi32.DIB_RGB_COLORS, out var bitsPtr, 0, 0);
        if (dc == 0 || bitmap == 0 || bitsPtr == 0)
        {
            if (bitmap != 0)
            {
                Gdi32.DeleteObject(bitmap);
            }

            Gdi32.DeleteDC(dc);
            return null;
        }

        var oldBitmap = Gdi32.SelectObject(dc, bitmap);
        var oldFont = Gdi32.SelectObject(dc, _font);
        _ = Gdi32.SetBkMode(dc, Gdi32.TRANSPARENT);
        _ = Gdi32.SetTextColor(dc, 0x00FFFFFF);

        // 1) Vẽ mặt nạ chữ, ghi lại vùng + màu của từng đoạn.
        var runs = new List<(int X, int Y, int Width, uint Color)>();
        var iconRuns = new List<(int X, int Y, AppIcon Icon)>();
        var iconSize = IconSize(dpi);
        var y = (height - (lines.Count * _lineHeight)) / 2;
        foreach (var line in lines)
        {
            var x = paddingX;
            foreach (var segment in line)
            {
                var w = SegmentWidth(dc, segment, dpi);
                if (segment.Icon != MeterIcon.None)
                {
                    if (_icons?.Get(segment.Icon, iconSize) is { } icon)
                    {
                        iconRuns.Add((x, y + ((_lineHeight - iconSize) / 2), icon));
                    }

                    x += w;
                    continue;
                }

                if (segment.Text.Length > 0)
                {
                    Gdi32.TextOut(dc, x, y, segment.Text, segment.Text.Length);
                }

                runs.Add((x, y, w, theme.ColorFor(segment.Tone)));
                x += w;
            }

            y += _lineHeight;
        }

        Gdi32.GdiFlush();
        Gdi32.SelectObject(dc, oldFont);

        // 2) Lấy độ phủ, rồi dựng pixel cuối cùng.
        var pixels = new Span<uint>((void*)bitsPtr, width * height);
        var coverage = new byte[pixels.Length];
        for (var i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            coverage[i] = (byte)Math.Max(p & 0xFF, Math.Max((p >> 8) & 0xFF, (p >> 16) & 0xFF));
        }

        pixels.Fill(opaque ? 0xFF000000 | background : 0x01000000);
        foreach (var (rx, ry, rw, color) in runs)
        {
            var x0 = Math.Max(0, rx);
            var x1 = Math.Min(width, rx + rw + 2); // chừa 2px cho phần chữ nghiêng/tràn
            var y0 = Math.Max(0, ry);
            var y1 = Math.Min(height, ry + _lineHeight);
            for (var py = y0; py < y1; py++)
            {
                for (var px = x0; px < x1; px++)
                {
                    var index = (py * width) + px;
                    var a = coverage[index];
                    if (a != 0)
                    {
                        pixels[index] = opaque ? Blend(color, background, a) : Premultiply(color, a);
                    }
                }
            }
        }

        foreach (var (ix, iy, icon) in iconRuns)
        {
            DrawIcon(pixels, width, height, ix, iy, icon, iconSize);
        }

        if (cornerRadius > 0)
        {
            ClearCorners(pixels, width, height, cornerRadius);
        }

        return new MeterBitmap(dc, bitmap, oldBitmap, width, height);
    }

    public void Dispose()
    {
        if (_font != 0)
        {
            Gdi32.DeleteObject(_font);
            _font = 0;
        }

        Gdi32.DeleteDC(_measureDc);
    }

    private void EnsureFont(int dpi)
    {
        if (_font != 0 && _fontDpi == dpi)
        {
            return;
        }

        if (_font != 0)
        {
            Gdi32.DeleteObject(_font);
        }

        var pixels = -((BaseFontPixels * dpi) + 48) / 96;
        _font = CreateFont(pixels, "Segoe UI Variable Text");
        Gdi32.SelectObject(_measureDc, _font);
        if (!FaceStartsWith(_measureDc, "Segoe UI Variable"))
        {
            Gdi32.DeleteObject(_font);
            _font = CreateFont(pixels, "Segoe UI");
            Gdi32.SelectObject(_measureDc, _font);
        }

        _lineHeight = Gdi32.GetTextMetrics(_measureDc, out var metrics) ? metrics.tmHeight : -pixels + 4;
        _fontDpi = dpi;
    }

    private static nint CreateFont(int pixels, string face) => Gdi32.CreateFont(
        pixels, 0, 0, 0, Gdi32.FW_NORMAL, 0, 0, 0, Gdi32.DEFAULT_CHARSET, Gdi32.OUT_TT_PRECIS,
        Gdi32.CLIP_DEFAULT_PRECIS, Gdi32.ANTIALIASED_QUALITY, Gdi32.DEFAULT_PITCH, face);

    private static bool FaceStartsWith(nint dc, string prefix)
    {
        var buffer = stackalloc char[64];
        var length = Gdi32.GetTextFace(dc, 64, buffer);
        return length > 0 && new string(buffer, 0, Math.Max(0, length - 1)).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Cạnh icon: 16px ở 100% DPI, không cao hơn dòng chữ.</summary>
    private int IconSize(int dpi) => Math.Min(_lineHeight, ((16 * dpi) + 48) / 96);

    private int SegmentWidth(nint dc, MeterSegment segment, int dpi) => segment.Icon == MeterIcon.None
        ? TextWidth(dc, segment.Text)
        : _icons is null ? 0 : IconSize(dpi);

    /// <summary>
    /// Vẽ icon Pbgra32 lên nền premultiplied (phép "over"); lấy mẫu gần nhất nếu bản giải mã lớn hơn <paramref name="size"/>.
    /// </summary>
    private static void DrawIcon(Span<uint> pixels, int width, int height, int left, int top, AppIcon icon, int size)
    {
        for (var y = 0; y < size; y++)
        {
            var py = top + y;
            if (py < 0 || py >= height)
            {
                continue;
            }

            var sy = y * icon.Height / size;
            for (var x = 0; x < size; x++)
            {
                var px = left + x;
                if (px < 0 || px >= width)
                {
                    continue;
                }

                var si = ((sy * icon.Width) + (x * icon.Width / size)) * 4;
                uint sa = icon.Pixels[si + 3];
                if (sa == 0)
                {
                    continue;
                }

                var d = pixels[(py * width) + px];
                var inv = 255 - sa;
                var b = icon.Pixels[si] + ((d & 0xFF) * inv / 255);
                var g = icon.Pixels[si + 1] + (((d >> 8) & 0xFF) * inv / 255);
                var r = icon.Pixels[si + 2] + (((d >> 16) & 0xFF) * inv / 255);
                var a = sa + (((d >> 24) & 0xFF) * inv / 255);
                pixels[(py * width) + px] = (a << 24) | (r << 16) | (g << 8) | b;
            }
        }
    }

    private static int TextWidth(nint dc, string text) =>
        text.Length > 0 && Gdi32.GetTextExtentPoint32(dc, text, text.Length, out var size) ? size.cx : 0;

    /// <summary>Màu 0xRRGGBB với alpha → BGRA premultiplied (uint little-endian: 0xAARRGGBB).</summary>
    private static uint Premultiply(uint rgb, byte alpha)
    {
        var r = ((rgb >> 16) & 0xFF) * alpha / 255;
        var g = ((rgb >> 8) & 0xFF) * alpha / 255;
        var b = (rgb & 0xFF) * alpha / 255;
        return ((uint)alpha << 24) | (r << 16) | (g << 8) | b;
    }

    private static uint Blend(uint foreground, uint background, byte alpha)
    {
        static uint Mix(uint f, uint b, uint a) => ((f * a) + (b * (255 - a))) / 255;
        var r = Mix((foreground >> 16) & 0xFF, (background >> 16) & 0xFF, alpha);
        var g = Mix((foreground >> 8) & 0xFF, (background >> 8) & 0xFF, alpha);
        var b = Mix(foreground & 0xFF, background & 0xFF, alpha);
        return 0xFF000000 | (r << 16) | (g << 8) | b;
    }

    private static void ClearCorners(Span<uint> pixels, int width, int height, int radius)
    {
        var r = Math.Min(radius, Math.Min(width, height) / 2);
        for (var y = 0; y < r; y++)
        {
            for (var x = 0; x < r; x++)
            {
                var dx = r - x - 0.5;
                var dy = r - y - 0.5;
                if ((dx * dx) + (dy * dy) <= r * r)
                {
                    continue;
                }

                pixels[(y * width) + x] = 0;
                pixels[(y * width) + (width - 1 - x)] = 0;
                pixels[((height - 1 - y) * width) + x] = 0;
                pixels[((height - 1 - y) * width) + (width - 1 - x)] = 0;
            }
        }
    }
}

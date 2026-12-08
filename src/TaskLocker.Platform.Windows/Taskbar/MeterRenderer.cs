using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
/// Vẽ ô chỉ số và tooltip bằng WPF (<see cref="RenderTargetBitmap"/>): chữ được dựng bằng bộ rasterizer của WPF
/// (cùng họ DirectWrite với chữ của taskbar) nên mượt như ô thời tiết, khác hẳn GDI. Kết quả chép vào DIB để
/// đưa cho UpdateLayeredWindow. Mọi kích thước bên trong tính bằng DIP (1/96 inch), đổi ra pixel theo DPI.
/// Chỉ dùng trên một luồng (luồng của ô — luồng đó tự có WPF Dispatcher khi cần).
/// </summary>
internal sealed unsafe class MeterRenderer
{
    private const double FontSize = 12;
    private const double IconSize = 16;
    private const double MeterPaddingX = 6;
    private const double HoverInsetY = 4;
    private const double HoverRadius = 4;
    private const double TooltipPaddingX = 8;
    private const double TooltipPaddingY = 6;
    private const double TooltipRadius = 4;

    private static readonly Typeface Typeface = new(
        new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private readonly MeterIconSet? _icons;

    public MeterRenderer(MeterIconSet? icons)
    {
        _icons = icons;
    }

    /// <summary>Chiều rộng ô (px, gồm lề trong) cho các dòng.</summary>
    public int MeasureMeter(IReadOnlyList<IReadOnlyList<MeterSegment>> lines, int dpi) =>
        ToPixels(Widest(lines, dpi) + (2 * MeterPaddingX), dpi);

    /// <param name="hovered">Vẽ nền sáng bo góc như các nút taskbar khi rê chuột.</param>
    public MeterBitmap? RenderMeter(
        IReadOnlyList<IReadOnlyList<MeterSegment>> lines, int width, int height, int dpi, MeterTheme theme, bool hovered)
    {
        return Render(width, height, dpi, context =>
        {
            var w = ToDip(width, dpi);
            var h = ToDip(height, dpi);

            // Nền: đặc (dự phòng) hoặc gần như trong suốt — alpha 1 để cả vùng ô vẫn bắt chuột.
            context.DrawRectangle(Brush(theme.OpaqueBackground ? 0xFF000000 | theme.Background : 0x01000000), null, new Rect(0, 0, w, h));
            if (hovered)
            {
                context.DrawRoundedRectangle(
                    Brush(theme.IsLight ? 0x99FFFFFFu : 0x14FFFFFFu), null,
                    new Rect(0, HoverInsetY, w, Math.Max(0, h - (2 * HoverInsetY))), HoverRadius, HoverRadius);
            }

            DrawLines(context, lines, MeterPaddingX, (h - (lines.Count * LineHeight(dpi))) / 2, dpi, theme);
        });
    }

    /// <summary>Tooltip kiểu Windows 11: nền phẳng, viền mảnh, bo góc 4.</summary>
    public MeterBitmap? RenderTooltip(IReadOnlyList<string> text, int dpi, MeterTheme theme)
    {
        List<IReadOnlyList<MeterSegment>> lines =
            text.Select(t => (IReadOnlyList<MeterSegment>)[new MeterSegment(t, MeterTone.Value)]).ToList();
        var width = ToPixels(Widest(lines, dpi) + (2 * TooltipPaddingX), dpi);
        var height = ToPixels((lines.Count * LineHeight(dpi)) + (2 * TooltipPaddingY), dpi);

        return Render(width, height, dpi, context =>
        {
            var border = new Pen(Brush(theme.IsLight ? 0x1F000000u : 0x33FFFFFFu), 1);
            border.Freeze();
            var rect = new Rect(0.5, 0.5, ToDip(width, dpi) - 1, ToDip(height, dpi) - 1);
            context.DrawRoundedRectangle(Brush(0xFF000000 | theme.TooltipBackground), border, rect, TooltipRadius, TooltipRadius);
            DrawLines(context, lines, TooltipPaddingX, TooltipPaddingY, dpi, theme);
        });
    }

    private void DrawLines(
        DrawingContext context, IReadOnlyList<IReadOnlyList<MeterSegment>> lines, double left, double top, int dpi, MeterTheme theme)
    {
        var lineHeight = LineHeight(dpi);
        var y = Snap(top, dpi);
        foreach (var line in lines)
        {
            var x = left;
            foreach (var segment in line)
            {
                if (segment.Icon != MeterIcon.None)
                {
                    if (_icons?.Get(segment.Icon, ToPixels(IconSize, dpi)) is { } icon)
                    {
                        var iconTop = Snap(y + ((lineHeight - IconSize) / 2), dpi);
                        context.DrawImage(icon, new Rect(Snap(x, dpi), iconTop, IconSize, IconSize));
                    }

                    x += _icons is null ? 0 : IconSize;
                    continue;
                }

                var text = Format(segment.Text, theme.ColorFor(segment.Tone), dpi);
                context.DrawText(text, new Point(x, y));
                x += text.WidthIncludingTrailingWhitespace;
            }

            y += lineHeight;
        }
    }

    private double Widest(IReadOnlyList<IReadOnlyList<MeterSegment>> lines, int dpi)
    {
        var widest = 0d;
        foreach (var line in lines)
        {
            var width = 0d;
            foreach (var segment in line)
            {
                width += segment.Icon != MeterIcon.None
                    ? (_icons is null ? 0 : IconSize)
                    : Format(segment.Text, 0, dpi).WidthIncludingTrailingWhitespace;
            }

            widest = Math.Max(widest, width);
        }

        return widest;
    }

    /// <summary>Chiều cao một dòng (DIP), làm tròn lên đúng pixel để các dòng không nhòe.</summary>
    private static double LineHeight(int dpi) => ToDip(ToPixels(Format("Ag", 0, dpi).Height, dpi), dpi);

    private static FormattedText Format(string text, uint rgb, int dpi) => new(
        text, CultureInfo.GetCultureInfo("vi-VN"), FlowDirection.LeftToRight, Typeface, FontSize,
        Brush(0xFF000000 | rgb), dpi / 96d);

    private static MeterBitmap? Render(int width, int height, int dpi, Action<DrawingContext> draw)
    {
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var visual = new DrawingVisual();
        TextOptions.SetTextFormattingMode(visual, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Grayscale);
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var context = visual.RenderOpen())
        {
            draw(context);
        }

        var target = new RenderTargetBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32);
        target.Render(visual);

        var header = new Gdi32.BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(Gdi32.BITMAPINFOHEADER),
            biWidth = width,
            biHeight = -height, // top-down — cùng thứ tự hàng với WPF
            biPlanes = 1,
            biBitCount = 32,
            biCompression = Gdi32.BI_RGB,
        };

        var dc = Gdi32.CreateCompatibleDC(0);
        var bitmap = Gdi32.CreateDIBSection(dc, header, Gdi32.DIB_RGB_COLORS, out var bits, 0, 0);
        if (dc == 0 || bitmap == 0 || bits == 0)
        {
            if (bitmap != 0)
            {
                Gdi32.DeleteObject(bitmap);
            }

            Gdi32.DeleteDC(dc);
            return null;
        }

        target.CopyPixels(Int32Rect.Empty, bits, width * height * 4, width * 4);
        var old = Gdi32.SelectObject(dc, bitmap);
        return new MeterBitmap(dc, bitmap, old, width, height);
    }

    private static SolidColorBrush Brush(uint argb)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        return brush;
    }

    private static int ToPixels(double dip, int dpi) => (int)Math.Ceiling(dip * dpi / 96d);

    private static double ToDip(int pixels, int dpi) => pixels * 96d / dpi;

    /// <summary>Làm tròn toạ độ DIP về đúng ranh giới pixel thiết bị.</summary>
    private static double Snap(double dip, int dpi) => Math.Round(dip * dpi / 96d) * 96d / dpi;
}

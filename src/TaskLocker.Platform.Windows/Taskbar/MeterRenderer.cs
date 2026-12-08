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

    public MeterBitmap(nint dc, nint bitmap, nint oldBitmap, nint bits, int width, int height)
    {
        Dc = dc;
        Bitmap = bitmap;
        _oldBitmap = oldBitmap;
        Bits = bits;
        Width = width;
        Height = height;
    }

    public nint Dc { get; }
    public nint Bitmap { get; }
    public nint Bits { get; }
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
/// <para>
/// Ô vẽ lại mỗi 2 giây nên bộ vẽ giữ lại mọi thứ dùng lại được: số đo chữ, <see cref="FormattedText"/>,
/// RenderTargetBitmap và DIB của ô (cùng kích thước thì chỉ xoá rồi vẽ đè, không cấp phát mới).
/// </para>
/// Chỉ dùng trên một luồng (luồng của ô — luồng đó tự có WPF Dispatcher khi cần).
/// </summary>
internal sealed unsafe class MeterRenderer : IDisposable
{
    private const double FontSize = 12;
    private const double IconSize = 16;
    private const double MeterPaddingX = 6;
    private const double HoverInsetY = 4;
    private const double HoverRadius = 4;
    private const double TooltipPaddingX = 8;
    private const double TooltipPaddingY = 6;
    private const double TooltipRadius = 4;

    /// <summary>Giới hạn bộ nhớ đệm chữ (giá trị CPU/RAM chỉ có vài trăm chuỗi khác nhau).</summary>
    private const int TextCacheLimit = 512;

    private static readonly Typeface Typeface = new(
        new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("vi-VN");

    private readonly MeterIconSet? _icons;
    private readonly Dictionary<string, double> _widths = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Text, uint Rgb), FormattedText> _texts = [];
    private readonly Dictionary<uint, SolidColorBrush> _brushes = [];
    private int _cacheDpi;
    private double _lineHeight;

    private RenderTargetBitmap? _meterTarget;
    private MeterBitmap? _meterBitmap;

    public MeterRenderer(MeterIconSet? icons)
    {
        _icons = icons;
    }

    /// <summary>Chiều rộng ô (px, gồm lề trong) cho các dòng.</summary>
    public int MeasureMeter(IReadOnlyList<IReadOnlyList<MeterSegment>> lines, int dpi) =>
        ToPixels(Widest(lines, dpi) + (2 * MeterPaddingX), dpi);

    /// <summary>
    /// Vẽ ô. Bitmap trả về THUỘC bộ vẽ (dùng lại cho khung sau) — người gọi không Dispose.
    /// </summary>
    /// <param name="hovered">Vẽ nền sáng bo góc như các nút taskbar khi rê chuột.</param>
    public MeterBitmap? RenderMeter(
        IReadOnlyList<IReadOnlyList<MeterSegment>> lines, int width, int height, int dpi, MeterTheme theme, bool hovered)
    {
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var visual = Draw(context =>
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

        if (_meterTarget is not { } target || target.PixelWidth != width || target.PixelHeight != height
            || (int)Math.Round(target.DpiX) != dpi || _meterBitmap is null)
        {
            ReleaseMeterBitmap();
            _meterBitmap = CreateBitmap(width, height);
            if (_meterBitmap is null)
            {
                return null;
            }

            target = new RenderTargetBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32);
            _meterTarget = target;
        }
        else
        {
            target.Clear();
        }

        target.Render(visual);
        target.CopyPixels(Int32Rect.Empty, _meterBitmap.Bits, width * height * 4, width * 4);
        return _meterBitmap;
    }

    /// <summary>Tooltip kiểu Windows 11: nền phẳng, viền mảnh, bo góc 4. Hiếm khi vẽ → bitmap riêng, người gọi Dispose.</summary>
    public MeterBitmap? RenderTooltip(IReadOnlyList<string> text, int dpi, MeterTheme theme)
    {
        List<IReadOnlyList<MeterSegment>> lines =
            text.Select(t => (IReadOnlyList<MeterSegment>)[new MeterSegment(t, MeterTone.Value)]).ToList();
        var width = ToPixels(Widest(lines, dpi) + (2 * TooltipPaddingX), dpi);
        var height = ToPixels((lines.Count * LineHeight(dpi)) + (2 * TooltipPaddingY), dpi);

        var visual = Draw(context =>
        {
            var border = new Pen(Brush(theme.IsLight ? 0x1F000000u : 0x33FFFFFFu), 1);
            border.Freeze();
            var rect = new Rect(0.5, 0.5, ToDip(width, dpi) - 1, ToDip(height, dpi) - 1);
            context.DrawRoundedRectangle(Brush(0xFF000000 | theme.TooltipBackground), border, rect, TooltipRadius, TooltipRadius);
            DrawLines(context, lines, TooltipPaddingX, TooltipPaddingY, dpi, theme);
        });

        var bitmap = CreateBitmap(width, height);
        if (bitmap is null)
        {
            return null;
        }

        var target = new RenderTargetBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32);
        target.Render(visual);
        target.CopyPixels(Int32Rect.Empty, bitmap.Bits, width * height * 4, width * 4);
        return bitmap;
    }

    public void Dispose() => ReleaseMeterBitmap();

    private void ReleaseMeterBitmap()
    {
        _meterBitmap?.Dispose();
        _meterBitmap = null;
        _meterTarget = null;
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

                var text = Text(segment.Text, theme.ColorFor(segment.Tone), dpi);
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
                    : TextWidth(segment.Text, dpi);
            }

            widest = Math.Max(widest, width);
        }

        return widest;
    }

    /// <summary>Chiều cao một dòng (DIP), làm tròn lên đúng pixel để các dòng không nhòe.</summary>
    private double LineHeight(int dpi)
    {
        PrepareCache(dpi);
        if (_lineHeight == 0)
        {
            _lineHeight = ToDip(ToPixels(Format("Ag", 0, dpi).Height, dpi), dpi);
        }

        return _lineHeight;
    }

    private double TextWidth(string text, int dpi)
    {
        PrepareCache(dpi);
        if (!_widths.TryGetValue(text, out var width))
        {
            if (_widths.Count >= TextCacheLimit)
            {
                _widths.Clear();
            }

            width = Format(text, 0, dpi).WidthIncludingTrailingWhitespace;
            _widths[text] = width;
        }

        return width;
    }

    private FormattedText Text(string text, uint rgb, int dpi)
    {
        PrepareCache(dpi);
        if (!_texts.TryGetValue((text, rgb), out var formatted))
        {
            if (_texts.Count >= TextCacheLimit)
            {
                _texts.Clear();
            }

            formatted = Format(text, rgb, dpi);
            _texts[(text, rgb)] = formatted;
        }

        return formatted;
    }

    /// <summary>Số đo chữ phụ thuộc DPI (pixelsPerDip) → đổi DPI thì bỏ hết bộ nhớ đệm.</summary>
    private void PrepareCache(int dpi)
    {
        if (dpi == _cacheDpi)
        {
            return;
        }

        _cacheDpi = dpi;
        _lineHeight = 0;
        _widths.Clear();
        _texts.Clear();
    }

    private FormattedText Format(string text, uint rgb, int dpi) => new(
        text, Culture, FlowDirection.LeftToRight, Typeface, FontSize, Brush(0xFF000000 | rgb), dpi / 96d);

    private static DrawingVisual Draw(Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        TextOptions.SetTextFormattingMode(visual, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Grayscale);
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var context = visual.RenderOpen())
        {
            draw(context);
        }

        return visual;
    }

    /// <summary>DIB section top-down 32bpp đã chọn vào memory DC.</summary>
    private static MeterBitmap? CreateBitmap(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return null;
        }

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

        var old = Gdi32.SelectObject(dc, bitmap);
        return new MeterBitmap(dc, bitmap, old, bits, width, height);
    }

    private SolidColorBrush Brush(uint argb)
    {
        if (!_brushes.TryGetValue(argb, out var brush))
        {
            brush = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
            brush.Freeze();
            _brushes[argb] = brush;
        }

        return brush;
    }

    private static int ToPixels(double dip, int dpi) => (int)Math.Ceiling(dip * dpi / 96d);

    private static double ToDip(int pixels, int dpi) => pixels * 96d / dpi;

    /// <summary>Làm tròn toạ độ DIP về đúng ranh giới pixel thiết bị.</summary>
    private static double Snap(double dip, int dpi) => Math.Round(dip * dpi / 96d) * 96d / dpi;
}

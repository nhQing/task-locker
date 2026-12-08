namespace TaskLocker.Core.Models;

/// <summary>
/// Icon ứng dụng dưới dạng pixel thô, độc lập UI framework.
/// Định dạng: 32bpp BGRA, alpha <b>premultiplied</b> (tương ứng PixelFormats.Pbgra32 của WPF),
/// hàng trên cùng trước, stride = Width * 4.
/// </summary>
public sealed class AppIcon
{
    public AppIcon(int width, int height, byte[] pixels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(pixels);
        if (pixels.Length != width * height * 4)
        {
            throw new ArgumentException("Pixel buffer size must equal width * height * 4.", nameof(pixels));
        }

        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }
    public int Height { get; }
    public int Stride => Width * 4;

    /// <summary>Buffer Pbgra32. Không sửa trực tiếp — icon được cache và dùng chung.</summary>
    public byte[] Pixels { get; }
}

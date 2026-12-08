using System.Windows.Media;
using System.Windows.Media.Imaging;
using TaskLocker.Core.Models;
using TaskLocker.Core.Monitoring;

namespace TaskLocker.Platform.Windows.Taskbar;

/// <summary>
/// Icon RAM/CPU/App của ô chỉ số, giải mã sẵn ra pixel Pbgra32 ở vài kích thước (100%–200% DPI).
/// Giải mã bằng WIC (bộ thu nhỏ chất lượng cao) MỘT LẦN trên luồng tạo — luồng của ô chỉ đọc mảng byte,
/// không cần WPF Dispatcher.
/// </summary>
internal sealed class MeterIconSet
{
    private static readonly int[] Sizes = [16, 20, 24, 28, 32];

    private readonly Dictionary<(MeterIcon Icon, int Size), AppIcon> _icons = [];

    private MeterIconSet()
    {
    }

    public static MeterIconSet LoadEmbedded()
    {
        var set = new MeterIconSet();
        foreach (var (icon, name) in new[] { (MeterIcon.Ram, "ram"), (MeterIcon.Cpu, "cpu"), (MeterIcon.Apps, "apps") })
        {
            using var resource = typeof(MeterIconSet).Assembly.GetManifestResourceStream($"TaskLocker.Taskbar.{name}.png");
            if (resource is null)
            {
                continue;
            }

            using var buffer = new MemoryStream();
            resource.CopyTo(buffer);
            var bytes = buffer.ToArray();
            foreach (var size in Sizes)
            {
                set._icons[(icon, size)] = Decode(bytes, size);
            }
        }

        return set;
    }

    /// <summary>Icon nhỏ nhất có cạnh ≥ <paramref name="size"/> (không có thì lớn nhất).</summary>
    public AppIcon? Get(MeterIcon icon, int size)
    {
        var chosen = Sizes.FirstOrDefault(s => s >= size, Sizes[^1]);
        return _icons.GetValueOrDefault((icon, chosen));
    }

    private static AppIcon Decode(byte[] png, int size)
    {
        using var stream = new MemoryStream(png);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.DecodePixelWidth = size;
        image.DecodePixelHeight = size;
        image.EndInit();
        image.Freeze();

        var converted = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
        var pixels = new byte[size * size * 4];
        converted.CopyPixels(pixels, size * 4, 0);
        return new AppIcon(size, size, pixels);
    }
}

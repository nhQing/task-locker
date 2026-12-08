using System.Windows.Media.Imaging;
using TaskLocker.Core.Monitoring;

namespace TaskLocker.Platform.Windows.Taskbar;

/// <summary>
/// Icon RAM/CPU/App của ô chỉ số, giải mã sẵn bằng WIC (bộ thu nhỏ chất lượng cao) ở vài kích thước
/// (100%–200% DPI). Ảnh đã Freeze → dùng được trên luồng của ô.
/// </summary>
internal sealed class MeterIconSet
{
    private static readonly int[] Sizes = [16, 20, 24, 28, 32];

    private readonly Dictionary<(MeterIcon Icon, int Size), BitmapSource> _icons = [];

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

    /// <summary>Icon nhỏ nhất có cạnh ≥ <paramref name="pixels"/> (không có thì lớn nhất).</summary>
    public BitmapSource? Get(MeterIcon icon, int pixels)
    {
        var chosen = Sizes.FirstOrDefault(s => s >= pixels, Sizes[^1]);
        return _icons.GetValueOrDefault((icon, chosen));
    }

    private static BitmapImage Decode(byte[] png, int size)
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
        return image;
    }
}

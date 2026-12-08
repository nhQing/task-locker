using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TaskLocker.Core.Abstractions;

namespace TaskLocker.App.Infrastructure;

/// <summary>
/// Chuyển <see cref="Core.Models.AppIcon"/> (Pbgra32) thành ImageSource WPF đã Freeze —
/// tạo được trên thread nền và dùng trên UI thread. Cache theo AppId + kích thước.
/// </summary>
public sealed class IconImageCache(IAppIconProvider provider)
{
    private readonly ConcurrentDictionary<(string, int), ImageSource?> _cache = new();

    public ImageSource? Get(string appId, string? executablePath, IReadOnlyList<nint> windows, int sizePx)
    {
        if (_cache.TryGetValue((appId, sizePx), out var cached))
        {
            return cached;
        }

        var icon = provider.GetIcon(appId, executablePath, windows, sizePx);
        ImageSource? image = null;
        if (icon is not null)
        {
            var bitmap = BitmapSource.Create(icon.Width, icon.Height, 96, 96, PixelFormats.Pbgra32, null, icon.Pixels, icon.Stride);
            bitmap.Freeze();
            image = bitmap;
        }

        if (image is not null || executablePath is not null)
        {
            _cache[(appId, sizePx)] = image;
        }

        return image;
    }
}

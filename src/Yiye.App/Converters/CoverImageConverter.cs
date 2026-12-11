using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Yiye.Converters;

public sealed class CoverImageConverter : IValueConverter
{
    public const int DefaultDecodePixelWidth = 1024;
    public const int ShelfDecodePixelWidth = 400;
    private static readonly ConcurrentDictionary<ImageCacheKey, WeakReference<ImageSource>> Cache = new();
    private static readonly SemaphoreSlim ShelfDecoders = new(2);
    private static readonly Dictionary<ImageCacheKey, Task<ImageSource?>> ShelfLoads = [];

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var decodePixelWidth = parameter switch
        {
            int width when width > 0 => width,
            string text when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var width) && width > 0 => width,
            _ => DefaultDecodePixelWidth
        };
        return Load(path, decodePixelWidth);
    }

    internal static async Task<ImageSource?> LoadShelfAsync(string path, int decodePixelWidth, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ImageCacheKey key;
        try
        {
            key = new ImageCacheKey(Path.GetFullPath(path), decodePixelWidth);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }

        Task<ImageSource?>? load;
        lock (ShelfLoads) ShelfLoads.TryGetValue(key, out load);
        if (load is not null) return await load.WaitAsync(cancellationToken).ConfigureAwait(false);

        await ShelfDecoders.WaitAsync(cancellationToken).ConfigureAwait(false);
        lock (ShelfLoads)
        {
            if (ShelfLoads.TryGetValue(key, out load))
            {
                ShelfDecoders.Release();
            }
            else
            {
                // The worker owns the slot so a caller can cancel its wait without canceling other callers.
                load = Task.Run(() => DecodeShelfCover(key));
                ShelfLoads.Add(key, load);
            }
        }
        return await load.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static ImageSource? DecodeShelfCover(ImageCacheKey key)
    {
        try { return Load(key.Path, key.DecodePixelWidth); }
        finally
        {
            lock (ShelfLoads) ShelfLoads.Remove(key);
            ShelfDecoders.Release();
        }
    }

    internal static ImageSource? FindCached(string path, int decodePixelWidth) =>
        Cache.TryGetValue(new ImageCacheKey(path, decodePixelWidth), out var reference) && reference.TryGetTarget(out var cached)
            ? cached : null;

    private static ImageSource? Load(string path, int decodePixelWidth)
    {
        if (!File.Exists(path)) return null;

        try
        {
            var key = new ImageCacheKey(Path.GetFullPath(path), decodePixelWidth);
            if (FindCached(key.Path, decodePixelWidth) is { } cached) return cached;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = decodePixelWidth;
            image.UriSource = new Uri(key.Path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();

            Cache[key] = new WeakReference<ImageSource>(image);
            RemoveExpiredEntries();
            return image;
        }
        catch
        {
            return null;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static void RemoveExpiredEntries()
    {
        if (Cache.Count <= 256)
        {
            return;
        }

        foreach (var entry in Cache)
        {
            if (!entry.Value.TryGetTarget(out _))
            {
                Cache.TryRemove(entry.Key, out _);
            }
        }
    }

    private readonly record struct ImageCacheKey(string Path, int DecodePixelWidth);
}

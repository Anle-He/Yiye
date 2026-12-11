using System.Globalization;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yiye.Converters;

namespace Yiye.Tests;

public sealed class CoverImageConverterTests
{
    [Fact]
    public async Task LoadShelfAsync_SharesTheDecodedImageAcrossConcurrentRequests()
    {
        var load = typeof(CoverImageConverter).GetMethod("LoadShelfAsync", BindingFlags.Static | BindingFlags.NonPublic)!
            .CreateDelegate<Func<string, int, CancellationToken, Task<ImageSource?>>>();
        var path = Path.Combine(Path.GetTempPath(), "Yiye-Tests-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            const int size = 1024;
            var source = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, new byte[size * size * 4], size * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = File.Create(path)) encoder.Save(stream);

            var preload = load(path, CoverImageConverter.ShelfDecodePixelWidth, CancellationToken.None);
            var alias = Path.Combine(Path.GetDirectoryName(path)!, ".", Path.GetFileName(path));
            var visible = load(alias, CoverImageConverter.ShelfDecodePixelWidth, CancellationToken.None);
            var covers = await Task.WhenAll(preload, visible);
            Assert.NotNull(covers[0]);
            Assert.Same(covers[0], covers[1]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Convert_UsesBoundedDecodeWidthByDefault()
    {
        var path = Path.Combine(Path.GetTempPath(), "Yiye-Tests-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            var pixels = new byte[2048 * 4];
            var source = BitmapSource.Create(2048, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 2048 * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = File.Create(path))
            {
                encoder.Save(stream);
            }

            var image = Assert.IsAssignableFrom<BitmapSource>(new CoverImageConverter().Convert(
                path,
                typeof(ImageSource),
                null!,
                CultureInfo.InvariantCulture));

            Assert.Equal(CoverImageConverter.DefaultDecodePixelWidth, image.PixelWidth);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

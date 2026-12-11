using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Yiye.Presentation;

internal static class CoverAccent
{
    public static SolidColorBrush? FromImage(ImageSource? source)
    {
        if (source is not BitmapSource bitmap) return null;

        const int sampleSize = 24;
        var sample = new TransformedBitmap(bitmap, new ScaleTransform(
            Math.Min(1.0, (double)sampleSize / bitmap.PixelWidth),
            Math.Min(1.0, (double)sampleSize / bitmap.PixelHeight)));
        var colors = new FormatConvertedBitmap(sample, PixelFormats.Bgra32, null, 0);
        var stride = colors.PixelWidth * 4;
        var pixels = new byte[stride * colors.PixelHeight];
        colors.CopyPixels(pixels, stride, 0);

        // Let the most common chromatic area supply the accent, even on covers with white margins.
        var buckets = new (int Count, int Red, int Green, int Blue)[64];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            var (blue, green, red, alpha) = (pixels[index], pixels[index + 1], pixels[index + 2], pixels[index + 3]);
            var lightest = Math.Max(red, Math.Max(green, blue));
            var darkest = Math.Min(red, Math.Min(green, blue));
            if (alpha < 160 || lightest - darkest < 24) continue;

            ref var bucket = ref buckets[(red >> 6) * 16 + (green >> 6) * 4 + (blue >> 6)];
            bucket.Count++;
            bucket.Red += red;
            bucket.Green += green;
            bucket.Blue += blue;
        }

        var winner = buckets.MaxBy(bucket => bucket.Count);
        if (winner.Count == 0) return null;

        // Mix toward a warm neutral to keep a vivid cover from overpowering the text.
        byte Temper(int total, int neutral) => (byte)((total / winner.Count * 3 + neutral * 2) / 5);
        var brush = new SolidColorBrush(Color.FromRgb(Temper(winner.Red, 139), Temper(winner.Green, 123), Temper(winner.Blue, 108)));
        brush.Freeze();
        return brush;
    }
}

using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DDVT.Toolset;

internal static class L5ScreenshotComparison
{
    internal sealed record Sample(long Frame, double Brightness, double Contrast);

    internal static Sample Measure(long frame, BitmapSource image)
    {
        BitmapSource bitmap = image.Format == PixelFormats.Bgr32 ? image :
            new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
        int width = bitmap.PixelWidth, height = bitmap.PixelHeight, stride = checked(width * 4);
        byte[] pixels = new byte[checked(stride * height)];
        bitmap.CopyPixels(pixels, stride, 0);
        double sum = 0, squares = 0;
        int n = 0;
        // Ignore the outermost pixels, which often contain codec padding.
        for (int y = height / 20; y < height - height / 20; y++)
        for (int x = width / 20; x < width - width / 20; x++)
        {
            int p = y * stride + x * 4;
            double l = .2126 * pixels[p + 2] + .7152 * pixels[p + 1] + .0722 * pixels[p];
            sum += l; squares += l * l; n++;
        }
        double mean = sum / Math.Max(1, n);
        return new(frame, mean, Math.Sqrt(Math.Max(0, squares / Math.Max(1, n) - mean * mean)));
    }

    internal static IReadOnlyList<long> Select(IReadOnlyList<Sample> samples, int count)
    {
        if (samples.Count == 0) return [];
        var brightness = samples.OrderBy(s => s.Brightness).ThenBy(s => s.Frame).ToArray();
        var contrast = samples.OrderBy(s => s.Contrast).ThenBy(s => s.Frame).ToArray();
        var br = brightness.Select((s, i) => (s.Frame, Rank: (double)i / Math.Max(1, brightness.Length - 1)))
            .ToDictionary(x => x.Frame, x => x.Rank);
        var cr = contrast.Select((s, i) => (s.Frame, Rank: (double)i / Math.Max(1, contrast.Length - 1)))
            .ToDictionary(x => x.Frame, x => x.Rank);
        var remaining = samples.ToList();
        var chosen = new List<long>();
        double spacing = Math.Max(1.0, samples.Max(x => x.Frame) / 30.0);
        // Cycle through the nine combinations of dark/mid/bright and low/mid/high contrast.
        int[,] targets = { {0,0}, {2,2}, {0,2}, {2,0}, {1,1}, {0,1}, {2,1}, {1,0}, {1,2} };
        for (int i = 0; i < Math.Min(Math.Min(count, 40), samples.Count); i++)
        {
            int b = targets[i % 9, 0], c = targets[i % 9, 1];
            double Score(Sample s)
            {
                double d = Math.Abs(br[s.Frame] - (b + .5) / 3) + Math.Abs(cr[s.Frame] - (c + .5) / 3);
                if (chosen.Count > 0)
                {
                    long distance = chosen.Min(f => Math.Abs(f - s.Frame));
                    d += .2 / (1 + distance / spacing);
                }
                return d;
            }
            var best = remaining.MinBy(s => (Score(s), s.Frame))!;
            chosen.Add(best.Frame); remaining.Remove(best);
        }
        return chosen.OrderBy(f => f).ToArray();
    }
}

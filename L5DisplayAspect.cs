using System.Globalization;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset;

internal static class L5DisplayAspect
{
    internal static double Get(VideoAnalysisResult video, int width, int height)
    {
        if (width <= 0 || height <= 0) return 16.0 / 9;
        if (width == 720 && height is 576 or 480) return 16.0 / 9;
        var track = video.VideoTracks.FirstOrDefault(t =>
            t.Fields.GetValueOrDefault("Width") == width.ToString(CultureInfo.InvariantCulture) &&
            t.Fields.GetValueOrDefault("Height") == height.ToString(CultureInfo.InvariantCulture))
            ?? video.VideoTracks.FirstOrDefault();
        if (track is null) return (double)width / height;

        string display = track.Fields.GetValueOrDefault("DisplayAspectRatio_String", "");
        var ratio = Regex.Match(display, @"(\d+(?:\.\d+)?)\s*[:/]\s*(\d+(?:\.\d+)?)");
        if (ratio.Success &&
            double.TryParse(ratio.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) &&
            double.TryParse(ratio.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0 && n > 0)
            return n / d;
        if (double.TryParse(track.Fields.GetValueOrDefault("DisplayAspectRatio"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out double dar) && dar > 0 && double.IsFinite(dar)) return dar;
        if (double.TryParse(track.Fields.GetValueOrDefault("PixelAspectRatio"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out double sar) && sar > 0 && double.IsFinite(sar)) return width * sar / height;
        return (double)width / height;
    }
}

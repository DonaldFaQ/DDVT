using System.Globalization;
using DDVT.Toolset.Core.Analysis;
using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

internal static class L5FrameDisplay
{
    internal static long ResolveTotal(VideoAnalysisResult video)
    {
        if (long.TryParse(video.FrameCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out long count) && count > 0)
            return count;
        if (video.VideoTracks.Count == 1 &&
            long.TryParse(video.VideoTracks[0].Fields.GetValueOrDefault("FrameCount"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out count) && count > 0)
            return count;
        if (double.IsFinite(video.DurationSeconds) && video.DurationSeconds > 0 &&
            ActiveAreaPreviewService.TryFrameRate(video.FrameRate, out double fps))
        {
            double estimate = video.DurationSeconds * fps;
            if (double.IsFinite(estimate) && estimate >= 1 && estimate < long.MaxValue)
                return (long)Math.Round(estimate);
        }
        return 1;
    }

    internal static string Rate(string rate)
    {
        if (!ActiveAreaPreviewService.TryFrameRate(rate, out double fps) || fps <= 0) return "";
        int decimals = Math.Max(0, 5 - ((int)Math.Floor(Math.Log10(fps)) + 1));
        return fps.ToString("F" + decimals, CultureInfo.InvariantCulture) + " FPS";
    }

    internal static void Set(TextBox box, long current, long total)
    {
        box.Text = current.ToString(CultureInfo.InvariantCulture);
    }

    internal static void Attach(TextBox box, Func<long> current, Func<long> total, Action commit)
    {
        box.GotKeyboardFocus += (_, _) =>
        {
            box.Text = current().ToString(CultureInfo.InvariantCulture);
            box.SelectAll();
        };
        box.LostKeyboardFocus += (_, _) =>
        {
            if (long.TryParse(box.Text, NumberStyles.None, CultureInfo.InvariantCulture, out long value) && value != current())
                commit();
            Set(box, current(), total());
        };
    }
}

using DDVT.Toolset.Core.Analysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DDVT.Toolset;

internal static class AreaPixelLabels
{
        private static Brush VideoBrush => DdvtPalette.Get("TextMain");
    private static Brush MatchBrush => DdvtPalette.Get("SuccessText");
    private static Brush DifferenceBrush => DdvtPalette.Get("WarningText");

    internal static void Render(TextBlock label, string side, int video, int? rpu, bool stacked)
    {
        label.Inlines.Clear();
        label.Foreground = VideoBrush;
        label.TextAlignment = TextAlignment.Center;
        label.ToolTip = T(side);
        if (!stacked) label.Inlines.Add(new Run(T(side) + ": ") { Foreground = VideoBrush });
        label.Inlines.Add(new Run(T("Video") + $" {video} px") { Foreground = VideoBrush });
        if (rpu is not int value) return;
        if (stacked) label.Inlines.Add(new LineBreak());
        else label.Inlines.Add(new Run(" · ") { Foreground = VideoBrush });
        label.Inlines.Add(new Run($"RPU {value} px")
        {
            Foreground = value == video ? MatchBrush : DifferenceBrush
        });
    }
}
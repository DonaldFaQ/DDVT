using System.Windows.Media;

namespace DDVT.Toolset;

internal static class FixedPlotColors
{
    internal static readonly IReadOnlyDictionary<string, SolidColorBrush> Brushes = Create();

    private static IReadOnlyDictionary<string, SolidColorBrush> Create()
    {
        var colors = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PlotPaper"] = "#FFFFFF",
            ["PlotInk"] = "#000000",
            ["PlotMean"] = "#FF0000",
            ["PlotBitrateGrid"] = "#3C5A5A5A",
            ["PlotBitrateFill"] = "#3A3669DC",
            ["PlotBitrateLine"] = "#3065E1",
            ["PlotBlue"] = "#CCD7F4",
            ["PlotPurple"] = "#8E70C3",
            ["PlotBlueLine"] = "#4167FF",
            ["PlotPurpleLine"] = "#4F00A0",
            ["PlotHdrGrid"] = "#D2D2D2",
            ["PlotHdrAxis"] = "#1E1E1E"
        };
        return colors.ToDictionary(pair => pair.Key, pair =>
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(pair.Value)!);
            brush.Freeze();
            return brush;
        }, StringComparer.Ordinal);
    }
}
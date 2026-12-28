using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ShapePath = System.Windows.Shapes.Path;
using System.Text.RegularExpressions;

namespace DDVT.Toolset;

internal static class InfoVectorBadge
{
    private static readonly Geometry Clock = Geometry.Parse("M8,1 A7,7 0 1 1 7.99,1 Z M8,4 V8 L11,10");
    private static readonly Geometry Screen = Geometry.Parse("M1,2 H15 V12 H1 Z M8,12 V15 M5,15 H11");
    private static readonly Geometry Frames = Geometry.Parse("M4,1 H15 V11 H4 Z M1,5 H3 M1,5 V15 H12 V12");
    private static readonly Geometry Rate = Geometry.Parse("M1,4 H11 V12 H1 Z M11,7 L15,4 V12 L11,9 Z");
    private static readonly Geometry Palette = Geometry.Parse("M8,1 C3,1 1,4 1,8 C1,13 5,15 9,15 C12,15 12,12 10,11 C9,9 12,9 14,8 C17,5 13,1 8,1 Z M5,6 A1,1 0 1 1 4.99,6 M9,4 A1,1 0 1 1 8.99,4");
    private static readonly Geometry Area = Geometry.Parse("M1,6 V1 H6 M10,1 H15 V6 M15,10 V15 H10 M6,15 H1 V10 M4,4 H12 V12 H4 Z");
    private static readonly Geometry Chip = Geometry.Parse("M3,3 H13 V13 H3 Z M6,6 H10 V10 H6 Z M6,1 V3 M10,1 V3 M6,13 V15 M10,13 V15 M1,6 H3 M1,10 H3 M13,6 H15 M13,10 H15");
    private static readonly Geometry Warning = Geometry.Parse("M8,1 L15,14 H1 Z M8,5 V9 M8,11 V12");
    private static readonly Geometry Exclamation = Geometry.Parse("M8,1 V10 M8,13 V14");
    private static readonly Geometry Info = Geometry.Parse("M8,1 A7,7 0 1 1 7.99,1 Z M8,7 V12 M8,4 V5");

    internal static StackPanel WarningLabel(string prefix, string value, Brush color)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Icon(Warning, color));
        row.Children.Add(new TextBlock { Text = prefix, Foreground = color, FontSize = 13,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrEmpty(value)) row.Children.Add(CodecVectorBadge.Create(value, color) ?? Create(value, color));
        return row;
    }
    internal static FrameworkElement InfoIcon(Brush color) => Icon(Info, color);
    internal static FrameworkElement ChipIcon(Brush color) => Icon(Chip, color);
    internal static FrameworkElement AreaIcon(Brush color) => Icon(Area, color);
    internal static FrameworkElement WarningIcon(Brush color) => Icon(Warning, color);
    internal static FrameworkElement ExclamationIcon(Brush color) => Icon(Exclamation, color);

    private static ShapePath Icon(Geometry geometry, Brush color) => new()
    {
        Data = geometry, Stroke = color, StrokeThickness = 1.4,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round, Width = 15, Height = 15, Stretch = Stretch.Uniform,
        Margin = new Thickness(0,0,5,0), VerticalAlignment = VerticalAlignment.Center
    };

    internal static FrameworkElement Create(string text, Brush color, string? displayText = null)
    {
        bool warning = text.TrimStart().StartsWith("⚠", StringComparison.Ordinal);
        string value = text.Trim().TrimStart('⚠', '\uFE0F', '!', ' ');
        Geometry icon = text.TrimStart().StartsWith("⚠", StringComparison.Ordinal) ? Warning
            : Regex.IsMatch(value, @"^\d{1,3}:\d{2}:\d{2}(?:/\d{1,3}:\d{2}:\d{2})?$") ? Clock
            : Regex.IsMatch(value, @"\d\s*[x×]\s*\d", RegexOptions.IgnoreCase) ? Screen
            : value.Contains("FPS", StringComparison.OrdinalIgnoreCase) ? Rate
            : (Regex.IsMatch(value, @"^(?:(?:BL|EL):\s*(?:\d+|N/A)|(?:\d+|N/A)/\d+)$", RegexOptions.IgnoreCase) || value.Contains(T("Frames"), StringComparison.OrdinalIgnoreCase)) ? Frames
            : value.Contains("Active Area", StringComparison.OrdinalIgnoreCase) ? Area
            : value.Contains("P3", StringComparison.OrdinalIgnoreCase) || value.Contains("BT.", StringComparison.OrdinalIgnoreCase) ? Palette
            : value.Equals("RPU", StringComparison.OrdinalIgnoreCase) ? Chip : Info;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Icon(icon, color));
        row.Children.Add(new TextBlock { Text = warning ? (displayText ?? text).TrimStart('⚠', '\uFE0F', '!', ' ') : displayText ?? text, Foreground = color, FontSize = 13,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }
}

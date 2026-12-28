using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ShapePath = System.Windows.Shapes.Path;

namespace DDVT.Toolset;

/// <summary>Shared vector marks for dynamic-range badges.</summary>
internal static class DynamicRangeVectorBadge
{
    private static readonly Geometry Dolby = Geometry.Parse("M0,0 H4 C11,0 11,14 4,14 H0 Z M22,0 H18 C11,0 11,14 18,14 H22 Z");
    private static readonly Geometry Range = Geometry.Parse("M0,6 L4,5 4,12 0,11 Z M4,4 L8,3 8,13 4,12 Z M8,2 L12,1 12,14 8,13 Z M12,0 L16,0 16,15 12,14 Z");
    private static readonly Geometry Hlg = Geometry.Parse("M1,14 H17 M2,12 C6,12 8,11 10,8 C12,5 14,3 17,2 M2,8 L7,3 M2,4 L4,2");
    private static readonly Geometry Sun = Geometry.Parse("M8,3 A5,5 0 1 1 7.99,3 Z M8,0 V2 M8,14 V16 M0,8 H2 M14,8 H16 M2,2 L4,4 M12,12 L14,14 M2,14 L4,12 M12,4 L14,2");

    internal static FrameworkElement DolbySymbol(Brush color) => new ShapePath
    {
        Data = Dolby, Fill = color, Width = 22, Height = 14, Stretch = Stretch.Uniform
    };

    internal static FrameworkElement Hdr10PlusSymbol(Brush color) => new ShapePath
    {
        Data = Range, Fill = color, Width = 22, Height = 14, Stretch = Stretch.Fill
    };

    internal static FrameworkElement? Create(string text, Brush color, bool includeMissingProfile = true, string? displayText = null)
    {
        string value = text.Trim();
        if (value.Equals("IPT-PQ-C2", StringComparison.OrdinalIgnoreCase))
        {
            var ipt = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var symbol = DolbySymbol(color);
            symbol.Margin = new Thickness(0, 0, 5, 0);
            ipt.Children.Add(symbol);
            ipt.Children.Add(new TextBlock { Text = "IPT-PQ-C2", Foreground = color, FontSize = 13,
                FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            return ipt;
        }
        string? name = new[] { "Dolby Vision", "HDR10+", "HDR10", "SDR", "HDR", "HLG", "DV" }
            .FirstOrDefault(n => value.StartsWith(n, StringComparison.OrdinalIgnoreCase) &&
                (value.Length == n.Length || value[n.Length] is ' ' or '·' or '('));
        if (name is null) return null;
        bool dolby = name is "Dolby Vision" or "DV";
        bool sdr = name == "SDR";
        bool hlg = name == "HLG";
        string shown = (displayText ?? value).Trim();
        bool sameBrand = shown.StartsWith(name, StringComparison.OrdinalIgnoreCase);
        string suffix = sameBrand ? shown[name.Length..] : "";
        if (includeMissingProfile && dolby && !suffix.Contains("Profile", StringComparison.OrdinalIgnoreCase) &&
            sameBrand && !System.Text.RegularExpressions.Regex.IsMatch(suffix, @"\d"))
            suffix = " " + T("Profile") + " N/A" + suffix;

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, ToolTip = value };
        System.Windows.Controls.ToolTipService.SetIsEnabled(row, false);
        row.Children.Add(new ShapePath
        {
            Data = dolby ? Dolby : hlg ? Hlg : sdr ? Sun : Range,
            Fill = sdr || hlg ? null : color, Stroke = sdr || hlg ? color : null, StrokeThickness = sdr || hlg ? 1.3 : 0,
            Width = dolby ? 22 : 16, Height = 14, Stretch = Stretch.Uniform,
            Margin = new Thickness(0,0,5,0), VerticalAlignment = VerticalAlignment.Center
        });
        if (sameBrand) row.Children.Add(Wordmark(dolby ? "Dolby Vision" : name, color, !dolby && !sdr));
        else row.Children.Add(new TextBlock { Text = shown, Foreground = color, FontSize = 13,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        if (suffix.Length > 0)
            row.Children.Add(new TextBlock { Text = suffix.TrimStart(), Foreground = color, FontSize = 13, Margin = new Thickness(5,0,0,0),
                FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private static FrameworkElement Wordmark(string text, Brush color, bool italic)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Arial"), italic ? FontStyles.Italic : FontStyles.Normal,
                FontWeights.Black, FontStretches.Normal), 15, color, 1);
        return new ShapePath { Data = formatted.BuildGeometry(new Point(0,0)), Fill = color,
            Stretch = Stretch.Uniform, Width = Math.Max(1, formatted.Width), Height = 15,
            VerticalAlignment = VerticalAlignment.Center };
    }
}

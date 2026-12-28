using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ShapePath = System.Windows.Shapes.Path;

namespace DDVT.Toolset;

/// <summary>Theme-colored vector wordmarks for codec badges.</summary>
internal static class CodecVectorBadge
{
    private static readonly string[] Video =
    [
        "MPEG-4 VISUAL", "MPEG VIDEO", "JPEG 2000", "HEVC", "AVC", "AV1", "VP9", "VP8",
        "VC-1", "JPEG", "PNG", "FFV1", "VVC", "EVC", "APV", "H.264", "H.265", "H.266"
    ];
    private static readonly string[] Audio =
    [
        "MPEG-H 3D AUDIO", "DOLBY TRUEHD", "TRUEHD", "E-AC-3", "AC-3", "MLP FBA", "MPEG AUDIO",
        "AAC", "DTS", "MLP", "FLAC", "OPUS", "ALAC", "MP3", "MP2", "VORBIS", "PCM"
    ];
    private static readonly Geometry Film = Geometry.Parse("M1,2 H17 V14 H1 Z M5,2 V14 M13,2 V14 M1,6 H5 M1,10 H5 M13,6 H17 M13,10 H17");
    private static readonly Geometry Wave = Geometry.Parse("M1,8 H3 L5,4 7,12 9,1 11,15 13,5 15,8 H17");

    internal static FrameworkElement? Create(string text, Brush color)
    {
        string trimmed = text.Trim();
        string? Find(IEnumerable<string> names) => names.FirstOrDefault(name =>
            trimmed.StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
            (trimmed.Length == name.Length || trimmed[name.Length] is ' ' or '-' or '·' or '('));
        string? video = Find(Video);
        string? audio = video is null ? Find(Audio) : null;
        string? name = video ?? audio;
        if (name is null) return null;

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = trimmed };
        System.Windows.Controls.ToolTipService.SetIsEnabled(row, false);
        row.Children.Add(new ShapePath
        {
            Data = video is not null ? Film : Wave, Stroke = color, StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, Width = 17, Height = 14,
            Stretch = Stretch.Uniform, Margin = new Thickness(0,0,5,0), VerticalAlignment = VerticalAlignment.Center
        });
        var formatted = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), video is not null ? FontStyles.Italic : FontStyles.Normal,
                FontWeights.Bold, FontStretches.Normal), 13, color, 1);
        var wordmark = new ShapePath { Data = formatted.BuildGeometry(new Point(0, 0)), Fill = color,
            Stretch = Stretch.Uniform, Width = Math.Max(1, formatted.Width), Height = 13,
            VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(wordmark);
        string suffix = trimmed[name.Length..];
        if (suffix.Length > 0)
            row.Children.Add(new TextBlock { Text = suffix, Foreground = color, FontSize = 13,
                FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }
}
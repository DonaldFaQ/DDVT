using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DDVT.Toolset;

/// <summary>Shared badges for detected values in module summaries.</summary>
public static class DetectedValueBadges
{
    private static string LocalizeBadgeText(string text)
    {
        var profile = System.Text.RegularExpressions.Regex.Match(text,
            @"^(Dolby Vision|HDR10\+) Profile (\d+(?:\.\d+)?|[AB])\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (profile.Success)
        {
            string key = profile.Groups[1].Value.Equals("HDR10+", StringComparison.OrdinalIgnoreCase)
                ? "HDR10+ Profile {0}" : "Dolby Vision Profile {0}";
            return T(key, profile.Groups[2].Value) + text[profile.Length..];
        }
        string translated = T(text);
        if (translated != text) return translated;
        translated = System.Text.RegularExpressions.Regex.Replace(text, @"\bProfile\b", _ => T("Profile"));
        translated = System.Text.RegularExpressions.Regex.Replace(translated, @"\bFrames\b", _ => T("Frames"));
        return translated;
    }

    public static Border UnsupportedAudio(string codec, bool small = false) => UnsupportedCodec(codec, false, small);
    public static Border UnsupportedAudioSummary() => UnsupportedCodec("", false, false);
    public static Border UnsupportedVideo(string codec, bool small = false) => UnsupportedCodec(codec, true, small);

    private static Border UnsupportedCodec(string codec, bool video, bool small)
    {
        var yellow = new SolidColorBrush(Color.FromRgb(255, 213, 79));
        string key = video ? "Unsupported video format: {0}" : "Unsupported audio codec: {0}";
        const string marker = "__CODEC__";
        bool summary = !video && string.IsNullOrEmpty(codec);
        string prefix = summary ? T("Unsupported audio codec") : T(key, marker).Replace(marker, "").TrimEnd() + " ";
        var label = InfoVectorBadge.WarningLabel(prefix, codec, yellow);
        label.Tag = (video, codec);
        var badge = new Border
        {
            Child = label, BorderBrush = yellow, BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromRgb(48, 40, 0)),
            VerticalAlignment = VerticalAlignment.Center
        };
        if (small) DdvtSharpBadge.ApplySmallInfo(badge);
        else DdvtSharpBadge.ApplyInfo(badge);
        return badge;
    }

    public static void AddUnsupportedVideo(InlineCollection target, string codec)
    {
        target.Add(new InlineUIContainer(UnsupportedVideo(codec)) { BaselineAlignment = BaselineAlignment.Center });
    }

    public static void AddUnsupportedAudio(InlineCollection target, string codec)
    {
        target.Add(new InlineUIContainer(UnsupportedAudio(codec)) { BaselineAlignment = BaselineAlignment.Center });
    }
    public static Brush Green => (Brush)Application.Current.FindResource("SuccessText");
    internal static Brush InfoText => (Brush)Application.Current.FindResource("TextMain");
    internal static Brush MutedInfoGreen
    {
        get
        {
            var green = ((SolidColorBrush)Green).Color;
            var text = ((SolidColorBrush)InfoText).Color;
            static byte Mix(byte a, byte b) => (byte)Math.Round(a * 0.65 + b * 0.35);
            var brush = new SolidColorBrush(Color.FromRgb(Mix(green.R,text.R), Mix(green.G,text.G), Mix(green.B,text.B)));
            brush.Freeze();
            return brush;
        }
    }
    internal static Thickness InfoPadding => InfoBadgeMetrics.Standard.Padding;
    // Info Badge Standard: adjacent badge margins add up to the shared spacing.
    public static double InfoSpacing => InfoBadgeMetrics.Standard.Spacing;
    public static Thickness InfoMargin => new(InfoSpacing / 2);
    public static Thickness InfoFirstRowMargin => new(InfoSpacing / 2, InfoSpacing / 2, InfoSpacing / 2, 0);
    public static Thickness InfoLastRowMargin => new(InfoSpacing / 2, 0, InfoSpacing / 2, InfoSpacing / 2);
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(DetectedValueBadges), new PropertyMetadata("", OnTextChanged));

    public static string GetText(DependencyObject obj) => (string)obj.GetValue(TextProperty);
    public static void SetText(DependencyObject obj, string value) => obj.SetValue(TextProperty, value);

    private static void OnTextChanged(DependencyObject obj, DependencyPropertyChangedEventArgs e)
    {
        if (obj is TextBlock target) Render(target, e.NewValue as string ?? "");
    }

    public static void Render(TextBlock target, string text)
    {
        target.Inlines.Clear();
        foreach (string part in text.Split("    ·    ", StringSplitOptions.RemoveEmptyEntries))
            Add(target.Inlines, part, Green);
    }

    /// <summary>Renders all four offsets in one badge. Video detection is the reference.</summary>
    public static void RenderActiveArea(TextBlock target, DDVT.Toolset.Core.Analysis.ActiveArea area,
        bool rpu = false, DDVT.Toolset.Core.Analysis.ActiveArea? reference = null, bool append = false)
    {
        if (!append) target.Inlines.Clear();

        var warning = (Brush)Application.Current.FindResource("WarningText");
        bool mismatch = rpu && reference is not null && !reference.Matches(area);
        var labelColor = mismatch ? warning : MutedInfoGreen;
        var content = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        content.Inlines.Add(new Run((mismatch ? "⚠ " : "") +
            T(rpu ? "RPU Active Area" : "Active Area") + ": ") { Foreground = labelColor });
        void Offset(string format, int value, int? expected, bool comma)
        {
            content.Inlines.Add(new Run(T(format, value)) { Foreground = mismatch && expected != value ? warning : labelColor });
            if (comma) content.Inlines.Add(new Run(", ") { Foreground = labelColor });
        }
        Offset("Top: {0} px", area.Top, reference?.Top, true);
        Offset("Bottom: {0} px", area.Bottom, reference?.Bottom, true);
        Offset("Left: {0} px", area.Left, reference?.Left, true);
        Offset("Right: {0} px", area.Right, reference?.Right, false);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.ToolTip = T(rpu ? "RPU Active Area" : "Active Area") + ": " +
            T("Top: {0} px, Bottom: {1} px, Left: {2} px, Right: {3} px", area.Top, area.Bottom, area.Left, area.Right);
        row.Children.Add(InfoVectorBadge.AreaIcon(labelColor));
        row.Children.Add(content);
        var border = new Border { Child = row, BorderBrush = mismatch ? warning : (Brush)Application.Current.FindResource("SuccessBorder"), BorderThickness = new Thickness(1),
            Background = (Brush)Application.Current.FindResource(mismatch ? "WarningBackground" : "Ui071724"),
            CornerRadius = new CornerRadius(6), Padding = InfoPadding, Margin = InfoMargin,
            VerticalAlignment = VerticalAlignment.Center };
        DdvtSharpBadge.ApplyInfo(border);
        AddInlineBadge(target.Inlines, border);
    }
    private static void AddInlineBadge(InlineCollection target, Border badge, double? spacing = null)
    {
        // The enclosing frame supplies the other half of the outer gap.
        // Apply explicit compact spacing after the badge style has set its defaults.
        if (spacing is double gap) badge.Margin = new Thickness(gap / 2);
        target.Add(new InlineUIContainer(badge) { BaselineAlignment = BaselineAlignment.Center });
    }
    public static void Add(InlineCollection target, string text, Brush color, bool small = false, double? spacing = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        // Video analysis may report both formats in one value.
        var formats = System.Text.RegularExpressions.Regex.Split(text,
            @"\s+(?:&|\+|/)\s+(?=(?:Dolby Vision|HDR10\+))",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (formats.Length > 1)
        {
            foreach (string format in formats) Add(target, format, color, small, spacing);
            return;
        }
        // Preserve comparison colors supplied by callers. Only ordinary info
        // badges are normalized to the theme's primary text color.
        bool dynamicHdr = System.Text.RegularExpressions.Regex.IsMatch(text.Trim(),
            @"^(?:Dolby Vision|DV|HDR10[+⁺])(?:\s|$|[·(])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        bool greenInfo = ReferenceEquals(color, Green);
        bool normalInfo = greenInfo && (!dynamicHdr || InfoBadgeAnimatedOutline.Enabled);
        if (normalInfo) color = MutedInfoGreen;
        FrameworkElement? codecLabel = CodecVectorBadge.Create(text, color);
        string displayText = LocalizeBadgeText(text);
        FrameworkElement label = codecLabel ?? DynamicRangeVectorBadge.Create(text, color, displayText: displayText)
            ?? InfoVectorBadge.Create(text, color, displayText);
        var border = new Border { Child = label, BorderBrush = normalInfo ? (Brush)Application.Current.FindResource("SuccessBorder") : color, BorderThickness = new Thickness(1),
            Background = (Brush)Application.Current.FindResource(normalInfo || !ReferenceEquals(color, Green) ? "Ui071724" : "SuccessBackground"), CornerRadius = new CornerRadius(6),
            Padding = InfoPadding, VerticalAlignment = VerticalAlignment.Center };
        if (small) DdvtSharpBadge.ApplySmallInfo(border);
        else DdvtSharpBadge.ApplyInfo(border);
        AddInlineBadge(target, border, spacing);
    }
}

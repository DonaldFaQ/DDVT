using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDVT.Toolset;

internal static class DdvtSharpBadge
{
    internal static void ApplyInfo(Border frame) => ApplyInfo(frame, InfoBadgeMetrics.Standard);
    internal static void ApplyBatchInfo(Border frame) => ApplyInfo(frame, InfoBadgeMetrics.Batch);

internal static void ApplySmallInfo(Border frame)
    {
        if (frame.Child is FrameworkElement content)
        {
            System.Windows.Documents.TextElement.SetFontSize(content, InfoBadgeMetrics.Standard.FontSize);
            double scale = InfoBadgeMetrics.Small.FontSize / InfoBadgeMetrics.Standard.FontSize;
            content.LayoutTransform = new ScaleTransform(scale, scale);
        }
        ApplyInfo(frame, InfoBadgeMetrics.Small);
    }

    private static void ApplyInfo(Border frame, InfoBadgeMetrics metrics)
    {
        InfoBadgeHover.Register(frame);
        if (frame.Child is FrameworkElement content && content.ToolTip is string name &&
            System.Text.RegularExpressions.Regex.IsMatch(name.Trim(),
                @"^(?:Dolby Vision|DV|HDR10[+⁺])(?:\s|$|[·(])",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            InfoBadgeAnimatedOutline.Register(frame);
        var localPadding = frame.ReadLocalValue(Border.PaddingProperty);
        Apply(frame);
        frame.Height = metrics.Height;
        frame.MinHeight = metrics.Height;
        frame.CornerRadius = new CornerRadius(metrics.CornerRadius);
        if (localPadding == DependencyProperty.UnsetValue) frame.Padding = metrics.Padding;

        if (frame.ReadLocalValue(FrameworkElement.MarginProperty) == DependencyProperty.UnsetValue)
            frame.Margin = new Thickness(metrics.Spacing / 2);
        System.Windows.Documents.TextElement.SetFontSize(frame, metrics.FontSize);
    }

    internal static void Apply(Border frame)
    {
        TextShadowRules.SetDisabled(frame, true);
        frame.UseLayoutRounding = true;
        frame.SnapsToDevicePixels = true;
        frame.MinHeight = 24;
        frame.CornerRadius = new CornerRadius(12);
        if (frame.ReadLocalValue(Border.PaddingProperty) == DependencyProperty.UnsetValue)
            frame.Padding = new Thickness(10, 0, 10, 0);
        frame.BorderThickness = new Thickness(1);
        frame.VerticalAlignment = VerticalAlignment.Center;
        if (frame.Child is TextBlock text)
        {
            TextShadowRules.SetDisabled(text, true);
            text.FontSize = 13;
            text.FontWeight = FontWeights.SemiBold;
            text.VerticalAlignment = VerticalAlignment.Center;
            text.SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(text, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(text, TextRenderingMode.ClearType);
        }
    }
}

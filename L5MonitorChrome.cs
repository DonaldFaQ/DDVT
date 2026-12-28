using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DDVT.Toolset;

internal static class L5MonitorChrome
{
    internal const double StandardOuterWidth = 880;
    internal const double StandardContentWidth = 858;
    internal const double StandardTotalHeight = StandardContentWidth * 9 / 16 + 126;

    internal static double HeightForWidth(double width) => width * StandardTotalHeight / StandardOuterWidth;
    internal static double WidthForHeight(double height) => height * StandardOuterWidth / StandardTotalHeight;

    internal static void Attach(FrameworkElement enclosure, Border bezel, Border trim,
        Ellipse led, System.Windows.Shapes.Path stand, RowDefinition standRow, FrameworkElement controls,
        params FrameworkElement[] overlays)
    {
        var controlScale = new ScaleTransform();
        controls.LayoutTransform = controlScale;
        var overlayScales = overlays.Select(element =>
        {
            var scale = new ScaleTransform();
            element.LayoutTransform = scale;
            return (element, scale, margin: element.Margin);
        }).ToArray();
        enclosure.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged || e.NewSize.Width <= 0) return;
            double factor = e.NewSize.Width / StandardOuterWidth;
            bezel.Padding = new Thickness(10 * factor, 0, 10 * factor, 8 * factor);
            bezel.BorderThickness = new Thickness(factor);
            trim.BorderThickness = new Thickness(factor);
            trim.Margin = new Thickness(9 * factor, 38 * factor, 9 * factor, 62 * factor);
            trim.CornerRadius = new CornerRadius(3 * factor);
            bezel.CornerRadius = new CornerRadius(10 * factor);
            led.Width = led.Height = 4 * factor;
            led.Margin = new Thickness(0, 0, 14 * factor, 6 * factor);
            stand.Width = 180 * factor;
            stand.Height = 26 * factor;
            standRow.Height = new GridLength(26 * factor);
            controlScale.ScaleX = controlScale.ScaleY = factor;
            foreach (var (element, scale, margin) in overlayScales)
            {
                scale.ScaleX = scale.ScaleY = factor;
                element.Margin = new Thickness(margin.Left * factor, margin.Top * factor,
                    margin.Right * factor, margin.Bottom * factor);
            }
        };
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDVT.Toolset;

/// <summary>Scales the green header badges with the monitor bezel.</summary>
internal static class L5MonitorBadgeBar
{
    // Default L5 window (900) minus the root margin (2 × 10)
    // and the monitor border and padding (2 × 11).
    private const double DesignWidth = 900 - 20 - 22;
    private const double DesignHeight = 38;

    internal static FrameworkElement Create(TextBlock information, TextBlock formats)
    {
        var host = new Grid { Height = DesignHeight, ClipToBounds = true };
        var scale = new ScaleTransform(1, 1);
        var row = new Grid { Width = DesignWidth, Height = DesignHeight, LayoutTransform = scale,
            VerticalAlignment = VerticalAlignment.Center };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        information.VerticalAlignment = formats.VerticalAlignment = VerticalAlignment.Center;
        formats.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(formats, 1);
        row.Children.Add(information);
        row.Children.Add(formats);
        host.Children.Add(row);
        host.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged || e.NewSize.Width <= 0) return;
            double factor = e.NewSize.Width / DesignWidth;
            scale.ScaleX = scale.ScaleY = factor;
            host.Height = DesignHeight * factor;
        };
        return host;
    }
}

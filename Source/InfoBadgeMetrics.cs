using System.Windows;

namespace DDVT.Toolset;

internal sealed record InfoBadgeMetrics(double Height, double FontSize, double CornerRadius, double Spacing, Thickness Padding)
{

    internal static readonly InfoBadgeMetrics Standard = new(24, 13, 4, 10, new Thickness(10, 0, 10, 0));
    // Info Badge Batch
    internal static readonly InfoBadgeMetrics Batch = new(24, 13, 13, 10, new Thickness(10, 0, 10, 0));
    internal static readonly InfoBadgeMetrics Small = Standard with
    {
        Height = 15,
        FontSize = 8.125,
        CornerRadius = 2.5,
        Spacing = 6.25,
        Padding = new Thickness(6.25, 0, 6.25, 0)
    };
}

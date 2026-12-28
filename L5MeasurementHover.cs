using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDVT.Toolset;

internal static class L5MeasurementHover
{
    internal static Border Create(FrameworkElement image, Func<bool> enabled)
    {
        var lines = new StackPanel();
        lines.Children.Add(new TextBlock
        {
            Text = T("Click the monitor"), FontSize = 21, FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center, Foreground = DdvtPalette.Get("TextMain")
        });
        lines.Children.Add(new TextBlock
        {
            Text = T("to set a measurement point"), FontSize = 17,
            TextAlignment = TextAlignment.Center, Foreground = DdvtPalette.Get("TextMain")
        });
        var background = DdvtPalette.Get("Bg").Clone();
        background.Opacity = 0.7;
        var hint = new Border
        {
            Background = background, BorderBrush = DdvtPalette.Get("ThemeBrush_087C96"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(18, 8, 18, 8), Child = lines,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        image.MouseEnter += (_, _) => hint.Visibility = enabled() ? Visibility.Visible : Visibility.Collapsed;
        image.MouseLeave += (_, _) => hint.Visibility = Visibility.Collapsed;
        image.IsVisibleChanged += (_, _) => { if (!image.IsVisible) hint.Visibility = Visibility.Collapsed; };
        return hint;
    }
}
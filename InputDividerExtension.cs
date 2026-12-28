using System.Windows;
using System.Windows.Media;

namespace DDVT.Toolset;

public static class InputDividerExtension
{
    public static readonly DependencyProperty RightExtensionProperty = DependencyProperty.RegisterAttached(
        "RightExtension", typeof(double), typeof(InputDividerExtension),
        new PropertyMetadata(0d, OnExtensionChanged));

    public static double GetRightExtension(DependencyObject target) => (double)target.GetValue(RightExtensionProperty);
    public static void SetRightExtension(DependencyObject target, double value) => target.SetValue(RightExtensionProperty, value);

    private static void OnExtensionChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not FrameworkElement element) return;
        element.SizeChanged -= OnSizeChanged;
        element.Loaded -= OnLoaded;
        if ((double)e.NewValue == 0) return;
        element.SizeChanged += OnSizeChanged;
        element.Loaded += OnLoaded;
        Update(element);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Update((FrameworkElement)sender);
    private static void OnLoaded(object sender, RoutedEventArgs e) => Update((FrameworkElement)sender);

    private static void Update(FrameworkElement element)
    {
        double width = element.ActualWidth;
        if (width <= 0) return;
        // Keep the existing left edge and vertical position; extend only the right edge.
        element.SetCurrentValue(UIElement.RenderTransformProperty,
            new MatrixTransform((width + GetRightExtension(element)) / width, 0, 0, 1, -5, -5));
    }
}

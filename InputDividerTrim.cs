using System.Windows;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;

namespace DDVT.Toolset;

/// <summary>Shortens the drawn divider without changing layout spacing.</summary>
public static class InputDividerTrim
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(InputDividerTrim), new PropertyMetadata(false, OnChanged));

    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not Path line) return;
        if ((bool)e.NewValue)
        {
            line.SizeChanged += OnSizeChanged;
            Update(line);
        }
        else
        {
            line.SizeChanged -= OnSizeChanged;
            line.ClearValue(UIElement.ClipProperty);
        }
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Update((Path)sender);

    private static void Update(Path line)
    {
        var clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, line.ActualWidth - 10), line.ActualHeight));
        line.SetCurrentValue(UIElement.ClipProperty, clip);
    }
}

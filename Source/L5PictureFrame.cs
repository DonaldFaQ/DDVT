using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

/// <summary>Arranges a preview within the screen using the source video dimensions.</summary>
internal sealed class L5PictureFrame : Decorator
{
    internal const double ScreenAspect = 16.0 / 9;

    internal static Rect Fit(Rect bounds, double aspect)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0 || !double.IsFinite(aspect) || aspect <= 0) return bounds;
        double width = Math.Min(bounds.Width, bounds.Height * aspect);
        double height = width / aspect;
        return new Rect(bounds.X + (bounds.Width - width) / 2, bounds.Y + (bounds.Height - height) / 2, width, height);
    }

    public static readonly DependencyProperty AspectProperty = DependencyProperty.Register(
        nameof(Aspect), typeof(double), typeof(L5PictureFrame),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public double Aspect
    {
        get => (double)GetValue(AspectProperty);
        set => SetValue(AspectProperty, value);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        // Measure the child at the same aspect used for arrangement. Measuring
        // it at the full screen size can give a cropped source a larger desired
        // size than its eventual slot in WPF.
        if (double.IsFinite(constraint.Width) && double.IsFinite(constraint.Height))
        {
            Rect fitted = Fit(new Rect(constraint), Aspect);
            Child?.Measure(fitted.Size);
            return constraint;
        }
        Child?.Measure(constraint);
        return new Size(double.IsFinite(constraint.Width) ? constraint.Width : Child?.DesiredSize.Width ?? 0,
            double.IsFinite(constraint.Height) ? constraint.Height : Child?.DesiredSize.Height ?? 0);
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(Fit(new Rect(size), Aspect));
        return size;
    }
}

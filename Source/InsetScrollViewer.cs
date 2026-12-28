using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

public sealed class InsetScrollViewer : ScrollViewer
{
    public static readonly DependencyProperty BottomInsetProperty = DependencyProperty.Register(
        nameof(BottomInset), typeof(double), typeof(InsetScrollViewer),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange),
        value => value is double d && double.IsFinite(d) && d >= 0);
    public double BottomInset { get => (double)GetValue(BottomInsetProperty); set => SetValue(BottomInsetProperty, value); }

    protected override Size MeasureOverride(Size constraint)
    {
        Size size = base.MeasureOverride(new Size(constraint.Width, Math.Max(0, constraint.Height - BottomInset)));
        return size;
    }

    protected override Size ArrangeOverride(Size size)
    {
        base.ArrangeOverride(new Size(size.Width, Math.Max(0, size.Height - BottomInset)));
        return size;
    }
}

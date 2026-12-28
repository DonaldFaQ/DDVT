using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

public sealed class PositionedSlot : Decorator
{
    public static readonly DependencyProperty HorizontalPositionProperty = DependencyProperty.Register(
        nameof(HorizontalPosition), typeof(double), typeof(PositionedSlot),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsArrange),
        value => value is double d && double.IsFinite(d));
    public double HorizontalPosition { get => (double)GetValue(HorizontalPositionProperty); set => SetValue(HorizontalPositionProperty, value); }
    public static readonly DependencyProperty ExtraWidthProperty = DependencyProperty.Register(
        nameof(ExtraWidth), typeof(double), typeof(PositionedSlot),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsArrange),
        value => value is double d && double.IsFinite(d) && d >= 0);
    public double ExtraWidth { get => (double)GetValue(ExtraWidthProperty); set => SetValue(ExtraWidthProperty, value); }

    public static readonly DependencyProperty HeightReductionProperty = DependencyProperty.Register(
        nameof(HeightReduction), typeof(double), typeof(PositionedSlot),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => value is double d && double.IsFinite(d) && d >= 0);
    public double HeightReduction { get => (double)GetValue(HeightReductionProperty); set => SetValue(HeightReductionProperty, value); }

    public static readonly DependencyProperty LeadingSpaceReductionProperty = DependencyProperty.Register(
        nameof(LeadingSpaceReduction), typeof(double), typeof(PositionedSlot),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => value is double d && double.IsFinite(d) && d >= 0);
    public double LeadingSpaceReduction { get => (double)GetValue(LeadingSpaceReductionProperty); set => SetValue(LeadingSpaceReductionProperty, value); }
    protected override Size MeasureOverride(Size constraint)
    {
        Size desired = base.MeasureOverride(constraint);
        return new Size(desired.Width, Math.Max(0, desired.Height - HeightReduction - LeadingSpaceReduction));
    }

    protected override System.Windows.Media.Geometry? GetLayoutClip(Size layoutSlotSize) =>
        ExtraWidth > 0 || HeightReduction > 0 || LeadingSpaceReduction > 0 || HorizontalPosition != 0 ? null : base.GetLayoutClip(layoutSlotSize);

    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(HorizontalPosition, -LeadingSpaceReduction, finalSize.Width + ExtraWidth, finalSize.Height + HeightReduction + LeadingSpaceReduction));
        return finalSize;
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDVT.Toolset;

public sealed class SteppedInputOutline : FrameworkElement
{
    public static readonly DependencyProperty RightEdgeTargetProperty = DependencyProperty.Register(
        nameof(RightEdgeTarget), typeof(FrameworkElement), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public FrameworkElement? RightEdgeTarget
    {
        get => (FrameworkElement?)GetValue(RightEdgeTargetProperty);
        set => SetValue(RightEdgeTargetProperty, value);
    }
    public static readonly DependencyProperty UpperRightTargetProperty = DependencyProperty.Register(
        nameof(UpperRightTarget), typeof(FrameworkElement), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public FrameworkElement? UpperRightTarget
    {
        get => (FrameworkElement?)GetValue(UpperRightTargetProperty);
        set => SetValue(UpperRightTargetProperty, value);
    }
    public static readonly DependencyProperty LowerRightTargetProperty = DependencyProperty.Register(
        nameof(LowerRightTarget), typeof(FrameworkElement), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public FrameworkElement? LowerRightTarget
    {
        get => (FrameworkElement?)GetValue(LowerRightTargetProperty);
        set => SetValue(LowerRightTargetProperty, value);
    }
    public static readonly DependencyProperty TargetGridProperty = DependencyProperty.Register(
        nameof(TargetGrid), typeof(Grid), typeof(SteppedInputOutline),
        new PropertyMetadata(null, OnTargetChanged));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TopInsetProperty = DependencyProperty.Register(
        nameof(TopInset), typeof(double), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double TopInset
    {
        get => (double)GetValue(TopInsetProperty);
        set => SetValue(TopInsetProperty, value);
    }
    public static readonly DependencyProperty UpperRightOffsetProperty = DependencyProperty.Register(
        nameof(UpperRightOffset), typeof(double), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double UpperRightOffset
    {
        get => (double)GetValue(UpperRightOffsetProperty);
        set => SetValue(UpperRightOffsetProperty, value);
    }

    public Grid? TargetGrid
    {
        get => (Grid?)GetValue(TargetGridProperty);
        set => SetValue(TargetGridProperty, value);
    }

    public Brush? Stroke
    {
        get => (Brush?)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public static readonly DependencyProperty EncloseControlsProperty = DependencyProperty.Register(
        nameof(EncloseControls), typeof(bool), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool EncloseControls
    {
        get => (bool)GetValue(EncloseControlsProperty);
        set => SetValue(EncloseControlsProperty, value);
    }

    public static readonly DependencyProperty StepWithoutBadgesProperty = DependencyProperty.Register(
        nameof(StepWithoutBadges), typeof(bool), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool StepWithoutBadges
    {
        get => (bool)GetValue(StepWithoutBadgesProperty);
        set => SetValue(StepWithoutBadgesProperty, value);
    }
    private double _lastColumnWidth = -1;
    private double _lastRowHeight = -1;
    private double _lastContentHeight = -1;

    private static void OnTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var outline = (SteppedInputOutline)d;
        if (e.OldValue is Grid oldGrid) oldGrid.LayoutUpdated -= outline.OnGridLayoutUpdated;
        if (e.NewValue is Grid newGrid) newGrid.LayoutUpdated += outline.OnGridLayoutUpdated;
        outline.InvalidateVisual();
    }

    private void OnGridLayoutUpdated(object? sender, EventArgs e)
    {
        if (TargetGrid is not Grid grid || grid.ColumnDefinitions.Count < 2 || grid.RowDefinitions.Count < 2) return;
        double column = grid.ColumnDefinitions[0].ActualWidth;
        double row = grid.RowDefinitions[0].ActualHeight;
        double content = grid.RowDefinitions[1].ActualHeight;
        if (column == _lastColumnWidth && row == _lastRowHeight && content == _lastContentHeight) return;
        _lastColumnWidth = column;
        _lastRowHeight = row;
        _lastContentHeight = content;
        InvalidateVisual();
    }

    public static readonly DependencyProperty LeftExtensionProperty = DependencyProperty.Register(
        nameof(LeftExtension), typeof(double), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double LeftExtension { get => (double)GetValue(LeftExtensionProperty); set => SetValue(LeftExtensionProperty, value); }

    public static readonly DependencyProperty BadgeRightExtensionProperty = DependencyProperty.Register(
        nameof(BadgeRightExtension), typeof(double), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double BadgeRightExtension { get => (double)GetValue(BadgeRightExtensionProperty); set => SetValue(BadgeRightExtensionProperty, value); }
    public static readonly DependencyProperty RightReductionProperty = DependencyProperty.Register(
        nameof(RightReduction), typeof(double), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double RightReduction { get => (double)GetValue(RightReductionProperty); set => SetValue(RightReductionProperty, value); }

    public static readonly DependencyProperty LeftInsetProperty = DependencyProperty.Register(
        nameof(LeftInset), typeof(double), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double LeftInset { get => (double)GetValue(LeftInsetProperty); set => SetValue(LeftInsetProperty, value); }

    public static readonly DependencyProperty RightInsetProperty = DependencyProperty.Register(
        nameof(RightInset), typeof(double), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double RightInset { get => (double)GetValue(RightInsetProperty); set => SetValue(RightInsetProperty, value); }

    public static readonly DependencyProperty HorizontalOutsetProperty = DependencyProperty.Register(
        nameof(HorizontalOutset), typeof(double), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty VerticalOutsetProperty = DependencyProperty.Register(
        nameof(VerticalOutset), typeof(double), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double HorizontalOutset { get => (double)GetValue(HorizontalOutsetProperty); set => SetValue(HorizontalOutsetProperty, value); }
    public double VerticalOutset { get => (double)GetValue(VerticalOutsetProperty); set => SetValue(VerticalOutsetProperty, value); }

    public static readonly DependencyProperty TopEdgeOffsetProperty = DependencyProperty.Register(
        nameof(TopEdgeOffset), typeof(double), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double TopEdgeOffset { get => (double)GetValue(TopEdgeOffsetProperty); set => SetValue(TopEdgeOffsetProperty, value); }
    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => null;

    public static readonly DependencyProperty DrawingOffsetXProperty = DependencyProperty.Register(
        nameof(DrawingOffsetX), typeof(double), typeof(SteppedInputOutline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double DrawingOffsetX { get => (double)GetValue(DrawingOffsetXProperty); set => SetValue(DrawingOffsetXProperty, value); }
    protected override void OnRender(DrawingContext dc)
    {
        if (Stroke is null || TargetGrid is not Grid grid ||
            grid.ColumnDefinitions.Count < 2 || grid.RowDefinitions.Count < 2) return;
        Point origin = grid.TranslatePoint(new Point(0, 0), this);
        double left = origin.X - HorizontalOutset + LeftInset - LeftExtension + 0.5;
        double top = origin.Y - VerticalOutset + TopEdgeOffset + 0.5;
        double right = origin.X + grid.ActualWidth + HorizontalOutset - RightInset - RightReduction + BadgeRightExtension - 0.5;
        double bottom = origin.Y + grid.ActualHeight + VerticalOutset - 0.5;
        if (LowerRightTarget is FrameworkElement lowerTarget && IsVisible &&
            PresentationSource.FromVisual(lowerTarget) == PresentationSource.FromVisual(this))
            right = lowerTarget.TranslatePoint(new Point(0, 0), this).X - 0.5;
        double upperRight = EncloseControls ? right : Math.Min(right, origin.X + grid.ColumnDefinitions[0].ActualWidth + 10 + UpperRightOffset - RightReduction);
        if (UpperRightTarget is FrameworkElement upperTarget && upperTarget.IsVisible && IsVisible &&
            PresentationSource.FromVisual(upperTarget) == PresentationSource.FromVisual(this))
            upperRight = Math.Min(right, upperTarget.TranslatePoint(new Point(0, 0), this).X + UpperRightOffset + 0.5);
        if (RightEdgeTarget is FrameworkElement target && target.IsVisible && IsVisible &&
            PresentationSource.FromVisual(target) == PresentationSource.FromVisual(this))
        {
            right = target.TranslatePoint(new Point(target.ActualWidth, 0), this).X - 0.5;
            upperRight = right;
        }
        double step = origin.Y + grid.RowDefinitions[0].ActualHeight + TopInset;
        if (right - left < 20 || bottom - top < 20) return;
        const double r = 8;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(left + r, top), false, true);
            path.LineTo(new Point(upperRight - r, top), true, false);
            path.QuadraticBezierTo(new Point(upperRight, top), new Point(upperRight, top + r), true, false);
            if ((grid.RowDefinitions[1].ActualHeight > 0 || StepWithoutBadges) && right - upperRight > 2 * r && bottom - step > r)
            {
                path.LineTo(new Point(upperRight, step - r), true, false);
                path.QuadraticBezierTo(new Point(upperRight, step), new Point(upperRight + r, step), true, false);
                path.LineTo(new Point(right - r, step), true, false);
                path.QuadraticBezierTo(new Point(right, step), new Point(right, step + r), true, false);
            }
            else right = upperRight;
            path.LineTo(new Point(right, bottom - r), true, false);
            path.QuadraticBezierTo(new Point(right, bottom), new Point(right - r, bottom), true, false);
            path.LineTo(new Point(left + r, bottom), true, false);
            path.QuadraticBezierTo(new Point(left, bottom), new Point(left, bottom - r), true, false);
            path.LineTo(new Point(left, top + r), true, false);
            path.QuadraticBezierTo(new Point(left, top), new Point(left + r, top), true, false);
        }
        geometry.Freeze();
        dc.PushTransform(new TranslateTransform(DrawingOffsetX, 0));
        dc.DrawGeometry(null, new Pen(Stroke, 1), geometry);
        dc.Pop();
    }
}

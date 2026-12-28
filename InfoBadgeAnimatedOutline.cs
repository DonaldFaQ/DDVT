using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace DDVT.Toolset;

/// <summary>A moving highlight confined to the outline of dynamic-range info badges.</summary>
internal static class InfoBadgeAnimatedOutline
{
    internal static readonly DependencyProperty SuppressedProperty = DependencyProperty.RegisterAttached(
        "Suppressed", typeof(bool), typeof(InfoBadgeAnimatedOutline),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, OnSuppressionChanged));
    internal static bool GetSuppressed(DependencyObject element) => (bool)element.GetValue(SuppressedProperty);
    internal static void SetSuppressed(DependencyObject element, bool value) => element.SetValue(SuppressedProperty, value);

    private static void OnSuppressionChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not FrameworkElement badge || !Loaded.Contains(badge)) return;
        if ((bool)args.NewValue) Detach(badge);
        else if (Enabled) Attach(badge);
    }

    internal static double DurationSeconds { get; private set; } = 4;
    internal static void SetDuration(double seconds)
    {
        seconds = Math.Clamp(seconds, 0.5, 10);
        if (DurationSeconds == seconds) return;
        DurationSeconds = seconds;
        foreach (var entry in Active.Values) entry.Outline.Restart();
    }
    internal static bool Enabled { get; private set; } = true;
    private static readonly Dictionary<FrameworkElement, (AdornerLayer Layer, Outline Outline)> Active = new();
    private static readonly HashSet<FrameworkElement> Loaded = new();
    internal static void SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return;
        Enabled = enabled;
        foreach (var badge in Loaded.ToArray())
        {
            if (badge is System.Windows.Controls.Border border)
            {
                var color = DdvtPalette.Get(enabled ? "TextMain" : "SuccessText");
                border.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, enabled ? "SuccessBorder" : "SuccessText");
                border.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, enabled ? "Ui071724" : "SuccessBackground");
                if (border.Child is System.Windows.Controls.Panel panel)
                    foreach (var child in panel.Children)
                    {
                        if (child is Shape shape)
                        {
                            if (shape.Fill is not null) shape.Fill = color;
                            if (shape.Stroke is not null) shape.Stroke = color;
                        }
                        if (child is System.Windows.Controls.TextBlock label) label.Foreground = color;
                    }
            }
            if (enabled) Attach(badge); else Detach(badge);
        }
    }
    private static void Attach(FrameworkElement badge)
    {
        if (!badge.IsVisible || !badge.IsLoaded || GetSuppressed(badge) || Active.ContainsKey(badge)) return;
        var layer = AdornerLayer.GetAdornerLayer(badge);
        if (layer is null) return;
        var outline = new Outline(badge);
        layer.Add(outline);
        Active[badge] = (layer, outline);
    }
    private static void Detach(FrameworkElement badge)
    {
        if (!Active.Remove(badge, out var entry)) return;
        entry.Outline.Stop();
        entry.Layer.Remove(entry.Outline);
    }
    internal static void Register(FrameworkElement badge)
    {
        badge.Loaded += OnLoaded;
        badge.Unloaded += OnUnloaded;
        badge.IsVisibleChanged += OnVisibilityChanged;
    }

    private static void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var badge = (FrameworkElement)sender;
        if (e.NewValue is true && Enabled && badge.IsLoaded) Attach(badge);
        else Detach(badge);
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var badge = (FrameworkElement)sender;
        Loaded.Add(badge);
        if (Enabled && badge.IsVisible) Attach(badge);
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        var badge = (FrameworkElement)sender;
        Loaded.Remove(badge);
        Detach(badge);
    }

    private sealed class Outline : Adorner
    {
        private readonly VisualCollection _visuals;
        private readonly Path _glow, _light;
        private double _perimeter;

        internal Outline(FrameworkElement badge) : base(badge)
        {
            _glow = new Path { Stroke = DdvtPalette.Get("TextMain"), StrokeThickness = 2.5,
                Opacity = 0.55, StrokeDashCap = PenLineCap.Round };
            _light = new Path { Stroke = DdvtPalette.Get("TextMain"), StrokeThickness = 1.4,
                StrokeDashCap = PenLineCap.Round };
            if (badge is System.Windows.Controls.Border border)
            {
                var binding = new System.Windows.Data.Binding(nameof(System.Windows.Controls.Border.BorderBrush)) { Source = border };
                System.Windows.Data.BindingOperations.SetBinding(_glow, Shape.StrokeProperty, binding);
                System.Windows.Data.BindingOperations.SetBinding(_light, Shape.StrokeProperty,
                    new System.Windows.Data.Binding(nameof(System.Windows.Controls.Border.BorderBrush)) { Source = border });
            }
            _visuals = new VisualCollection(this) { _glow, _light };
            IsHitTestVisible = false;
        }

        protected override int VisualChildrenCount => _visuals?.Count ?? 0;
        protected override Visual GetVisualChild(int index) => _visuals[index];

        protected override Size MeasureOverride(Size constraint)
        {
            Size badgeSize = AdornedElement.RenderSize;
            _glow.Measure(badgeSize);
            _light.Measure(badgeSize);
            return badgeSize;
        }

        protected override Size ArrangeOverride(Size size)
        {
            // Adorner layout may include the badge's outer margin. Its render
            // size is the actual border rectangle, in the adorned visual's coordinates.
            Size badgeSize = AdornedElement.RenderSize;
            if (badgeSize.Width < 4 || badgeSize.Height < 4) return size;
            double corner = AdornedElement is System.Windows.Controls.Border border
                ? border.CornerRadius.TopLeft : 4;
            double radius = Math.Max(0, Math.Min(corner - 1.25, (badgeSize.Height - 2.5) / 2));
            var geometry = new RectangleGeometry(new Rect(1.25, 1.25, badgeSize.Width - 2.5, badgeSize.Height - 2.5), radius, radius);
            _perimeter = 2 * (badgeSize.Width + badgeSize.Height - 5) - 8 * radius + 2 * Math.PI * radius;
            foreach (var path in new[] { _glow, _light })
            {
                path.Data = geometry;
                double units = _perimeter / path.StrokeThickness;
                path.StrokeDashArray = new DoubleCollection { units * 0.17, units * 0.83 };
                path.Arrange(new Rect(badgeSize));
            }
            Restart();
            return size;
        }

        internal void Restart()
        {
            if (_perimeter <= 0) return;
            foreach (var path in new[] { _glow, _light })
            {
                double units = _perimeter / path.StrokeThickness;
                var animation = new DoubleAnimation(0, -units, new Duration(TimeSpan.FromSeconds(DurationSeconds)))
                { RepeatBehavior = RepeatBehavior.Forever };
                path.BeginAnimation(Shape.StrokeDashOffsetProperty, animation);
            }
        }

        internal void Stop()
        {
            _glow.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
            _light.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
        }
    }
}

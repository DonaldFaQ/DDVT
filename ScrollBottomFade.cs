using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.CompilerServices;

namespace DDVT.Toolset;

public static class ScrollBottomFade
{
    private const double FadeHeight = 10;
    private static readonly ConditionalWeakTable<ScrollViewer, Watcher> Watchers = new();

    private sealed class Watcher(ScrollViewer viewer)
    {
        private Grid? lastSurface;
        private double lastHeight = -1;
        private bool lastFade;

        public void OnLayoutUpdated(object? sender, EventArgs e) => Update(viewer);
        public bool Changed(Grid surface, double height, bool fade)
        {
            if (ReferenceEquals(lastSurface, surface) && lastHeight == height && lastFade == fade) return false;
            lastSurface = surface;
            lastHeight = height;
            lastFade = fade;
            return true;
        }
        public void Reset() { lastSurface = null; lastHeight = -1; }
    }

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ScrollBottomFade), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not ScrollViewer viewer) return;
        if ((bool)e.NewValue)
        {
            viewer.Loaded += OnLoaded;
            viewer.Unloaded += OnUnloaded;
            viewer.ScrollChanged += OnScrollChanged;
            viewer.SizeChanged += OnSizeChanged;
            viewer.LayoutUpdated += Watchers.GetValue(viewer, v => new Watcher(v)).OnLayoutUpdated;
            if (viewer.IsLoaded) Update(viewer);
        }
        else
        {
            viewer.Loaded -= OnLoaded;
            viewer.Unloaded -= OnUnloaded;
            viewer.ScrollChanged -= OnScrollChanged;
            viewer.SizeChanged -= OnSizeChanged;
            if (Watchers.TryGetValue(viewer, out var watcher))
            {
                viewer.LayoutUpdated -= watcher.OnLayoutUpdated;
                Watchers.Remove(viewer);
            }
            Clear(viewer);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var viewer = (ScrollViewer)sender;
        viewer.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => Update(viewer)));
    }
    private static void OnUnloaded(object sender, RoutedEventArgs e) => Clear((ScrollViewer)sender);
    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Update((ScrollViewer)sender);
    private static void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        Update((ScrollViewer)sender);
    }

    private static Grid? Surface(ScrollViewer viewer) =>
        viewer.Template?.FindName("PART_FadeContent", viewer) as Grid;

    private static void Clear(ScrollViewer viewer)
    {
        if (Surface(viewer) is { } surface) surface.ClearValue(UIElement.OpacityMaskProperty);
    }

    private static void Update(ScrollViewer viewer)
    {
        if (!GetEnabled(viewer) || Surface(viewer) is not { } surface) return;
        double height = surface.ActualHeight;
        // The viewport can be clipped before ScrollViewer reports an extent.
        // Keep its edge soft in that case as well.
        bool fade = height > 0 && (viewer.ScrollableHeight <= 0.5 || viewer.ScrollableHeight - viewer.VerticalOffset > 0.5);
        if (Watchers.TryGetValue(viewer, out var watcher) && !watcher.Changed(surface, height, fade)) return;
        if (!fade)
        {
            surface.ClearValue(UIElement.OpacityMaskProperty);
            return;
        }

        double start = Math.Max(0, 1 - FadeHeight / height);
        var mask = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        mask.GradientStops.Add(new GradientStop(Colors.Black, 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, start));
        mask.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        mask.Freeze();
        surface.OpacityMask = mask;
    }
}

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DDVT.Toolset;

public static class ProgressMarquee
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ProgressMarquee), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not FrameworkElement view) return;
        if ((bool)args.NewValue)
        {
            view.Loaded += Loaded;
            view.Unloaded += Unloaded;
            view.IsVisibleChanged += VisibilityChanged;
        }
        else
        {
            view.Loaded -= Loaded;
            view.Unloaded -= Unloaded;
            view.IsVisibleChanged -= VisibilityChanged;
            Stop(view);
        }
    }

    private static void Loaded(object sender, RoutedEventArgs args)
    {
        var view = (FrameworkElement)sender;
        if (VisualTreeHelper.GetParent(view) is FrameworkElement track)
        {
            track.SizeChanged -= TrackSizeChanged;
            track.SizeChanged += TrackSizeChanged;
        }
        Update(view);
    }

    private static void Unloaded(object sender, RoutedEventArgs args)
    {
        var view = (FrameworkElement)sender;
        if (VisualTreeHelper.GetParent(view) is FrameworkElement track) track.SizeChanged -= TrackSizeChanged;
        Stop(view);
    }

    private static void TrackSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (!args.WidthChanged || sender is not FrameworkElement track) return;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(track); i++)
            if (VisualTreeHelper.GetChild(track, i) is FrameworkElement view && GetEnabled(view)) Update(view);
    }

    private static void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) =>
        Update((FrameworkElement)sender);

    private static void Stop(FrameworkElement view)
    {
        if (view.RenderTransform is TranslateTransform transform && !transform.IsFrozen)
            transform.BeginAnimation(TranslateTransform.XProperty, null);
    }

    private static void Update(FrameworkElement view)
    {
        Stop(view);
        if (!view.IsVisible || view.RenderTransform is not TranslateTransform transform ||
            VisualTreeHelper.GetParent(view) is not FrameworkElement track || track.ActualWidth <= 0) return;
        if (transform.IsFrozen)
        {
            transform = transform.Clone();
            view.RenderTransform = transform;
        }
        var animation = new DoubleAnimation(0, Math.Max(0, track.ActualWidth - view.Width),
            TimeSpan.FromSeconds(1.2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
        transform.BeginAnimation(TranslateTransform.XProperty, animation);
    }
}

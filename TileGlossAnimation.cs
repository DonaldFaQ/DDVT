using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DDVT.Toolset;

public static class TileGlossAnimation
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(TileGlossAnimation), new PropertyMetadata(false, OnEnabledChanged));
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);
    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);

    private static void OnEnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not Button button) return;
        if ((bool)e.NewValue)
        {
            button.MouseEnter += Enter;
            button.MouseLeave += Leave;
        }
        else
        {
            button.MouseEnter -= Enter;
            button.MouseLeave -= Leave;
            Stop(button);
        }
    }

    private static TranslateTransform? Reflection(Button button)
    {
        if (button.Template?.FindName("HoverReflection", button) is not Border border ||
            border.RenderTransform is not TranslateTransform transform) return null;
        if (transform.IsFrozen)
        {
            transform = transform.Clone();
            border.RenderTransform = transform;
        }
        return transform;
    }

    private static bool Setting(string key, bool fallback) =>
        Application.Current?.TryFindResource(key) is bool value ? value : fallback;

    private static void Enter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not Button button || !Setting("DdvtTileHoverEnabled", true)) return;
        var transform = Reflection(button);
        if (transform is null) return;
        double seconds = Application.Current.TryFindResource("DdvtTileHoverDuration") is double duration
            ? Math.Clamp(duration, 0.7, 4.0) : 2.5;
        var animation = new DoubleAnimation(-600, 600, TimeSpan.FromSeconds(seconds))
        {
            FillBehavior = FillBehavior.Stop
        };
        transform.BeginAnimation(TranslateTransform.XProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static void Leave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is Button button && Setting("DdvtTileHoverStopOnLeave", true)) Stop(button);
    }

    private static void Stop(Button button) => Reflection(button)?.BeginAnimation(TranslateTransform.XProperty, null);
}


using System.Windows;
using System.Windows.Controls.Primitives;

namespace DDVT.Toolset;

/// <summary>Turn off explicitly hidden switches without changing options on navigation.</summary>
public static class HiddenSwitchRule
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(HiddenSwitchRule), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not ToggleButton toggle) return;
        if ((bool)args.NewValue)
        {
            toggle.IsVisibleChanged += VisibilityChanged;
            toggle.Checked += Checked;
        }
        else
        {
            toggle.IsVisibleChanged -= VisibilityChanged;
            toggle.Checked -= Checked;
        }
    }

    private static void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is ToggleButton toggle && !(bool)args.NewValue) TurnOffIfHidden(toggle);
    }

    private static void Checked(object sender, RoutedEventArgs args)
    {
        if (sender is ToggleButton toggle && ReferenceEquals(args.OriginalSource, toggle)) TurnOffIfHidden(toggle);
    }

    private static void TurnOffIfHidden(ToggleButton toggle)
    {
        // Ancestor visibility also changes during navigation and source analysis.
        // Only the switch's own Visibility denotes an explicitly hidden switch.
        // Conditional parent sections are gated by their module's processing logic.
        if (toggle.IsChecked == true && toggle.Visibility != Visibility.Visible)
            toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
    }
}
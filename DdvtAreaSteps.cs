using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace DDVT.Toolset;

public static class DdvtAreaSteps
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(DdvtAreaSteps), new PropertyMetadata(false, OnEnabledChanged));

    public static readonly DependencyProperty SignedProperty = DependencyProperty.RegisterAttached(
        "Signed", typeof(bool), typeof(DdvtAreaSteps), new PropertyMetadata(false));
    public static void SetSigned(DependencyObject target, bool value) => target.SetValue(SignedProperty, value);
    public static bool GetSigned(DependencyObject target) => (bool)target.GetValue(SignedProperty);

    public static readonly DependencyProperty DelayOperationOnlyProperty = DependencyProperty.RegisterAttached(
        "DelayOperationOnly", typeof(bool), typeof(DdvtAreaSteps), new PropertyMetadata(false));
    public static void SetDelayOperationOnly(DependencyObject target, bool value) => target.SetValue(DelayOperationOnlyProperty, value);
    public static bool GetDelayOperationOnly(DependencyObject target) => (bool)target.GetValue(DelayOperationOnlyProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);
    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);

    public static void RestrictIntegerInput(TextBox box, bool signed = false)
    {
        bool Valid(string text) => text.Length == 0 || (signed && text == "-") ||
            (signed ? (text[0] != '+' && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
                : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _));
        box.PreviewTextInput += (_, e) =>
        {
            string next = box.Text.Remove(box.SelectionStart, box.SelectionLength).Insert(box.SelectionStart, e.Text);
            e.Handled = !Valid(next);
        };
        DataObject.AddPastingHandler(box, (_, e) =>
        {
            if (!e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText) ||
                e.SourceDataObject.GetData(DataFormats.UnicodeText) is not string text ||
                !Valid(box.Text.Remove(box.SelectionStart, box.SelectionLength).Insert(box.SelectionStart, text)))
                e.CancelCommand();
        });
        box.AddHandler(System.Windows.DragDrop.PreviewDropEvent, new System.Windows.DragEventHandler((_, e) => e.Handled = true));
    }

    private static void OnEnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not Grid grid) return;
        if ((bool)e.NewValue) grid.Loaded += OnLoaded;
        else grid.Loaded -= OnLoaded;
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Grid grid || grid.Children.Count != 1 || grid.Children[0] is not TextBox box) return;
        bool signed = GetSigned(grid);
        RestrictIntegerInput(box, signed);
        bool active = !GetDelayOperationOnly(grid);
        void Adjust(int delta)
        {
            if (!active || !box.IsEnabled || box.IsReadOnly || delta == 0) return;
            int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value);
            long next = Math.Clamp((long)(signed ? value : Math.Max(0, value)) + delta, signed ? int.MinValue : 0L, int.MaxValue);
            box.SetCurrentValue(TextBox.TextProperty, next.ToString(CultureInfo.InvariantCulture));
            box.CaretIndex = box.Text.Length;
        }

        grid.PreviewMouseWheel += (_, args) =>
        {
            if (!active) return;
            Adjust(Math.Sign(args.Delta));
            args.Handled = true;
        };
        box.PreviewKeyDown += (_, args) =>
        {
            if (active && (args.Key is Key.Up or Key.Down))
            {
                Adjust(args.Key == Key.Up ? 1 : -1);
                args.Handled = true;
            }
        };
        var arrows = new Grid { Width = 19, Margin = new Thickness(0, 3, 4, 3),
            HorizontalAlignment = HorizontalAlignment.Right };
        arrows.RowDefinitions.Add(new RowDefinition());
        arrows.RowDefinitions.Add(new RowDefinition());
        for (int i = 0; i < 2; i++)
        {
            int delta = i == 0 ? 1 : -1;
            var button = new RepeatButton { Content = i == 0 ? "▴" : "▾",
                ToolTip = OptionTooltips.Text(i == 0 ? "StepUp" : "StepDown"),
                Style = (Style)box.FindResource("DdvtNumericStepButton"), Focusable = false };
            button.Click += (_, _) => Adjust(delta);
            Grid.SetRow(button, i);
            arrows.Children.Add(button);
        }
        grid.Children.Add(arrows);
        if (GetDelayOperationOnly(grid))
        {
            var operation = Window.GetWindow(grid)?.FindName("RpuOperation") as ComboBox;
            void UpdateMode()
            {
                active = operation?.SelectedItem is ComboBoxItem item && (string?)item.Tag == "Frame Delay";
                arrows.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                if (active) box.Padding = new Thickness(10, 0, 25, 0);
                else box.ClearValue(Control.PaddingProperty);
            }
            if (operation is not null) operation.SelectionChanged += (_, _) => UpdateMode();
            UpdateMode();
        }
    }
}

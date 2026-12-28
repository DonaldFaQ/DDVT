using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

/// <summary>Clears only the associated file field.</summary>
public sealed class FileResetButton : Button
{
    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(TextBox), typeof(FileResetButton));

    public TextBox? Target
    {
        get => (TextBox?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    public Action? ResetAction { get; set; }

    protected override void OnClick()
    {
        if (ResetAction is { } reset) reset();
        else if (Target is { } field)
        {
            if (Window.GetWindow(this) is MainWindow window) window.ResetFileInput(field);
            else field.Clear();
        }
        base.OnClick();
    }

    protected override void OnToolTipOpening(ToolTipEventArgs e)
    {
        if (ResetAction is null) ToolTip = OptionTooltips.Text("FileReset");
        base.OnToolTipOpening(e);
    }
}

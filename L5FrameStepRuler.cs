using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

internal sealed class L5FrameStepRuler : Grid
{
    private FrameworkElement _ruler;

    internal L5FrameStepRuler(FrameworkElement ruler, Action<int> step, int monitor)
    {
        _ruler = ruler;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Button Arrow(int direction)
        {
            var button = L5EditorWindow.MeasurementArrow(
                T(direction < 0 ? "Move monitor {0} back one frame" : "Move monitor {0} forward one frame", monitor), direction);
            button.Width = 26; button.Height = 20; button.Margin = new Thickness(0);
            if (button.Content is Viewbox icon) { icon.Width = 22; icon.Height = 16; }
            button.Click += (_, _) => step(direction);
            return button;
        }
        Children.Add(Arrow(-1));
        SetColumn(_ruler, 1); Children.Add(_ruler);
        var right = Arrow(1); SetColumn(right, 2); Children.Add(right);
    }

    internal void ReplaceRuler(FrameworkElement ruler)
    {
        Children.Remove(_ruler);
        _ruler = ruler;
        SetColumn(ruler, 1);
        Children.Add(ruler);
    }
}

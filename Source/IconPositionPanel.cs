using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

/// <summary>Right-aligned icon slots including the standard button margins.</summary>
internal sealed class IconPositionPanel : Panel
{
    private const double SlotSize = 50;

    protected override Size MeasureOverride(Size availableSize)
    {
        int count = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(SlotSize, SlotSize));
            if (child.Visibility != Visibility.Collapsed) count++;
        }
        return new Size(count * SlotSize,
            count == 0 ? 0 : SlotSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double right = finalSize.Width;
        for (int i = InternalChildren.Count - 1; i >= 0; i--)
        {
            UIElement child = InternalChildren[i];
            if (child.Visibility == Visibility.Collapsed)
            {
                child.Arrange(new Rect(0, 0, 0, 0));
                continue;
            }
            right -= SlotSize;
            child.Arrange(new Rect(right, (finalSize.Height - SlotSize) / 2, SlotSize, SlotSize));
        }
        return finalSize;
    }
}

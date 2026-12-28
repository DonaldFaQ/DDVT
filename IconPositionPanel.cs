using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

/// <summary>Right-aligned 40-DIP icon slots with a 10-DIP gap.</summary>
internal sealed class IconPositionPanel : Panel
{
    private const double SlotSize = 40;
    private const double Gap = 10;

    protected override Size MeasureOverride(Size availableSize)
    {
        int count = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(SlotSize, SlotSize));
            if (child.Visibility != Visibility.Collapsed) count++;
        }
        return new Size(count == 0 ? 0 : count * SlotSize + (count - 1) * Gap,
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
            right -= Gap;
        }
        return finalSize;
    }
}

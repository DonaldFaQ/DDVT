using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DDVT.Toolset;

/// <summary>Measures the status grid within the fixed footer and checks visible content.</summary>
public sealed class StatusFooterViewport : Decorator
{
    private bool _overflow;
    private bool _checkScheduled;
    public event EventHandler<bool>? OverflowChanged;

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null) return new Size();
        Child.Measure(constraint);
        return new Size(Math.Min(constraint.Width, Child.DesiredSize.Width),
            Math.Min(constraint.Height, Child.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new Rect(size));
        if (!_checkScheduled)
        {
            _checkScheduled = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                _checkScheduled = false;
                if (Child is null || ActualHeight <= 0 || ActualWidth <= 0) return;
                CheckOverflow();
            }));
        }
        return size;
    }

    private DispatcherTimer? _overflowConfirmation;

    private void CheckOverflow()
    {
        if (Child is null || !IsVisible || ActualHeight <= 0 || ActualWidth <= 0 ||
            !HasClippedContent(Child))
        {
            _overflowConfirmation?.Stop();
            if (_overflow)
            {
                _overflow = false;
                OverflowChanged?.Invoke(this, false);
            }
            return;
        }

        // Phase changes can briefly arrange the previous content at the new size.
        if (_overflow || _overflowConfirmation?.IsEnabled == true) return;
        if (_overflowConfirmation is null)
        {
            _overflowConfirmation = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _overflowConfirmation.Tick += (_, _) =>
            {
                _overflowConfirmation.Stop();
                if (Child is null || !IsVisible || ActualHeight <= 0 || ActualWidth <= 0 ||
                    !IsArrangeValid || !HasClippedContent(Child)) return;
                _overflow = true;
                OverflowChanged?.Invoke(this, true);
            };
        }
        _overflowConfirmation.Start();
    }

    private bool HasClippedContent(DependencyObject node)
    {
        if (node is FrameworkElement element)
        {
            if (element.Visibility != Visibility.Visible || element.Opacity <= 0) return false;
            if (element is TextBlock or Button or ProgressBar && element.IsVisible &&
                element.RenderSize.Width > 0 && element.RenderSize.Height > 0)
            {
                try
                {
                    // TextBlock layout bounds include line-height and font padding.
                    // Check the actual drawing so visible text inside the footer
                    // does not trigger a false overflow warning.
                    Rect content = element is TextBlock
                        ? VisualTreeHelper.GetContentBounds(element)
                        : new Rect(element.RenderSize);
                    if (content.IsEmpty) return false;
                    Rect bounds = element.TransformToAncestor(this).TransformBounds(content);
                    // Glyph ink can extend a few DIPs beyond a centered text
                    // line (font overhang). Controls still use the tighter limit.
                    double verticalTolerance = element is TextBlock ? 3.5 : 1;
                    if (bounds.Left < -1 || bounds.Top < -verticalTolerance ||
                        bounds.Right > ActualWidth + 1 || bounds.Bottom > ActualHeight + verticalTolerance)
                    {
                        return true;
                    }
                }
                catch (InvalidOperationException) { return false; }
            }
        }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (HasClippedContent(VisualTreeHelper.GetChild(node, i))) return true;
        return false;
    }
}

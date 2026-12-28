using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private int _statusTransitionVersion;

    private void TransitionStatusContent(Action update)
    {
        int version = ++_statusTransitionVersion;
        double opacity = StatusFooterGrid.Opacity;
        StatusFooterGrid.BeginAnimation(UIElement.OpacityProperty, null);
        StatusFooterGrid.Opacity = opacity;
        StatusFooterGrid.IsHitTestVisible = false;
        var fadeOut = new DoubleAnimation(opacity, 0, TimeSpan.FromMilliseconds(80))
        {
            FillBehavior = FillBehavior.HoldEnd
        };
        fadeOut.Completed += (_, _) =>
        {
            if (version != _statusTransitionVersion) return;
            StatusFooterGrid.Opacity = 0;
            StatusFooterGrid.BeginAnimation(UIElement.OpacityProperty, null);
            update();
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
            {
                if (version != _statusTransitionVersion) return;
                HideInactiveProgress();
                StatusFooterGrid.UpdateLayout();
                StatusFooterGrid.Opacity = 1;
                StatusFooterGrid.IsHitTestVisible = true;
                StatusFooterGrid.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(100))
                    {
                        FillBehavior = FillBehavior.Stop
                    });
            }));
        };
        StatusFooterGrid.BeginAnimation(UIElement.OpacityProperty, fadeOut);
    }
}
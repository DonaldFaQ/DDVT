using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace DDVT.Toolset;

public partial class DesignPreviewControl : UserControl
{
    public DesignPreviewControl()
    {
        InitializeComponent();
        PreviewHeading.Text = T("Design preview");
        PreviewSwitchLabel.Text = T("Toggle switch");
        PreviewRocker.Content = T("Vector graphics");
        PreviewScrollLabel.Text = T("Scroll bar");
        PreviewStart.Content = T("Start");
        PreviewBadge.Text = "● " + T("Processing");
        PreviewPercent.Text = " · 50 %";
        Unloaded += (_, _) => PreviewProgress.BeginAnimation(ProgressBar.ValueProperty, null);
    }

    private void PreviewStart_Click(object sender, RoutedEventArgs e)
    {
        PreviewBadge.Text = "● " + T("Processing");
        PreviewProgress.BeginAnimation(ProgressBar.ValueProperty, null);
        PreviewProgress.Value = 50;
        var animation = new DoubleAnimation(50, 100, TimeSpan.FromSeconds(1.5))
        {
            AutoReverse = true,
            FillBehavior = FillBehavior.Stop
        };
        animation.Completed += (_, _) =>
        {
            PreviewProgress.BeginAnimation(ProgressBar.ValueProperty, null);
            PreviewProgress.Value = 50;
            PreviewPercent.Text = " · 50 %";
            PreviewBadge.Text = "● " + T("Processing");
        };
        animation.CurrentTimeInvalidated += (_, _) =>
        {
            PreviewPercent.Text = $" · {PreviewProgress.Value:F0} %";
        };
        PreviewProgress.BeginAnimation(ProgressBar.ValueProperty, animation);
    }
}


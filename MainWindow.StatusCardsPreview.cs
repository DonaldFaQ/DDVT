using System.Windows;
using System.Windows.Threading;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private bool _statusCardsPreviewActive;
    // Opt-in visual test of the actual status controls.
    private bool ShowStatusCardsPreview()
    {
        if (Environment.GetEnvironmentVariable("DDVT_STATUS_CARDS_PREVIEW") != "1") return false;
        _statusCardsPreviewActive = true;
        ShowModule(Environment.GetEnvironmentVariable("DDVT_PREVIEW_MODULE") ?? "Injector");
        if (Environment.GetEnvironmentVariable("DDVT_PREVIEW_CLEAN") == "1") return true;
        if (Environment.GetEnvironmentVariable("DDVT_INFO_ONLY_PREVIEW") == "1")
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                ReadyBadge.Text = T("● Ready");
                ReadyBadge.Visibility = Visibility.Visible;
                StatusFooter_OverflowChanged(null, false);
            }));
            return true;
        }
        if (Environment.GetEnvironmentVariable("DDVT_WARNING_ONLY_PREVIEW") == "1")
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(() => StatusFooter_OverflowChanged(null, true)));
            return true;
        }
        void ShowCards()
        {
            if (AnalysisStagesPanel.Parent is FrameworkElement host) host.Visibility = Visibility.Visible;
            ReadyBadge.Text = T("● Ready");
            ReadyBadge.Visibility = Visibility.Visible;
            StatusProgressPanel.Visibility = Visibility.Collapsed;
            CompletedLetterboxPanel.Visibility = Visibility.Collapsed;
            AnalysisStagesPanel.Visibility = Visibility.Visible;
            VideoStageLabel.Text = T("VIDEO");
            RpuStageLabel.Text = T("RPU");
            SetAnalysisStages(1);
            RestoreAnalysisStageLayout();
            if (Environment.GetEnvironmentVariable("DDVT_STATUS_CARDS_WARNING") == "1" && StatusOverflowNotice.Visibility != Visibility.Visible) StatusFooter_OverflowChanged(null, true);
        }
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(ShowCards));
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        timer.Tick += (_, _) => ShowCards();
        timer.Start();
        Closed += (_, _) => timer.Stop();
        return true;
    }
}

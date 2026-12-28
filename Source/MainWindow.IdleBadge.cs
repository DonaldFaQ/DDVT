using System.Windows;
using System.Windows.Threading;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private bool _idleBadgeQueued;
    private bool _badgeError;
    private string? _finishedStatusModule;
    private bool _finishedStatusFailed;


    private void InitializeIdleBadge()
    {
        void DismissFinishedStatus()
        {
            if (_activeOperationCount != 0 || _mediaInfoOperationInProgress || _mediaInfoAnalysisInProgress ||
                _analysisGroups.Values.Any(group => group.Running)) return;
            if (_finishedStatusModule != _currentModule && !_badgeError && ProcessStagesPanel?.Visibility != Visibility.Visible) return;
            _finishedStatusModule = null;
            ResetProcessStages(_currentModule);
            if (_badgeError)
            {
                ResetBadgeColors();
                ReadyBadge.Text = T("● Ready");
                ReadyBadge.Visibility = Visibility.Visible;
            }
            QueueIdleBadge();
        }
        AddHandler(System.Windows.Input.Mouse.PreviewMouseDownEvent,
            new System.Windows.Input.MouseButtonEventHandler((_, _) => DismissFinishedStatus()), true);
        AddHandler(System.Windows.Input.Keyboard.PreviewKeyDownEvent,
            new System.Windows.Input.KeyEventHandler((_, _) => DismissFinishedStatus()), true);

        foreach (var field in new[] { InputPath, HybridSource, InjectorRpuPath, InjectorHdr10PlusPath, InjectorCustomJson })
            field.TextChanged += (_, _) => QueueIdleBadge();
    }

    private void HideInactiveProgress()
    {
        if (_statusCardsPreviewActive) return;
        if (_activeOperationCount != 0 || _mediaInfoOperationInProgress ||
            _analysisGroups.Values.Any(group => group.Running) || IsCurrentModuleSceneCutRunning()) return;
        if (RpuProgressBar.Visibility == Visibility.Collapsed && StatusProgressPanel.Visibility == Visibility.Collapsed &&
            AnalysisStagesPanel.Visibility == Visibility.Collapsed && AnalysisTabs.Visibility == Visibility.Collapsed &&
            RpuProgressText.Visibility == Visibility.Collapsed && StatusProgressText.Text.Length == 0) return;
        RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
        RpuProgressBar.IsIndeterminate = false;
        if (RpuProgressBar.Value != 0) RpuProgressBar.Value = 0;
        RpuProgressBar.Visibility = Visibility.Collapsed;
        StatusProgressPanel.Visibility = Visibility.Collapsed;
        AnalysisStagesPanel.Visibility = Visibility.Collapsed;
        AnalysisTabs.Visibility = Visibility.Collapsed;
        RpuProgressText.Visibility = Visibility.Collapsed;
        if (StatusProgressText.Text.Length != 0) StatusProgressText.Text = string.Empty;
    }
    // Run after the module has restored its result view and any saved footer.
    private void QueueIdleBadge()
    {
        if (_statusCardsPreviewActive) return;
        if (_idleBadgeQueued) return;
        _idleBadgeQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            _idleBadgeQueued = false;
            if (_statusCardsPreviewActive) return;
            HideInactiveProgress();
            if (_activeOperationCount != 0 || _mediaInfoAnalysisInProgress || _mediaInfoOperationInProgress ||
                IsCurrentModuleSceneCutRunning() ||
                _letterboxBadgeActive || _analysisDisplayOwned || _operationCancellation != null ||
                _badgeError || _finishedStatusModule == _currentModule || _sourceFailureModule == _currentModule ||
                _currentModule is "Home" or "Logs" or "About") return;
            if (TryRestoreMeasuredAreaFooter()) return;
            if (_currentModule == "MediaInfo" && _analysisFooterFinalized && _currentVideoAnalysis is { } video)
            {
                ReadyBadge.Visibility = Visibility.Collapsed;
                RenderVideoDetection(video);
                RefreshSceneCutStatus();
                return;
            }
            HideInactiveProgress();
            ResetBadgeColors();
            ReadyBadge.Text = T("● Ready");
            ReadyBadge.ToolTip = null;
            ReadyBadge.Visibility = Visibility.Visible;
        }));
    }
    private void ApplyFinishedStatusBadge()
    {
        if (_finishedStatusModule != _currentModule) return;
        if (_finishedStatusFailed) { SetErrorBadge(); return; }
        ResetBadgeColors();
        ReadyBadge.Text = "✓ " + T("Finished");
        ReadyBadge.Visibility = Visibility.Visible;
    }

    internal void SetOperationOutcome(bool success, string? module = null)
    {
        if ((module ?? _currentModule) != _currentModule) return;
        _finishedStatusModule = _currentModule;
        _finishedStatusFailed = !success;
        ApplyFinishedStatusBadge();
    }
}

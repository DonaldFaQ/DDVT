using DDVT.Toolset.Core.Analysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private sealed class AnalysisGroup(string path)
    {
        public string Path { get; } = path;
        public Dictionary<Guid, AnalysisUpdate> Activities { get; } = new();
        public bool Running => Activities.Values.Any(a => !a.Finished);
        public AnalysisUpdate Latest => Activities.Values.Last(a => !a.Finished);
        public bool Has(AnalysisKind kind) => Activities.Values.Any(a => a.Kind == kind);
    }

    private readonly Dictionary<string, AnalysisGroup> _analysisGroups = new(StringComparer.OrdinalIgnoreCase);
    private int _analysisDisplayGeneration;
    private bool _analysisDisplayOwned, _updatingAnalysisTabs;
    private string? _selectedAnalysisPath;
    private bool _focusedAnalysisShowsVideo = true, _focusedAnalysisShowsRpu = true;

    private void InitializeAnalysisTabs()
    {
        AnalysisActivity.Changed += OnAnalysisActivity;
        AnalysisResults.TextChanged += CompactReportChanged;
        AnalysisTabs.SelectionChanged += AnalysisTabsSelectionChanged;
        Closed += (_, _) => AnalysisActivity.Changed -= OnAnalysisActivity;
    }

    private void OnAnalysisActivity(AnalysisUpdate update)
    {
        // Preview rendering owns its progress in the L5 editor and must not replace the footer.
        if (update.Kind == AnalysisKind.Preview || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            UpdateCompactAnalysisProgress(update);
            if (!_analysisGroups.TryGetValue(update.Path, out var group))
            {
                if (update.Finished) return;
                _analysisGroups.Add(update.Path, group = new AnalysisGroup(update.Path));
            }
            else if (!group.Running && !update.Finished && update.Kind == AnalysisKind.Video &&
                     !group.Activities.ContainsKey(update.Id))
                group.Activities.Clear();
            group.Activities[update.Id] = update;
            int generation = ++_analysisDisplayGeneration;
            _ = RefreshAnalysisDisplayAsync(generation, update.Finished);
        });
    }

    private async Task RefreshAnalysisDisplayAsync(int generation, bool waitForNextPhase)
    {
        // Keep consecutive analysis phases in the same tab.
        if (waitForNextPhase) await Task.Delay(150);
        if (generation != _analysisDisplayGeneration) return;
        var running = _analysisGroups.Values.Where(g => g.Running).ToList();
        if (running.Count == 0)
        {
            _updatingAnalysisTabs = true;
            try { AnalysisTabs.Items.Clear(); AnalysisTabs.Visibility = Visibility.Collapsed; }
            finally { _updatingAnalysisTabs = false; }
            _selectedAnalysisPath = null;
            bool failed = _analysisGroups.Values.Any(g => g.Activities.Values.Any(a => a.Failed));
            _analysisGroups.Clear();
            if (!_analysisDisplayOwned) return;
            _analysisDisplayOwned = false;
            // Scene-cut analysis still owns the footer between its individual steps.
            if (IsCurrentModuleSceneCutRunning() || _mediaInfoOperationInProgress) return;
            QueueIdleBadge();
            RestoreAnalysisStageLayout();
            if (TryRestoreMeasuredAreaFooter()) return;
            if (RenderModuleResults()) return;
            if (_analysisFooterFinalized) { RestoreFinalizedAnalysisFooter(); return; }
            if (_activeOperationCount > 0 && !_mediaInfoAnalysisInProgress) return;
            if (!failed && _activeOperationCount == 0)
            {
                ReadyBadge.Visibility = Visibility.Collapsed;
                ReadyBadge.ToolTip = null;
            }
            RpuProgressText.Text = string.Empty;
            RpuProgressText.Visibility = RpuProgressBar.Visibility = Visibility.Collapsed;
            RpuProgressBar.IsIndeterminate = false;
            StatusProgressText.Text = string.Empty;
            if (CompletedLetterboxPanel.Visibility != Visibility.Visible)
                AnalysisStagesPanel.Visibility = Visibility.Collapsed;
            return;
        }

        if (_activeOperationCount > 0 && !_mediaInfoAnalysisInProgress) return;
        _analysisFooterFinalized = false;
        _analysisDisplayOwned = true;
        var selected = running.FirstOrDefault(g => string.Equals(g.Path, _selectedAnalysisPath, StringComparison.OrdinalIgnoreCase))
            ?? running.FirstOrDefault(g => string.Equals(g.Path, InputPath.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? running[0];
        _selectedAnalysisPath = selected.Path;

        _updatingAnalysisTabs = true;
        try
        {
            // Only rebuild when the set of visible files changes.
            var paths = AnalysisTabs.Items.OfType<ComboBoxItem>().Select(t => t.Tag as string).ToList();
            if (running.Count <= 1 || !paths.SequenceEqual(running.Select(g => g.Path), StringComparer.OrdinalIgnoreCase))
            {
                AnalysisTabs.Items.Clear();
                if (running.Count > 1)
                    foreach (var group in running)
                        AnalysisTabs.Items.Add(new ComboBoxItem { Content = System.IO.Path.GetFileName(group.Path),
                            ToolTip = group.Path, Tag = group.Path });
            }
            AnalysisTabs.Visibility = running.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            AnalysisTabs.Tag = $"{running.FindIndex(g => string.Equals(g.Path, selected.Path, StringComparison.OrdinalIgnoreCase)) + 1} / {running.Count}";
            AnalysisTabs.SelectedItem = AnalysisTabs.Items.OfType<ComboBoxItem>().FirstOrDefault(t =>
                string.Equals(t.Tag as string, selected.Path, StringComparison.OrdinalIgnoreCase));
        }
        finally { _updatingAnalysisTabs = false; }
        RenderAnalysisGroup(selected);
    }

    private void AnalysisTabsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingAnalysisTabs || e.Source != AnalysisTabs || AnalysisTabs.SelectedItem is not ComboBoxItem tab ||
            tab.Tag is not string path || !_analysisGroups.TryGetValue(path, out var group) || !group.Running) return;
        _selectedAnalysisPath = path;
        AnalysisTabs.Tag = $"{AnalysisTabs.SelectedIndex + 1} / {AnalysisTabs.Items.Count}";
        RenderAnalysisGroup(group);
    }

    private void RenderAnalysisGroup(AnalysisGroup source)
    {
        _analysisFooterFinalized = false;
        var latest = source.Latest;
        bool isSource = string.Equals(source.Path, InputPath.Text.Trim(), StringComparison.OrdinalIgnoreCase);
        _focusedAnalysisShowsVideo = source.Has(AnalysisKind.Video) || (isSource && source.Has(AnalysisKind.Letterbox));
        _focusedAnalysisShowsRpu = source.Has(AnalysisKind.Rpu) || _focusedAnalysisShowsVideo;
        int stage = latest.Kind switch { AnalysisKind.Video => 0, AnalysisKind.Rpu => 1, _ => 2 };
        CompletedLetterboxPanel.Visibility = Visibility.Collapsed;
        AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
        AnalysisStatusHeaderContent.Visibility = Visibility.Visible;
        StatusProgressPanel.Visibility = Visibility.Visible;
        VideoStageLabel.Text = T("VIDEO");
        RpuStageLabel.Text = T("RPU");
        
        SetAnalysisStages(stage, failedStage: source.Activities.Values.Any(a => a.Kind == AnalysisKind.Rpu && a.Failed) ? 1 : null, rpuAbsent: source.Activities.Values.Any(a => a.Kind == AnalysisKind.Rpu && a.Skipped));
        ApplyAnalysisStageLayout();
        RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
        RpuProgressBar.Visibility = Visibility.Visible;
        RpuProgressBar.IsIndeterminate = latest.Progress is null;
        RpuProgressBar.Value = latest.Progress ?? 0;
        RpuProgressText.Text = AnalysisKindText(latest.Kind);
        RpuProgressText.Visibility = Visibility.Collapsed;
        StatusProgressText.Text = latest.Progress is double percent ? $"{percent:0} %" : string.Empty;
        WorkflowInfoText.Visibility = Visibility.Collapsed;
        ReadyBadge.Visibility = Visibility.Visible;
        ReadyBadge.ToolTip = null;
        if (latest.Frame is long frame) ShowFfmpegFrame(frame, latest.Total ?? 0, AnalysisKindText(latest.Kind));
        else ReadyBadge.Text = "● " + AnalysisKindText(latest.Kind);
    }

    // Analysis activity notifications can arrive after the result was applied.
    // Restore from the measured result once all notifications have settled.
    private bool TryRestoreMeasuredAreaFooter()
    {
        if (_currentModule is not ("MediaInfo" or "Injector" or "Hybrid" or "Generator") ||
            _activeOperationCount != 0 || _mediaInfoAnalysisInProgress || _mediaInfoOperationInProgress ||
            _letterboxBadgeActive || _analysisDisplayOwned || _badgeError ||
            _sourceFailureModule == _currentModule || _finishedStatusModule == _currentModule ||
            _analysisGroups.Values.Any(group => group.Running) ||
            L5CurrentVideo() is not { DetectedAreaValues: not null })
            return false;

        if (!_analysisFooterFinalized || CompletedLetterboxPanel.Visibility != Visibility.Visible ||
            ActiveAreaVisualPanel.Visibility != Visibility.Visible)
            RestoreFinalizedAnalysisFooter();

        ReadyBadge.Visibility = Visibility.Collapsed;
        return CompletedLetterboxPanel.Visibility == Visibility.Visible &&
            ActiveAreaVisualPanel.Visibility == Visibility.Visible;
    }

    private void RestoreFinalizedAnalysisFooter()
    {
        if (_activeOperationCount > 0 && !_mediaInfoAnalysisInProgress) return;
        var video = _currentModule switch
        {
            "MediaInfo" => _currentVideoAnalysis,
            "Injector" => _injectorVideo,
            "Hybrid" => _hybridVideo,
            "Generator" => _generatorVideo,
            _ => null
        };
        SetMediaInfoFooterCompleted(true);
        if (video?.DetectedAreaValues is not null) ReadyBadge.Visibility = Visibility.Collapsed;
        if (_currentModule == "MediaInfo" && video is not null)
            RenderVideoDetection(video);
        if (video?.DetectedAreaValues is not null)
        {
            if (_currentModule == "Generator" && !GeneratorHdrMode) RefreshGeneratorL5Visual();
            else UpdateActiveAreaVisual(video);
            CompletedLetterboxPanel.Visibility = ActiveAreaVisualPanel.Visibility;
        }
        else
        {
            ActiveAreaVisualPanel.Visibility = ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
        }
        RefreshSceneCutStatus();
    }
    private static string AnalysisKindText(AnalysisKind kind) => kind switch
    {
        AnalysisKind.Video => T("Analyzing Video …"),
        AnalysisKind.Rpu => T("Analyzing RPU …"),
        AnalysisKind.Preview => T("Preparing Active Area preview …"),
        _ => T("Analyzing Active Area …")
    };

    private void ApplyAnalysisStageLayout()
    {
        VideoStageCard.Visibility = _focusedAnalysisShowsVideo ? Visibility.Visible : Visibility.Collapsed;
        RpuStageCard.Visibility = _focusedAnalysisShowsRpu ? Visibility.Visible : Visibility.Collapsed;
        var columns = AnalysisStagesPanel.ColumnDefinitions;
        columns[0].Width = new GridLength(_focusedAnalysisShowsVideo ? 1 : 0, GridUnitType.Star);
        columns[1].Width = new GridLength(_focusedAnalysisShowsVideo && _focusedAnalysisShowsRpu ? 30 : 0);
        columns[2].Width = new GridLength(_focusedAnalysisShowsRpu ? 1 : 0, GridUnitType.Star);
        foreach (var child in AnalysisStagesPanel.Children.OfType<TextBlock>())
            child.Visibility = columns[Grid.GetColumn(child)].Width.Value > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RestoreAnalysisStageLayout()
    {
        _focusedAnalysisShowsVideo = _focusedAnalysisShowsRpu = true;
        ApplyAnalysisStageLayout();
    }
}

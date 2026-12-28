using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private bool FolderInputMode => _currentModule == "Hybrid" && HybridBatchMode ||
        (_currentModule is "Remover" or "MKVtoMP4") && Directory.Exists(InputPath.Text.Trim().Trim('"'));

    private void ClearFolderInputWarnings()
    {
        if (!FolderInputMode) return;
        TextBlock?[] warnings = [SourceInputWarning, HomeSourceWarning, HybridSourceWarning, InjectorRpuWarning,
            MkvToMp4SourceWarning,
            InjectorHdrWarning, InjectorAreaWarning, DolbyVisionProfile5Notice, ActiveAreaMismatchNotice,
            HybridManualWarning, InjectorManualWarning, GeneratorManualWarning, HybridOutputWarning,
            InjectorOutputWarning, GenOutputWarning, RemovalOutputWarning, InjectorCustomWarning];
        foreach (var warning in warnings)
            if (warning is not null) { warning.Text = ""; warning.Visibility = Visibility.Collapsed; }
    }

    private void SetInputWarning(TextBlock target, string? message, bool allowFolder = false)
    {
        // A delayed MKV conversion check must never write into another module.
        if (_currentModule != "MKVtoMP4" &&
            (target == MkvToMp4SourceWarning || target == SourceInputWarning && IsMkvToMp4UnsupportedMessage(message)))
            return;
        if (target == SourceInputWarning && _currentModule == "MKVtoMP4")
        {
            target.Text = string.Empty;
            target.Visibility = Visibility.Collapsed;
            target = MkvToMp4SourceWarning;
            MkvToMp4InfoText.Text = string.Empty;
            MkvToMp4InfoText.Visibility = Visibility.Collapsed;
        }
        if (target == SourceInputWarning && _currentModule == "Hybrid")
            target.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
        bool suppressFolderWarning = !allowFolder && FolderInputMode &&
            (_currentModule != "Hybrid" ||
             target != SourceInputWarning && target != HybridSourceWarning ||
             target == SourceInputWarning && Directory.Exists(InputPath.Text.Trim()) ||
             target == HybridSourceWarning && Directory.Exists(HybridSource.Text.Trim()));
        if (suppressFolderWarning || string.IsNullOrWhiteSpace(message))
        {
            target.Inlines.Clear();
            target.Text = string.Empty;
            target.Visibility = Visibility.Collapsed;
            UpdateMkvToMp4SourceFrame();
            return;
        }
        string renderedMessage = message.StartsWith("⚠", StringComparison.Ordinal) ? message : "⚠ " + message;
        if (target == MkvToMp4SourceWarning)
        {
            target.Inlines.Clear();
            target.Inlines.Add(new InlineUIContainer(InfoVectorBadge.WarningIcon(DdvtPalette.Get("WarningText")))
            { BaselineAlignment = BaselineAlignment.Center });
            target.Inlines.Add(new Run(" " + renderedMessage.TrimStart('⚠', '\uFE0F', ' ')));
        }
        else target.Text = renderedMessage;
        target.Visibility = Visibility.Visible;
        UpdateMkvToMp4SourceFrame();
        RemoveDuplicateStatusWarning(renderedMessage);
    }

    // Clear only the shared presentation. Analysis jobs and cached results remain intact.
    private void ClearModuleInputPresentation()
    {
        TextBlock?[] messages = [SourceInputWarning, MkvToMp4SourceWarning,
            MkvToMp4InfoText, HybridSourceWarning, HybridSourceInfo, InjectorRpuWarning, InjectorRpuInfo,
            InjectorHdrWarning, InjectorCustomWarning, DolbyVisionProfile5Notice, ActiveAreaMismatchNotice,
            InjectorAreaWarning, HomeSourceWarning, RemovalOutputWarning];
        foreach (var message in messages)
        {
            if (message is null) continue;
            message.Inlines.Clear();
            message.Visibility = Visibility.Collapsed;
        }
        TextBlock?[] summaries = [MediaInfoSourceBadges, RemovalSummary, GeneratorSummary, GeneratorSourceArea,
            InjectorSummary, InjectorSourceArea, InjectorRpuSummary, InjectorRpuAreaSummary, InjectorHdrSummary,
            HybridSourceVideoSummary, HybridSourceSummary, HybridSourceArea, HybridRpuAreaSummary];
        foreach (var summary in summaries)
        {
            if (summary is null) continue;
            summary.Inlines.Clear();
            summary.Visibility = Visibility.Collapsed;
        }
        ClearMkvToMp4SourceNotices();
        SharedInputFrame.Visibility = RemovalSummaryPanel.Visibility = Visibility.Collapsed;
        HybridSourceInputFrame.Visibility = InjectorRpuInputFrame.Visibility =
            InjectorHdrInputFrame.Visibility = InjectorCustomInputFrame.Visibility = Visibility.Collapsed;
        HybridSourceDivider.Visibility = InjectorRpuDivider.Visibility = InjectorHdrDivider.Visibility =
            MkvToMp4WarningInfoDivider.Visibility = Visibility.Collapsed;
    }
    private void ClearMkvToMp4SourceNotices()
    {
        if (MkvNoFilesInfoText is not null)
        {
            MkvNoFilesInfoText.Inlines.Clear();
            MkvNoFilesInfoText.Visibility = Visibility.Collapsed;
        }
        if (MkvToMp4SourceWarning is null) return;
        MkvToMp4SourceWarning.Inlines.Clear();
        MkvToMp4SourceWarning.Visibility = Visibility.Collapsed;
        MkvToMp4InfoText.Inlines.Clear();
        MkvToMp4InfoText.Visibility = Visibility.Collapsed;
        MkvToMp4WarningInfoDivider.Visibility = Visibility.Collapsed;
    }

    private void UpdateMkvToMp4SourceFrame()
    {
        if (SharedInputFrame is null) return;
        bool homeWarning = HomeSourceWarning.Visibility == Visibility.Visible;
        HomeSourceMessageFrame.Visibility = homeWarning ? Visibility.Visible : Visibility.Collapsed;
        bool hasSummaryBadges = RemovalSummary.Inlines.Count > 0 && RemovalSummary.Visibility == Visibility.Visible;
        bool hasSummary = hasSummaryBadges || PreviewSourceBadges.Visibility == Visibility.Visible ||
            MediaInfoSourceBadges.Visibility == Visibility.Visible || InjectorSourceArea.Visibility == Visibility.Visible ||
            GeneratorSummary.Visibility == Visibility.Visible || InjectorSummary.Visibility == Visibility.Visible ||
            HybridSourceVideoSummary.Visibility == Visibility.Visible ||
            (Demux.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(Demux.SummaryText));
        bool hasWarning = new TextBlock?[] { SourceInputWarning, MkvToMp4SourceWarning, DolbyVisionProfile5Notice,
            ActiveAreaMismatchNotice, InjectorAreaWarning, InvalidBluRayFolderInfo }.Any(x => x?.Visibility == Visibility.Visible && !Equals(x.Tag, "Info"));
        bool hasMp4Info = MkvToMp4InfoText.Visibility == Visibility.Visible || MkvNoFilesInfoText.Visibility == Visibility.Visible ||
            (DolbyVisionProfile5Notice.Visibility == Visibility.Visible && Equals(DolbyVisionProfile5Notice.Tag, "Info"));
        bool hasContent = hasWarning || hasMp4Info || hasSummary || InvalidBluRayFolderInfo.Visibility == Visibility.Visible || MediaInfoSourceBadges.Visibility == Visibility.Visible;

        SharedInputFrame.Visibility = hasContent ? Visibility.Visible : Visibility.Collapsed;

        bool hybridAreaWarning = PlaceAreaBadge(HybridRpuAreaSummary, HybridAreaWarnings, HybridSourceSummaryFrame);
        bool injectorAreaWarning = PlaceAreaBadge(InjectorRpuAreaSummary, InjectorRpuAreaWarnings, InjectorRpuSummaryFrame);

        bool hybridContent = HybridSourceWarning.Visibility == Visibility.Visible || HybridSourceInfo.Visibility == Visibility.Visible ||
            HybridSourceSummary.Visibility == Visibility.Visible || HybridRpuAreaSummary.Visibility == Visibility.Visible;
        bool injectorRpuContent = InjectorRpuWarning.Visibility == Visibility.Visible || InjectorRpuInfo.Visibility == Visibility.Visible ||
            InjectorRpuSummary.Visibility == Visibility.Visible || InjectorRpuAreaSummary.Visibility == Visibility.Visible;
        bool injectorHdrContent = InjectorHdrWarning.Visibility == Visibility.Visible || InjectorHdrSummary.Visibility == Visibility.Visible;
        bool injectorCustomContent = InjectorCustomWarning.Visibility == Visibility.Visible;
        HybridSourceInputFrame.Visibility = hybridContent ? Visibility.Visible : Visibility.Collapsed;
        InjectorRpuInputFrame.Visibility = injectorRpuContent ? Visibility.Visible : Visibility.Collapsed;
        InjectorHdrInputFrame.Visibility = injectorHdrContent ? Visibility.Visible : Visibility.Collapsed;
        InjectorCustomInputFrame.Visibility = injectorCustomContent ? Visibility.Visible : Visibility.Collapsed;
        HybridSourceDivider.Visibility = (HybridSourceWarning.Visibility == Visibility.Visible || HybridSourceInfo.Visibility == Visibility.Visible || hybridAreaWarning) &&
            (HybridSourceSummary.Visibility == Visibility.Visible || (!hybridAreaWarning && HybridRpuAreaSummary.Visibility == Visibility.Visible))
            ? Visibility.Visible : Visibility.Collapsed;
        InjectorRpuDivider.Visibility = (InjectorRpuWarning.Visibility == Visibility.Visible || InjectorRpuInfo.Visibility == Visibility.Visible || injectorAreaWarning) &&
            (InjectorRpuSummary.Visibility == Visibility.Visible || (!injectorAreaWarning && InjectorRpuAreaSummary.Visibility == Visibility.Visible))
            ? Visibility.Visible : Visibility.Collapsed;
        InjectorHdrDivider.Visibility = InjectorHdrWarning.Visibility == Visibility.Visible && InjectorHdrSummary.Visibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;

        RemovalSummaryPanel.Visibility = hasSummary ? Visibility.Visible : Visibility.Collapsed;
        MkvToMp4WarningInfoDivider.Visibility = (hasWarning || hasMp4Info) && hasSummary
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private static bool PlaceAreaBadge(TextBlock row, Panel notices, Panel summary)
    {
        bool warning = row.Inlines.OfType<InlineUIContainer>().Any(inline =>
            inline.Child is Border badge &&
            ReferenceEquals(badge.Background, Application.Current.TryFindResource("WarningBackground")));
        Panel destination = warning ? notices : summary;
        if (row.Parent is Panel current && current != destination)
        {
            current.Children.Remove(row);
            destination.Children.Add(row);
        }
        return warning && row.Visibility == Visibility.Visible;
    }

    private bool IsMkvToMp4UnsupportedMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;
        if (string.Equals(message, T("Only MKV files with one video track and no Dolby Vision Profile 7 are supported."), StringComparison.Ordinal))
            return true;
        return false;
    }

    private static void SetSourceInfoMessage(TextBlock target, string message)
    {
        target.Inlines.Clear();
        target.Inlines.Add(new InlineUIContainer(InfoVectorBadge.ExclamationIcon(DdvtPalette.Get("HybridSkippedText")))
        { BaselineAlignment = BaselineAlignment.Center });
        target.Inlines.Add(new Run(" " + message.TrimStart('!', '⚠', '\uFE0F', ' ')));
        target.Visibility = Visibility.Visible;
    }
    private void HandleSourceVideoAnalysisFailure(string path) => ReportSourceAnalysisFailure(path);

    private CancellationTokenSource? _fileAnalysisCancellation;
    private CancellationTokenSource? _demuxAnalysisCancellation;
    private bool _resettingFileInput;

    private void ClearSourceOutputFields()
    {
        bool settingDefault = _settingDefaultOutputPath;
        bool restoring = _restoringSharedSource;
        _settingDefaultOutputPath = true;
        _restoringSharedSource = true;
        try
        {
            RpuOutputPath.Clear();
            HybridOutput.Clear();
            RemovalFolder.Clear();
            _outputPathUserEdited = false;
        }
        finally
        {
            _settingDefaultOutputPath = settingDefault;
            _restoringSharedSource = restoring;
        }
    }
    internal void ResetFileInput(TextBox field)
    {
        // Metadata fields have their own results. Never run the source reset for them.
        if (_currentModule == "Injector" &&
            (field == InjectorRpuPath || field == InjectorHdr10PlusPath || field == InjectorCustomJson))
        {
            if (_activeOperationCount > 0) return;
            _resettingFileInput = true;
            try { field.Clear(); }
            finally { _resettingFileInput = false; }

            if (field == InjectorRpuPath)
            {
                CancelStandaloneDolbyCheck();
                foreach (var job in _injectorJobs.ToArray()) job.Cancel();
                _injectorAnalysisTask = null;
                _injectorRpu = null;
                _injectorDvValid = false;
                _injectorDvProfile = null;
                _injectorIsP7El = false;
                _injectorElType = null;
                InjectorRpuSummary.Text = InjectorRpuAreaSummary.Text = string.Empty;
                InjectorRpuSummary.Visibility = InjectorRpuAreaSummary.Visibility = Visibility.Collapsed;
                SetInputWarning(InjectorRpuWarning, null);
                // If the source was still being analyzed, resume it without the removed RPU.
                if (_injectorVideo is null && File.Exists(InputPath.Text.Trim())) ScheduleInjectorAnalysis();
            }
            else if (field == InjectorHdr10PlusPath)
            {
                CancelHdrValidation();
                _injectorHdrAnalysis = null;
                _injectorValidatedHdrPath = null;
                InjectorHdrSummary.Text = string.Empty;
                InjectorHdrSummary.Visibility = Visibility.Collapsed;
                SetInputWarning(InjectorHdrWarning, null);
            }
            else SetInputWarning(InjectorCustomWarning, null);
            UpdateInjectorInputMode();
            UpdateInjectorOptionGroups();
            UpdateInjectorOutputPath();
            UpdateInjectorStartAvailability();
            if (_injectorVideo is not null) DisplayInjectorAnalysis();
            return;
        }
        if (_currentModule == "Hybrid" && field == HybridSource)
        {
            if (_activeOperationCount > 0) return;
            _hybridDonorCancellation?.Cancel();
            _hybridDonorCancellation = null;
            _hybridDonor = null;
            HybridSourceSummary.Text = HybridRpuAreaSummary.Text = string.Empty;
            HybridSourceSummary.Visibility = HybridRpuAreaSummary.Visibility = Visibility.Collapsed;
            SetInputWarning(HybridSourceWarning, null);
            _resettingFileInput = true;
            try { field.Clear(); }
            finally { _resettingFileInput = false; }
            UpdateHybridAvailability();
            return;
        }
        if (field == InputPath || field == HomeSourcePath)
        {
            _sourceValidation?.Cancel();
            _sourceValidation = null;
            SetInputWarning(SourceInputWarning, null);
            SetInputWarning(HomeSourceWarning, null);
            if (_sourceFailureModule == _currentModule)
            {
                _sourceFailureModule = null;
                SourceFailureMessage.Text = string.Empty;
                SourceFailureStatus.Visibility = Visibility.Collapsed;
            }
        }
        if (field == InputPath)
        {
            _standaloneMetadata = null;
            if (_currentModule == "Hybrid")
            {
                _hybridSourceCancellation?.Cancel();
                _hybridSourceCancellation = null;
                _hybridVideo = null;
                HybridSourceVideoSummary.Visibility = HybridSourceArea.Visibility = Visibility.Collapsed;
            }
        }
        if (field == HybridSource)
        {
            _hybridDonorCancellation?.Cancel();
            SetInputWarning(HybridSourceWarning, null);
        }
        if (_currentModule == "Hybrid" && (field == InputPath || field == HybridSource)) ResetHybridBatchNoticeTracking();

        if (field == GenScenePath)
        {
            if (_activeOperationCount == 0) field.Clear();
            return;
        }

        if (field == HomeSourcePath || field == HybridSource)
        {
            string source = field.Text.Trim();
            if (string.Equals(InputPath.Text.Trim(), source, StringComparison.OrdinalIgnoreCase))
                field = InputPath;
            else
            {
                if (_activeOperationCount > 0) return;
                field.Clear();
                if (string.Equals(_sharedSourceVideo, source, StringComparison.OrdinalIgnoreCase))
                    _sharedSourceVideo = null;
                foreach (var key in _moduleSources.Where(pair => string.Equals(pair.Value.Trim(), source, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).ToArray())
                    _moduleSources.Remove(key);
                ClearSourceOutputFields();
                return;
            }
        }
        // An export owns its output files. The trash button cancels analysis only.
        if (_activeOperationCount > 0 && _fileAnalysisCancellation is null && _demuxAnalysisCancellation is null)
            return;

        _fileAnalysisCancellation?.Cancel();
        if (_currentModule == "Generator" && !GeneratorHdrMode) ResetGenerator();
        _demuxAnalysisCancellation?.Cancel();
        

        if (_currentModule == "Injector")
        {
            CancelStandaloneDolbyCheck();
            foreach (var job in _injectorJobs.ToArray()) job.Cancel();
            _injectorAnalysisTask = null;
            _injectorVideo = null;
        }

        _badgeError = false;
        QueueIdleBadge();
        string previousInput = field.Text.Trim();
        _resettingFileInput = true;
        try { field.Clear(); }
        finally { _resettingFileInput = false; }

        if (field == InputPath)
        {
            RefreshModulePrerequisites();
            _commandLineMediaInfoPending = false;
            string previousSource = previousInput;
            foreach (var key in _moduleSources.Where(pair => string.Equals(pair.Value.Trim(), previousSource, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).ToArray())
                _moduleSources.Remove(key);
            _moduleSources.Remove(_currentModule);
            if (_mediaInfoViewState is not null) RestoreFullMediaInfoView();
            _restoringSharedSource = true;
            try { HomeSourcePath.Clear(); } finally { _restoringSharedSource = false; }
            if ((_currentModule is "Remover" or "MKVtoMP4"))
            {
                _removalAnalysis?.Cancel();
                _ = PrepareRemovalAsync();
            }
            _sharedSourceVideo = null;
            _currentVideoAnalysis = null;
            _mediaInfoAnalysisPath = null;
            AnalysisResults.Clear();
            SaveMediaInfoButton.IsEnabled = false;
            _demuxSource = null;
            Demux.Visibility = Visibility.Collapsed;
            RunButton.IsEnabled = false;
        }

        

        if (_currentModule == "Injector")
        {
            InjectorSummary.Visibility = InjectorSourceArea.Visibility = Visibility.Collapsed;
            InjectorAreaWarning.Visibility = Visibility.Collapsed;
            if (field == InputPath && !string.IsNullOrWhiteSpace(InjectorRpuPath.Text))
                ScheduleStandaloneDolbyCheck(InjectorRpuPath.Text.Trim());
            if (field == InjectorHdr10PlusPath)
            {
                _injectorHdrAnalysis = null;
                _injectorValidatedHdrPath = null;
                InjectorHdrSummary.Visibility = InjectorHdrWarning.Visibility = Visibility.Collapsed;
            }
            UpdateInjectorInputMode();
            UpdateInjectorOptionGroups();
            UpdateInjectorOutputPath();
            UpdateInjectorStartAvailability();
        }

        if (field == InputPath) ClearSourceOutputFields();
        SetMediaInfoFooterCompleted(false);
        AnalysisDetectionStatus.Text = string.Empty;
        AnalysisDetectionStatus.Visibility = DolbyVisionProfile5Notice.Visibility = Visibility.Collapsed;
        ActiveAreaVisualPanel.Visibility = ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
        SetAnalysisStages(-1, waiting: true);
        RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
        RpuProgressBar.IsIndeterminate = false;
        RpuProgressBar.Value = 0;
        RpuProgressBar.Visibility = Visibility.Collapsed;
        StatusProgressText.Text = RpuProgressText.Text = string.Empty;
        GlobalStatus.Text = string.Empty;
        GlobalStatus.Visibility = Visibility.Collapsed;
        ReadyBadge.ToolTip = null;
        if (_currentModule == "Demuxer") WorkflowStatus(-1, T("Choose or drop a file"));
        else
        {
            AnalysisStagesPanel.Visibility = StatusProgressPanel.Visibility = ReadyBadge.Visibility = Visibility.Collapsed;
        }
        // Resetting fields suppresses their normal change handlers. Re-evaluate the
        // shared dividers after all associated notices and summaries have been cleared.
        UpdateMkvToMp4SourceFrame();
    }
}

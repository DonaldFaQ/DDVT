using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private readonly VideoAnalysisSession _videoSession = App.VideoSession;
    private DemuxSource? _demuxSource;
    private CancellationTokenSource? _demuxCancellation;
    private MediaInfoFooterSnapshot? _beforeWorkflow;
    private int _demuxPass;
    private string _demuxMessage = "";

    private void ShowDemuxer(ModuleInfo module)
    {
        if (_currentModule == "Demuxer") return;
        _currentModule = "Demuxer";
        SetPanels(ModulePanel);
        _beforeWorkflow = CaptureMediaInfoFooter();
        ModuleScroll.ScrollToTop();
        HighlightNavigation(_currentModule);
        ModuleTitle.Text = T("Demuxer");
        ModuleDescription.Margin = new Thickness(0, 10, 0, 10);
        ModuleDescription.Text = T(module.Description);
        InputHeading.Text = T("Input file") + "   ·   MKV / MP4 / M2TS / HEVC / H265 / BIN";
        InputHelp.Visibility = ModuleNote.Visibility = ModuleStatusCard.Visibility = Visibility.Collapsed;
        MediaInfoPanel.Visibility = RpuEditorPanel.Visibility = Visibility.Collapsed;
        BrowseButton.Content = T("File …");
        ClearButton.Content = T("Reset");
        RunButton.Content = T("Extract");
        CancelDemux.Content = T("Cancel");
        InputPath.IsEnabled = BrowseButton.IsEnabled = ClearButton.IsEnabled = true;
        RunButton.Visibility = ClearButton.Visibility = Visibility.Visible;
        ConfigureWorkflowFooter(T("EXTRACTION"));
        AfterModuleSwitch(() => { _ = PrepareDemuxAsync(); });
    }

    private void ConfigureWorkflowFooter(string secondStage)
    {
        AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
        VideoStageLabel.Text = T("ANALYSIS");
        RpuStageLabel.Text = secondStage;
        
        SetMediaInfoFooterCompleted(false);
        AnalysisStagesPanel.Visibility = StatusProgressPanel.Visibility = ReadyBadge.Visibility = Visibility.Collapsed;
        if (string.IsNullOrWhiteSpace(InputPath.Text) && _activeOperationCount == 0) ShowIdleInputHint();
    }

    private void LeaveWorkflowView()
    {
        if (_beforeWorkflow == null) return;
        Demux.Visibility = Visibility.Collapsed;
        _demuxSource = null;
        ModuleDescription.Margin = new Thickness(0, 10, 0, 10);
        RunButton.IsEnabled = true;
        VideoStageLabel.Text = T("VIDEO");
        RpuStageLabel.Text = T("RPU");
        

        if (_currentModule == "MediaInfo") RestoreMediaInfoFooter(_beforeWorkflow);
        _beforeWorkflow = null;
        if (_currentModule != "MediaInfo")
        {
            SetMediaInfoFooterCompleted(false);
            AnalysisDetectionStatus.Visibility = AnalysisStagesPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void WorkflowStatus(int stage, string message, bool busy = false, bool error = false)
    {
        // A scene-cut analysis owns the progress display until all of its steps finish.
        if (!busy && !error && IsCurrentModuleSceneCutRunning()) return;
        if (busy) ClearStatusInformation();
        if (stage == -1 && !busy && !error && string.IsNullOrWhiteSpace(InputPath.Text)
            && (_currentModule is "Demuxer" or "Remover" or "MKVtoMP4" or "Hybrid" or "Injector"))
        {
            Interlocked.Increment(ref _demuxPass);
            ShowIdleInputHint();
            return;
        }
        Interlocked.Increment(ref _demuxPass);
        _demuxMessage = message;
        SetMediaInfoFooterCompleted(false);
        AnalysisDetectionStatus.Visibility = CompletedLetterboxPanel.Visibility = Visibility.Collapsed;
        DolbyVisionProfile5Notice.Visibility = ActiveAreaVisualPanel.Visibility = ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
        SceneCutStatusPanel.Visibility = Visibility.Collapsed;
        RestoreAnalysisStageLayout();
        SetMediaInfoProgressBadge(message);
        if (string.Equals(message, T("Check input or output"), StringComparison.Ordinal))
        {
            ReadyBadge.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "WarningText");
            ReadyBadgeBorder.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "WarningBackground");
            ReadyBadgeBorder.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "WarningBorder");
        }
        ReadyBadge.ToolTip = message;
        if (error)
        {
            ShowMediaInfoFailureStatus(message.StartsWith("⚠", StringComparison.Ordinal) ? message : "⚠ " + message);
            ReadyBadge.ToolTip = message;
            return;
        }
        if (busy && _currentModule is ("Remover" or "MKVtoMP4") && _batchRemoval && _removalBatchList != null)
        {
            AnalysisStatusHeaderContent.Visibility = Visibility.Visible;
            AnalysisStagesPanel.Visibility = Visibility.Collapsed;
            RpuProgressBar.Visibility = StatusProgressPanel.Visibility = Visibility.Visible;
            ReadyBadge.Visibility = Visibility.Collapsed;
            HybridOverallBadge.Visibility = Visibility.Visible;
            UpdateHybridOverallProgress(_removalFinished.Count, _removalSelected.Count);
            StatusProgressText.Text = string.Empty;
            return;
        }
        if (!busy && _currentModule is ("Remover" or "MKVtoMP4")) HybridOverallBadge.Visibility = Visibility.Collapsed;
        if (busy && _currentModule == "Hybrid" && HybridBatchView.Visibility == Visibility.Visible)
        {
            AnalysisStatusHeaderContent.Visibility = Visibility.Visible;
            AnalysisStagesPanel.Visibility = Visibility.Collapsed;
            RpuProgressBar.Visibility = StatusProgressPanel.Visibility = Visibility.Visible;
            UpdateHybridOverallProgress(hybridFinishedRows.Count, hybridBatchBadges.Count);
            StatusProgressText.Text = string.Empty;
            return;
        }
        if (busy)
        {
            SetAnalysisStages(stage);
            RpuProgressBar.Visibility = StatusProgressPanel.Visibility = Visibility.Visible;
            RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
            RpuProgressBar.IsIndeterminate = true;
            RpuProgressBar.Value = 0;
            StatusProgressText.Text = string.Empty;
        }
        else
        {
            AnalysisStagesPanel.Visibility = StatusProgressPanel.Visibility = RpuProgressBar.Visibility = Visibility.Collapsed;
            RpuProgressBar.IsIndeterminate = false;
            StatusProgressText.Text = string.Empty;
        }
    }
    private void ShowDemuxProgress(DemuxProgressUpdate update)
    {
        int pass = Volatile.Read(ref _demuxPass);
        void Update()
        {
            if (_demuxPass != pass || !(_currentModule == "Demuxer" && _demuxCancellation is { IsCancellationRequested: false }
                || (_currentModule is "Remover" or "MKVtoMP4") && _removalExport is { IsCancellationRequested: false })) return;
            if (update.Reset)
            {
                RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
                RpuProgressBar.Value = 0;
                RpuProgressBar.IsIndeterminate = true;
                StatusProgressText.Text = "";
                return;
            }
            if (update.Frame is long frame)
                ShowFfmpegFrame(frame, update.Total ?? 0);
            if (update.FfmpegStatus is { } stats) ReadyBadge.ToolTip = stats;
            if (update.Percent is not int percent || percent < RpuProgressBar.Value) return;
            RpuProgressBar.IsIndeterminate = false;
            RpuProgressBar.Value = percent;
            StatusProgressText.Text = $"{percent} %";
        }
        if (Dispatcher.CheckAccess()) Update();
        else Dispatcher.InvokeAsync(Update);
    }

    private void DemuxBusy(bool busy)
    {
        SetOperationRunning(busy);
        if (_currentModule != "Demuxer") return;
        Demux.IsEnabled = InputPath.IsEnabled = BrowseButton.IsEnabled = !busy;
        RunButton.Visibility = ClearButton.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        CancelDemux.Visibility = Visibility.Collapsed;
        CancelDemux.IsEnabled = busy;
        RunButton.IsEnabled = !busy && _demuxSource != null && Demux.Options.Outputs(_demuxSource).Count > 0;
    }

    private void CancelDemux_Click(object sender, RoutedEventArgs e)
    {
        CancelDemux.IsEnabled = false;
        _demuxCancellation?.Cancel();
        SetMediaInfoProgressBadge(T("Cancelling …"));
    }

    private Task PrepareDemuxAsync()
    {
        string path = InputPath.Text.Trim().Trim('"');
        return _analysisQueue.Enqueue(async () =>
        {
            if (_currentModule == "Demuxer" && string.Equals(InputPath.Text.Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase))
                await PrepareDemuxCoreAsync();
        });
    }

    private async Task PrepareDemuxCoreAsync()
    {
        if (_demuxCancellation != null) return;
        RunButton.IsEnabled = false;
        Demux.Visibility = Visibility.Collapsed;
        _demuxSource = null;
        var path = InputPath.Text.Trim().Trim('"');
        WorkflowStatus(-1, string.IsNullOrEmpty(path) ? T("Choose or drop a file")
            : T("Check the file path"));
        if (!File.Exists(path) || !CheckOperationSpace(Array.Empty<string>(), path)) return;
        using var cancellation = _demuxCancellation = _demuxAnalysisCancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        DemuxBusy(true);
        InputPath.IsEnabled = BrowseButton.IsEnabled = true;
        var tools = new ToolLocator();
        var runner = new ProcessRunner();
        bool bin = Path.GetExtension(path).Equals(".bin", StringComparison.OrdinalIgnoreCase);
        try
        {
            if (Path.GetExtension(path).ToLowerInvariant() is not (".mkv" or ".mp4" or ".m2ts" or ".hevc" or ".h265" or ".bin"))
                throw new DemuxException(DemuxError.Format);
            var missing = tools.FindMissing(bin ? ["dovi_tool.exe"] : ["ffmpeg.exe", "dovi_tool.exe"]);
            if (missing.Count > 0) throw new DemuxException(DemuxError.Tool, string.Join(", ", missing));
            DemuxSource source;
            if (bin)
            {
                WorkflowStatus(0, T("Checking RPU …"), true);
                runner.DebugLog = new AnalysisDebugLog(path, "Demuxer", "RPU");
                var file = await new MediaFileIdentityProvider().CreateAsync(path, token);
                var rpu = await _videoSession.GetRpuAsync(new RpuAnalyzer(tools, runner), path, token);
                source = DemuxSource.FromBin(file, rpu);
            }
            else
            {
                WorkflowStatus(0, T("Analyzing Video …"), true);
                using var progress = new DemuxProgress(runner, ShowDemuxProgress);

                var result = await _videoSession.GetAsync(new VideoAnalyzer(tools, runner, "Demuxer"), path, token,
                    analysisStatus: status =>
                    {
                        if (!token.IsCancellationRequested && status.EndsWith("|START"))
                            WorkflowStatus(0, T("Checking RPU …"), true);
                    });
                if (!result.HasDolbyVision && !result.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase))
                {
                    if (_currentModule == "Demuxer" && IsSameMediaInfoPath(InputPath.Text.Trim().Trim('"'), path))
                    {
                        SetInputWarning(SourceInputWarning, T("No HDR10+ or Dolby Vision metadata found."));
                        WorkflowStatus(0, T("Check input or output"), error: true);
                    }
                    return;
                }                source = DemuxSource.FromVideo(_videoSession.Source!, result);
            }
            token.ThrowIfCancellationRequested();
            if (_currentModule != "Demuxer" || InputPath.Text.Trim().Trim('"') != path) return;
            Demux.Configure(source);
            RestoreModulePositions(Demux);
            _demuxSource = source;
            Demux.Visibility = Visibility.Visible;
            WorkflowStatus(1, T("Ready to extract"));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            SetOperationOutcome(false, "Demuxer");
            if (_currentModule == "Demuxer" && IsSameMediaInfoPath(InputPath.Text.Trim().Trim('"'), path))
            {
                if (!bin) HandleSourceVideoAnalysisFailure(path);
                else DemuxFailure(ex, 0, bin);
            }
        }
        finally
        {
            _demuxAnalysisCancellation = null;
            _demuxCancellation = null;
            DemuxBusy(false);
        }
    }

    private async Task ExportDemuxAsync()
    {
        if (_demuxSource is not { } source || _demuxCancellation != null) return;
        var approved = ConfirmOutputFiles(Demux.Options.Outputs(source).Values.Select(n => Path.Combine(Demux.Destination, n)), source.File.FullPath);
        if (approved is null) return;
        using var operation = BeginCancelableOperation();
        using var cancellation = _demuxCancellation = CancellationTokenSource.CreateLinkedTokenSource(operation.Token);
        DemuxBusy(true);
        CancelDemux.Visibility = Visibility.Collapsed;
        int stage = 1;
        try
        {
            var runner = new ProcessRunner();
            TrackOperationBadge(runner, cancellation.Token);
            var workflow = new DemuxWorkflow(new ToolLocator(), runner);
            var results = await workflow.RunAsync(source, Demux.Options, Demux.Destination, step =>
            {
                stage = step == DemuxStep.Save ? 2 : 1;
                string message = step switch
                {
                    DemuxStep.Xml => T("Writing XML …"),
                    DemuxStep.Json => T("Writing JSON …"),
                    DemuxStep.Rpu => T("Extracting RPU …"),
                    DemuxStep.Hdr10Plus => T("Extracting HDR10+ …"),
                    DemuxStep.Generate => T("Generating RPU from HDR10+ …"),
                    DemuxStep.Bl => T("Extracting base layer …"),
                    DemuxStep.El => T("Extracting enhancement layer …"),
                    DemuxStep.Layers => T("Extracting video layers …"),
                    _ => T("Checking outputs …")
                };
                WorkflowStatus(stage, message, true);
            }, cancellation.Token, ShowDemuxProgress, approved);
            WorkflowStatus(3, results.Count == 1 ? T("One file saved")
                : T("{0} files saved", results.Count));
            ReadyBadge.ToolTip = string.Join(Environment.NewLine, results);
            SetOperationOutcome(true, "Demuxer");
        }
        catch (Exception ex) { DemuxFailure(ex, stage, false); }
        finally
        {
            _demuxCancellation = null;
            DemuxBusy(false);
        }
    }

    private void DemuxFailure(Exception ex, int stage, bool bin)
    {
        if (ex is OperationCanceledException || _demuxCancellation?.IsCancellationRequested == true)
        {
            WorkflowStatus(stage, T("Cancelled"));
            return;
        }
        if (ex is DemuxException { Reason: DemuxError.Changed })
        {
            _demuxSource = null;
            Demux.Visibility = Visibility.Collapsed;
            _videoSession.Clear();
        }
        string message = ex switch
        {
            DemuxException { Reason: DemuxError.Format } => T("Please select a supported input ({0}).", "HEVC · MKV / MP4 / M2TS / HEVC / H265 / RPU BIN"),
            DemuxException { Reason: DemuxError.Layout } => T("Could not identify a unique profile 7 base and enhancement layer pair."),
            DemuxException { Reason: DemuxError.Metadata } => T("No supported metadata detected. A readable Dolby Vision profile 5, 7 or 8 RPU or HDR10+ is required."),
            DemuxException { Reason: DemuxError.Tool } e => T("Missing from the tools folder: {0}.", e.Detail),
            DemuxException { Reason: DemuxError.Conflict } e => T("The output already exists.\n{0}\n\nPlease select another output folder.", e.Detail),
            DemuxException { Reason: DemuxError.Changed } => T("The source file changed. Please select it again."),
            UnauthorizedAccessException => T("Access denied. Check source and output permissions."),
            _ when bin => T("The BIN file does not contain a readable RPU."),
            DemuxException { Reason: DemuxError.Output } e => T("Output failed ({0}). Check the session log in the logs folder.", e.Detail),
            IOException => T("File access failed. Check the paths and available space."),
            _ => T("The operation failed. See the session log in the logs folder for details.")
        };
        bool warning = ex is DemuxException { Reason: DemuxError.Conflict or DemuxError.Format or DemuxError.Metadata or DemuxError.Layout };
        if (ex is DemuxException { Reason: DemuxError.Format or DemuxError.Metadata or DemuxError.Layout })
        {
            SetInputWarning(SourceInputWarning, message);
            return;
        }
        if (ex is DemuxException { Reason: DemuxError.Changed })
        {
            SetInputWarning(SourceInputWarning, message);
            return;
        }        WorkflowStatus(stage, warning ? T("Check input or output") : T("Error"), error: true);
        ToolMessageDialog.Show(this, message, T("Demuxer"), warning ? ToolMessageKind.Warning : ToolMessageKind.Error);
    }
}

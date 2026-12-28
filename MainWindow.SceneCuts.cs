using System.Globalization;
using System.Windows;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private string? _sceneCutStatusPath, _sceneCutSourceKey;
    private SceneCutComparison? _sceneCutStatusResult;
    private string _sceneCutMeasurement = "";
    private bool _sceneDelayDialogOpen;

    private void SetSceneCutBadgeColor(bool matches, bool error = false)
    {
        SceneCutStatusBadge.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty,
            matches ? "SuccessBackground" : error ? "WarningBackground" : "HybridSkippedBackground");
        SceneCutStatusBadge.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty,
            matches ? "SuccessBorder" : error ? "WarningBorder" : "HybridSkippedBorder");
        SceneCutStatusTitle.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,
            matches ? "SuccessText" : error ? "WarningText" : "HybridSkippedText");
    }

    private void StoreSceneCutStatus(string path, SceneCutComparison result, IReadOnlyList<string> details)
    {
        _sceneCutStatusPath = path; _sceneCutSourceKey = L5SourceKey();
        _sceneCutStatusResult = result;
        _sceneCutMeasurement = string.Join(Environment.NewLine, details);
    }

    private void RefreshSceneCutStatus()
    {
        if (SceneCutStatusPanel is null) return;
        SceneCutComparison? result = null;
        if (_activeOperationCount == 0 && _analysisFooterFinalized)
        {
            if (_currentModule == "MediaInfo" &&
                string.Equals(InputPath.Text.Trim(), _sceneCutStatusPath, StringComparison.OrdinalIgnoreCase) &&
                _sceneCutSourceKey == L5SourceKey())
                result = _sceneCutStatusResult;
            else if (_currentModule is "Hybrid" or "Injector" && GetModuleCutInputs() is { } inputs &&
                     _moduleCutJobs.TryGetValue(inputs.Key, out var job) && job.IsCompletedSuccessfully)
                result = job.Result;
        }
        if (!CanRepairSceneCuts(InputPath.Text.Trim())) result = null;
        SceneCutStatusPanel.Visibility = result is null ? Visibility.Collapsed : Visibility.Visible;
        if (result is null) return;
        string summary = result.Warning is string warning ? T(warning)
            : result.Delay is long delay ? T("Delay: {0} frames", delay.ToString("+0;-0;0", CultureInfo.InvariantCulture))
            : result.InsufficientEvidence ? T("Insufficient cuts · Delay unavailable")
            : string.Empty;
        SceneCutStatusTitle.Text = result.HasVariableOffset ? SceneCutPresentation.Title(result)
            : result.Warning is null && result.Delay is null && !result.InsufficientEvidence
            ? T("SCENECUTS - Delay could not be determined.") : "SCENECUTS · " + summary;
        bool matches = result.Delay == 0 && result.Warning is null && !result.HasVariableOffset;
        bool noMeasurements = result.RpuCuts.Count == 0;
        if (!matches) SceneCutStatusTitle.Text = (noMeasurements ? "⚠ " : "! ") + SceneCutStatusTitle.Text;
        SetSceneCutBadgeColor(matches, error: noMeasurements);

        var lines = new List<string>();
        foreach (long frame in result.RpuCuts)
        {
            result.MatchedVideoFrames.TryGetValue(frame, out long? found);
            string match = SceneCutPresentation.Match(frame, found);
            lines.Add(T("RPU frame {0} · Video: {1}", frame, match));
        }
        if (result.HasVariableOffset) lines.AddRange(SceneCutPresentation.DriftLines(result));
        else if (result.Warning is string warningText) lines.Add("! " + T(warningText));
        else if (result.Delay is long value)
        {
            lines.Add(value == 0 ? T("Scene cuts match in both windows.")
                : T("A consistent scene-cut offset was found in both windows."));
            lines.Add(T("Delay: {0} frames", value.ToString("+0;-0;0", CultureInfo.InvariantCulture)));
        }
        else lines.Add(result.InsufficientEvidence ? T("Too few or ambiguous scene cuts. Delay: unavailable.")
            : T("Video is not frame-identical to the RPU. Delay: unavailable."));
        bool canCorrect = _currentModule == "MediaInfo" && CanRepairSceneCuts(InputPath.Text.Trim()) && (result.Delay is null || result.Delay is long d && d >= int.MinValue && d <= int.MaxValue);
        SceneCutStatusTitle.Cursor = canCorrect ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
        string tooltip = canCorrect
            ? string.Join(Environment.NewLine, lines) + Environment.NewLine + Environment.NewLine + T("Click to correct the RPU delay.")
            : string.Join(Environment.NewLine, lines);
        SceneCutStatusPanel.ToolTip = CreateSceneCutInfoToolTip(tooltip);
        SceneCutStatusPanel.Cursor = canCorrect ? System.Windows.Input.Cursors.Hand : DdvtInfoCursor.Info;
    }
    private static System.Windows.Controls.ToolTip CreateSceneCutInfoToolTip(string message)
    {
        var text = new System.Windows.Controls.TextBlock
        {
            Text = "! " + message,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 560
        };
        text.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "HybridSkippedText");
        return new System.Windows.Controls.ToolTip { Content = text };
    }
    private async void SceneDelayStatus_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!CanRepairSceneCuts(InputPath.Text.Trim()) || _sceneDelayDialogOpen || _activeOperationCount != 0 || _currentModule != "MediaInfo" ||
            _sceneCutStatusResult is not { } result ||
            result.Delay is long outOfRange && (outOfRange < int.MinValue || outOfRange > int.MaxValue) ||
            InputPath.Text.Trim() != _sceneCutStatusPath || _sceneCutSourceKey != L5SourceKey() ||
            _currentVideoAnalysis is not { } video) return;
        e.Handled = true;
        _sceneDelayDialogOpen = true;
        try
        {
            var dialog = new SceneDelayWindow(result.Delay, _sceneCutMeasurement) { Owner = this };
            if (dialog.ShowDialog() == true && dialog.Delay != 0)
                await CorrectMediaInfoDelayAsync(InputPath.Text.Trim(), video, dialog.Delay);
        }
        finally { _sceneDelayDialogOpen = false; }
    }

    private async void SceneCuts_Click(object sender, RoutedEventArgs e)
    {
        if (_currentVideoAnalysis is not { } video) return;
        var choice = SceneCutChoiceWindow.Choose(this, video.HasDolbyVision, video.HasHdr10Plus);
        if (choice == SceneCutMetadata.None || !ConfirmSceneCutNotice()) return;
        if (choice == SceneCutMetadata.Both && DDVT.Toolset.Core.Settings.ProcessingSettings.BatchParallelism > 1)
        {
            using var cancellation = new CancellationTokenSource();
            var hdrTask = new SceneCutAnalyzer(new ToolLocator(), new ProcessRunner { ReportFfmpegProgress = true })
                .AnalyzeHdrAsync(InputPath.Text.Trim(), video, cancellation.Token);
            try
            {
                await AnalyzeSceneCutsCoreAsync();
                await AnalyzeSceneCutsCoreAsync(hdrTask, cancellation, hdr: true);
            }
            finally
            {
                cancellation.Cancel();
                try { await hdrTask; } catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException) { }
            }
            return;
        }
        if (choice.HasFlag(SceneCutMetadata.Rpu)) await AnalyzeSceneCutsCoreAsync();
        if (choice.HasFlag(SceneCutMetadata.Hdr10Plus)) await AnalyzeSceneCutsCoreAsync(hdr: true);
    }

    private async Task AnalyzeSceneCutsCoreAsync(Task<SceneCutComparison>? pending = null,
        CancellationTokenSource? pendingCancellation = null, bool rawConfirmed = false, bool offerCorrection = true, bool hdr = false)
    {
        string input = InputPath.Text.Trim();
        if (BluRayPlaylists.IsBluRayInput(input) || _currentModule != "MediaInfo" || _activeOperationCount > 0 ||
            _currentVideoAnalysis is not { } video || (hdr ? !video.HasHdr10Plus : !video.HasDolbyVision) ||
            !string.Equals(_mediaInfoAnalysisPath, input, StringComparison.OrdinalIgnoreCase) || !File.Exists(input)) return;
        if (video.IsRawElementaryStream && !rawConfirmed)
        {
            var prompt = new RawFrameCountPrompt() { Owner = this };
            if (prompt.ShowDialog() != true) return;
        }
        using var operation = BeginCancelableOperation();
        using var pendingRegistration = operation.Token.Register(() => pendingCancellation?.Cancel());
        var footer = CaptureMediaInfoFooter();
        bool wasFinalized = _analysisFooterFinalized;
        _mediaInfoOperationInProgress = true;
        _mediaInfoOperationBadgeText = T("Analyzing Scene cuts …");
        SetOperationRunning(true);
        SetMediaInfoInputBusy(true);
        SetMediaInfoFooterCompleted(false);
        AnalysisStagesPanel.Visibility = Visibility.Collapsed;
        AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
        RpuProgressBar.Visibility = Visibility.Visible;
        RpuProgressBar.IsIndeterminate = true;
        SetMediaInfoProgressBadge(_mediaInfoOperationBadgeText);
        bool analysisFailed = false;
        long? detectedDelay = null;
        string measurement = "";
        var log = new AnalysisDebugLog(input, "MediaInfo", "Scene-cut analysis");
        try
        {
            log.Write("Scene-cut analysis started", input);
            var analyzer = new SceneCutAnalyzer(new ToolLocator(), new ProcessRunner(log) { ReportFfmpegProgress = true });
            void Status(string message) => Dispatcher.Invoke(() =>
                {
                    string label = message;
                    _mediaInfoOperationBadgeText = label;
                    SetSceneCutStatus(label);
                });
            void Progress(double? percent) => Dispatcher.Invoke(() =>
                {
                    RpuProgressBar.IsIndeterminate = percent is null;
                    if (percent is double value)
                    {
                        RpuProgressBar.Value = value;
                        UpdateSceneCutProgressText(value);
                    }
                    else UpdateSceneCutProgressText(null);
                });
            void Frame(long frame, long total) => Dispatcher.Invoke(() => ShowSceneCutFrame(frame, total));
            var result = pending is not null ? await pending : hdr
                ? await analyzer.AnalyzeHdrAsync(input, video, operation.Token, Status, Progress, Frame)
                : await analyzer.AnalyzeAsync(input, video, operation.Token, Status, Progress, onFrame: Frame);

            SceneCutTrace.WriteResult(log, result);
            var lines = new List<string>();
            foreach (long frame in result.RpuCuts)
            {
                result.MatchedVideoFrames.TryGetValue(frame, out long? found);
                string match = SceneCutPresentation.Match(frame, found);
                lines.Add(T(hdr ? "HDR10+ frame {0} · Video: {1}" : "RPU frame {0} · Video: {1}", frame, match));
            }
            if (result.Warning is string warning)
                lines.Add("⚠ " + T(warning));
            else if (result.Delay is long value)
            {
                lines.Add(value == 0 ? T("Scene cuts match in both windows.") :
                    T("A consistent scene-cut offset was found in both windows."));
                lines.Add(T("Delay: {0} frames", value.ToString("+0;-0;0", CultureInfo.InvariantCulture)));
            }
            else if (result.InsufficientEvidence)
                lines.Add(T("Too few or ambiguous scene cuts. Delay: unavailable."));
            else
                lines.Add(T("Video is not frame-identical to the RPU. Delay: unavailable."));


            StoreSceneCutStatus(input, result, lines);
            if (!hdr && result.Warning is null && result.Delay is long delay && delay != 0 && delay >= int.MinValue && delay <= int.MaxValue)
            {
                detectedDelay = delay;
                measurement = string.Join(Environment.NewLine, lines);
            }
            if (result.Warning is string analysisWarning)
                ToolMessageDialog.Show(this, T(analysisWarning), T("Scenecuts analysis"), ToolMessageKind.Warning);
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            analysisFailed = true;
            log.Write("Scene-cut analysis failed", ex.ToString());
            ToolMessageDialog.Show(this, T("Scene-cut analysis failed.\n\nDetails:\n{0}", ex.Message),
                T("Scenecuts analysis"), ToolMessageKind.Error);
        }
        finally
        {
            _mediaInfoOperationInProgress = false;
            _mediaInfoOperationBadgeText = null;
            SetOperationRunning(false);
            SetMediaInfoInputBusy(false);
            RestoreMediaInfoFooter(footer);
            _analysisFooterFinalized = wasFinalized;
            if (analysisFailed) SetErrorBadge();
            RefreshSceneCutStatus();
            if (offerCorrection && CanRepairSceneCuts(input) && detectedDelay is long measured && _currentModule == "MediaInfo" && InputPath.Text.Trim() == input)
        {
            var dialog = new SceneDelayWindow(measured, measurement) { Owner = this };
            if (dialog.ShowDialog() == true && dialog.Delay != 0)
                await CorrectMediaInfoDelayAsync(input, video, dialog.Delay);
        }
    }
    }
    private static bool CanRepairSceneCuts(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".mkv" or ".mp4" or ".hevc" or ".h265";

    private async Task CorrectMediaInfoDelayAsync(string input, VideoAnalysisResult video, int delay)
    {
        if (!CanRepairSceneCuts(input) || _currentModule != "MediaInfo" || InputPath.Text.Trim() != input || !File.Exists(input)) return;
        string ext = Path.GetExtension(input).ToLowerInvariant();
        bool raw = ext is ".hevc" or ".h265";
        string outputExt = raw ? ".hevc" : ext;
        if (outputExt is not (".mkv" or ".mp4" or ".hevc")) return;
        bool approved = false;
        string? output = ShowOutputSaveDialog("_[RPU DELAY FIXED]" + outputExt, T("Correct RPU delay"),
            "*" + outputExt + "|*" + outputExt, outputExt, value => approved = value);
        if (output is null) return;
        await RunMediaInfoActionsAsync(T("RPU frame delay applied"), output, async (operations, source, destination, token) =>
        {
            using var temp = TempArtifactRegistry.BeginOperation();
            string rpu = Path.Combine(temp.DirectoryPath, "source.bin");
            var tools = new ToolLocator();
            // Reuse the HEVC extracted by Injector for RPU editing and injection.
            string? sourceRpu = null;
            if (video.StreamLayout?.IsDualLayer == true)
            {
                string el = Path.Combine(temp.DirectoryPath, "enhancement.hevc");
                await new ContainerStreamExtractor(tools, operations.Runner).ExtractVideoAsync(
                    source, video.StreamLayout.EnhancementLayerIndex, el, token);
                await new RpuExtractor(tools, operations.Runner).ExtractFromHevcAsync(el, rpu, cancellationToken: token);
                sourceRpu = rpu;
            }
            var request = new InjectorRequest(source, destination, sourceRpu, null, null, delay,
                FixSceneCuts: true, MuxContainer: !raw, PreserveSource: true, VideoAnalysis: video,
                ExtractSourceRpu: sourceRpu is null);
            await new InjectorWorkflow(tools, operations.Runner).RunAsync(request, token, overwriteApproved: approved);
            return new[] { destination };
        });
    }}

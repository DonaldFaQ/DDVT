using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using System.IO;
using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private int? _injectorDvProfile;
    private bool _injectorIsP7El;
    private string? _injectorElType;
    private string? _lastConversionNotice;
    private readonly HashSet<CancellationTokenSource> _injectorJobs = new();
    private (string Source, string Dv) _injectorRequest;
    private Task<bool>? _injectorAnalysisTask;

    private void CancelInjectorAnalysis()
    {
        CancelStandaloneDolbyCheck();
        foreach (var job in _injectorJobs.ToArray()) job.Cancel();
        _mediaInfoAnalysisInProgress = false;
        _injectorAnalysisTask = null;
        _injectorVideo = null;
        if (IsInitialized) RemoveHdr10Plus.Visibility = Visibility.Collapsed;
        _injectorRpu = null;
        _injectorDvValid = false;
        if (IsInitialized) InjectorRpuWarning.Visibility = InjectorRpuInfo.Visibility = Visibility.Collapsed;
        _injectorDvProfile = null; _injectorIsP7El = false; _injectorElType = null;
    }

    private void ScheduleInjectorAnalysis()
    {
        if (_currentModule != "Injector" || !IsInitialized) return;
        CancelStandaloneDolbyCheck();
        // Keep running analyses alive when a new source is added.
        _injectorVideo = null; _injectorRpu = null; _injectorDvValid = false;
        UpdateInjectorOptionGroups();
        UpdateInjectorStartAvailability();
        RefreshModuleSceneCuts(false);
        _injectorDvProfile = null; _injectorIsP7El = false; _injectorElType = null;
        InstallFullEl.Visibility = ElInjectionOptions.Visibility = Visibility.Collapsed;
        SetMediaInfoFooterCompleted(false);
        ActiveAreaVisualPanel.Visibility = ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
        InjectorSummary.Text = string.Empty;
        InjectorSummary.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SuccessText");
        InjectorSummary.Visibility = Visibility.Collapsed;
        InjectorSourceArea.Visibility = InjectorRpuSummary.Visibility = InjectorRpuAreaSummary.Visibility = InjectorRpuInfo.Visibility = Visibility.Collapsed;
        InjectorAreaWarning.Visibility = Visibility.Collapsed;
        string source = InputPath.Text.Trim(), dv = InjectorRpuPath.Text.Trim();
        StartInjectorButton.IsEnabled = false;
        if (!File.Exists(source) || !FileInputRules.IsSource(source, "Injector"))
        {
            ScheduleStandaloneDolbyCheck(dv);
            ScheduleHdrJsonValidation();
            return;
        }
        if (!CheckOperationSpace(Array.Empty<string>(), source)) { ScheduleHdrJsonValidation(); return; }
        if (_injectorAnalysisTask is { IsCompleted: false } && _injectorRequest == (source, dv)) return;
        var cancellation = new CancellationTokenSource();
        _injectorJobs.Add(cancellation);
        _injectorRequest = (source, dv);
        _injectorAnalysisTask = RunQueuedInjectorAnalysisAsync(source, dv, cancellation);
        ScheduleHdrJsonValidation();
    }

    private bool CanInject() => _activeOperationCount == 0 && HasValidInjectorInputs();

    private bool HasValidInjectorInputs()
    {
        if (!IsInitialized || _currentModule != "Injector") return false;
        bool source = File.Exists(InputPath.Text.Trim()) && FileInputRules.IsSource(InputPath.Text, "Injector") && _injectorVideo is not null && (InjectorUseArea.IsChecked != true || InjectorAreaMode.SelectedIndex != 0 || _injectorVideo.DetectedAreaValues is not null);
        bool hasDv = !string.IsNullOrWhiteSpace(InjectorRpuPath.Text);
        bool hasHdr = !string.IsNullOrWhiteSpace(InjectorHdr10PlusPath.Text);
        bool validDv = hasDv && FileInputRules.IsDolbyVision(InjectorRpuPath.Text) && _injectorDvValid && File.Exists(InjectorRpuPath.Text.Trim());
        bool validHdr = hasHdr && FileInputRules.IsJson(InjectorHdr10PlusPath.Text) && HasValidInjectorHdr() && File.Exists(InjectorHdr10PlusPath.Text.Trim());
        return source && (validDv || validHdr) && (!hasDv || validDv) && (!hasHdr || validHdr) &&
            (InjectorCustomEnabled.IsChecked != true || HasValidCustomJson());
    }

    private void UpdateInjectorStartAvailability()
    {
        if (IsInitialized && _currentModule == "Injector")
        {
            bool validInputs = HasValidInjectorInputs();
            InjectorOutputFrame.Visibility = validInputs ? Visibility.Visible : Visibility.Collapsed;
            bool ready = validInputs && _activeOperationCount == 0;
            StartInjectorButton.IsEnabled = InjectorOutputSection.IsEnabled = ready;
        }
    }

    private Task<bool> EnsureInjectorAnalysisAsync()
    {
        if (_injectorAnalysisTask is null) ScheduleInjectorAnalysis();
        return _injectorAnalysisTask ?? Task.FromResult(false);
    }

    private async Task<bool> RunQueuedInjectorAnalysisAsync(string source, string dv, CancellationTokenSource cancellation)
    {
        try { return await _analysisQueue.Enqueue(() => AnalyzeInjectorSourceAsync(source, dv, cancellation), cancellation.Token); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return false; }
        finally { _injectorJobs.Remove(cancellation); cancellation.Dispose(); }
    }

    private async Task<bool> AnalyzeInjectorSourceAsync(string source, string dv, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        bool dvValid = false;
        bool dvAbsent = false;
        bool videoFailed = false;
        try
        {
            await Task.Delay(250, token);
            var tools = new ToolLocator();
            var runner = new ProcessRunner();
            _mediaInfoAnalysisInProgress = true;
            BeginSharedAnalysisStatus();
            bool rpuStageFailed = false;
            void Status(string status) => Dispatcher.Invoke(() =>
            {
                if (!token.IsCancellationRequested && _currentModule == "Injector" && InputPath.Text.Trim() == source)
                    ApplyAnalysisStatus(status, ref rpuStageFailed);
            });
            var analyzer = new VideoAnalyzer(tools, runner, "Injector");
            var videoTask = _videoSession.GetAsync(analyzer, source, token,
                ffprobeStatus: status => Dispatcher.Invoke(() =>
                {
                    if (!token.IsCancellationRequested && _currentModule == "Injector" && InputPath.Text.Trim() == source) ApplyAnalysisVideoStatus(status);
                }), analysisStatus: Status);
            token.ThrowIfCancellationRequested();

            RpuAnalysis? rpu = null; string? rpuL9 = null;
            ActiveArea? rpuArea = null;
            string? rpuProfile = null; double? rpuFps = null; long? rpuFrames = null; string? elType = null; bool p7El = false;
            if (dv.Length > 0)
            {
                try
                {
                if (!File.Exists(dv)) throw new FileNotFoundException(T("Dolby Vision input file was not found."));
                string ext = Path.GetExtension(dv).ToLowerInvariant();
                if (ext is ".hevc" or ".h265")
                {

                    var (_, el) = await _videoSession.GetDetachedAsync(analyzer, dv, token);
                    dvAbsent = el.RpuInspection == RpuInspection.NotDetected;
                    rpuArea = el.RpuActiveAreaValues; rpuL9 = el.RpuL9MasteringDcp;
                    rpuProfile = el.RpuProfile;
                    p7El = rpuProfile == "7";
                    elType = System.Text.RegularExpressions.Regex.Match(el.DolbyVisionProfile, @"\b(MEL|FEL)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Value.ToUpperInvariant();
                    rpuFps = ParseInjectorRate(el.FrameRate);
                    if (long.TryParse(el.RpuFrames, out long elFrames)) rpuFrames = elFrames;
                    else
                    {
                        // A RAW EL has no container frame count. Count it only with
                        // the same consent used by the other RAW analysis operations.
                        var prompt = new RawFrameCountPrompt { Owner = this };
                        if (prompt.ShowDialog() == true)
                        {
                            SetMediaInfoProgressBadge(T("Counting RAW frames and determining duration …"));
                            var timing = await _videoSession.GetRawTimingAsync(analyzer, dv, el.FrameRate, token);
                            if (long.TryParse(timing.FrameCount, out elFrames)) rpuFrames = elFrames;
                        }
                    }
                }
                else if (ext == ".bin")
                {

                    rpu = await _videoSession.GetRpuAsync(new RpuAnalyzer(tools, runner), dv, token);
                    rpuArea = rpu.ActiveArea;
                    rpuProfile = rpu.Profile; rpuFrames = rpu.FrameCount; elType = rpu.ElType;
                }
                else if (ext == ".xml")
                {

                    rpu = await _videoSession.GetRpuAsync(dv, async () =>
                    {
                    using var activity = AnalysisActivity.Start(dv, AnalysisKind.Rpu);
                    using var tempOperation = TempArtifactRegistry.BeginOperation();
                    string temp = Path.Combine(tempOperation.DirectoryPath, "xml-check.bin");
                    try
                    {
                        var result = await runner.RunAsync(tools.Find("dovi_tool.exe") ?? throw new FileNotFoundException(T("Required tool '{0}' is missing from the tools folder.", "dovi_tool.exe")), new[] { "generate", "--xml", dv, "--rpu-out", temp }, cancellationToken: CancellationToken.None);
                        if (!RpuAnalyzer.IsValidXmlGeneration(result, temp))
                            throw new InvalidDataException(T("Dolby Vision XML analysis failed: {0}", result.StandardError));
                        var resultAnalysis = await new RpuAnalyzer(tools, runner).AnalyzeAsync(temp, CancellationToken.None, trackActivity: false);
                        activity.Complete();
                        return resultAnalysis;
                    }
                    finally { try { File.Delete(temp); } catch { } }
                    }, token);
                    rpuFps = ReadInjectorXmlRate(dv);
                    rpuProfile = rpu.Profile; rpuFrames = rpu.FrameCount; elType = rpu.ElType;
                    rpuArea = rpu.ActiveArea;
                }
                else throw new InvalidDataException(T("Dolby Vision input must be BIN, XML, HEVC or H265."));
                dvValid = int.TryParse(rpuProfile, out _);
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
                {
                    dvValid = false;
                }
                token.ThrowIfCancellationRequested();
                if (!dvValid)
                {
                    rpu = null; rpuArea = null; rpuProfile = null; rpuFps = null; rpuFrames = null; elType = null; p7El = false;
                }
            }
            // Dolby metadata can be displayed independently of source analysis.
            if (dvValid && !token.IsCancellationRequested && _currentModule == "Injector" &&
                InputPath.Text.Trim() == source && InjectorRpuPath.Text.Trim() == dv)
            {
                _injectorElType = elType;
                DisplayInjectorComparisons(null, dv, rpuProfile, rpuFps, rpuFrames, rpuArea, rpuL9);
            }
            VideoAnalysisResult video;
            try { video = await videoTask; }
            catch { videoFailed = true; throw; }
            if (_currentModule != "Injector" || InputPath.Text.Trim() != source || InjectorRpuPath.Text.Trim() != dv) return false;
            if (dv.Length == 0) rpuArea = video.RpuActiveAreaValues;
            double duration = video.DurationSeconds;
            if (video.IsRawElementaryStream)
            {
                var prompt = new RawFrameCountPrompt { Owner = this };
                if (prompt.ShowDialog() != true) return false;
                SetMediaInfoProgressBadge(T("Counting RAW frames and determining duration …"));
                var timing = await _videoSession.GetRawTimingAsync(analyzer, source, video.FrameRate, token);
                duration = timing.DurationSeconds;
                video = video with { FrameCount = timing.FrameCount, DurationSeconds = duration, RawStreamDuration = timing.DurationText };
            }
            token.ThrowIfCancellationRequested();
            // Show the completed video analysis while the optional Active Area scan runs.
            // Keep the area unset until the scan returns so automatic-area processing stays blocked.
            _injectorVideo = video with { DetectedAreaValues = null, RpuActiveAreaValues = rpuArea };
            DisplayInjectorAnalysis();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            token.ThrowIfCancellationRequested();
            if (_currentModule != "Injector" || InputPath.Text.Trim() != source || InjectorRpuPath.Text.Trim() != dv) return false;
            _activeAnalysisStage = 2;
            SetAnalysisStages(2, failedStage: rpuStageFailed ? 1 : null);
            ActiveAreaDetection? detection = null;
            if (rpuArea is not null || DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders ||
                (InjectorUseArea.IsChecked == true && InjectorAreaMode.SelectedIndex == 0))
                detection = await _videoSession.GetActiveAreaAsync(analyzer, source, duration, rpuArea, token, status: Status);
            if (ActiveAreaPreviewService.AlwaysRender) await ActiveAreaPreviewService.PrepareAsync(video, source, token);
            token.ThrowIfCancellationRequested();
            if (_currentModule != "Injector" || InputPath.Text.Trim() != source || InjectorRpuPath.Text.Trim() != dv) return false;
            _injectorDvValid = dvValid;
            var updated = video with
            {
                DetectedAreaValues = detection?.Area,
                DetectedActiveArea = detection is null ? "N/A" : FormatActiveAreaValue(detection.Area),
                HasMultipleActiveAreas = detection?.HasMultipleAreas ?? false,
                AllSamplesDifferFromRpu = detection?.AllSamplesDifferFromRpu ?? false
            };
            _injectorVideo = updated with { RpuActiveAreaValues = rpuArea };
            if (detection is not null || !DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders)
                ApplyInjectorAreaDefaults(source + "|" + dv, detection?.Area, rpuArea, detection?.HasMultipleAreas ?? false);
            if (detection is not null && InjectorAreaMode.SelectedIndex == 2 && !string.Equals(_manualAreaSource, source, StringComparison.OrdinalIgnoreCase))
                SetInjectorManualArea(GetEditedL5Area() ?? (detection.HasMultipleAreas ? ActiveArea.Zero : detection.Area));
            UpdateInjectorInputModeVisibility();
            _injectorRpu = rpu;
            RefreshManualAreaStyle();
            _injectorDvProfile = int.TryParse(rpuProfile, out int profileNumber) ? profileNumber : null;
            _injectorIsP7El = p7El; _injectorElType = elType;
            InstallFullEl.Visibility = p7El ? Visibility.Visible : Visibility.Collapsed;
            UpdateElInjectionOptions();
            DisplayInjectorAnalysis();
            if (dvAbsent)
            {
                SetInputWarning(InjectorRpuWarning, null);
                SetSourceInfoMessage(InjectorRpuInfo, T("No Dolby Vision RPU detected."));
                InjectorRpuInfo.Visibility = Visibility.Visible;
                UpdateMkvToMp4SourceFrame();
            }
            else if (dv.Length > 0 && !dvValid)
            {
                SetInputWarning(InjectorRpuWarning, T("Please select a supported input ({0}).", "Dolby Vision · BIN / HEVC / H265 / XML"));
            }
            DisplayInjectorComparisons(updated, dv, rpuProfile, rpuFps, rpuFrames, rpuArea, dv.Length == 0 ? updated.RpuL9MasteringDcp : rpu?.L9MasteringDcp ?? rpuL9);
            UpdateInjectorOutputPath();
            ShowInjectorConversionNotice();
            UpdateActiveAreaVisual(updated with { RpuActiveAreaValues = rpuArea });
            CompleteSharedAnalysisStatus(updated);
            UpdateInjectorStartAvailability();
            RenderModuleResults();
            RefreshModuleSceneCuts();
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception)
        {
            if (!token.IsCancellationRequested && _currentModule == "Injector" &&
                IsSameMediaInfoPath(InputPath.Text.Trim(), source) &&
                (videoFailed || _activeAnalysisStage == 2))
            {
                HandleSourceVideoAnalysisFailure(source);
                return false;
            }
            if (!token.IsCancellationRequested && _currentModule == "Injector")
            {
                string message = T("The source video could not be analyzed. Check that the file is a supported video.");
                SetAnalysisStages(_activeAnalysisStage, failedStage: _activeAnalysisStage);
                RpuProgressBar.IsIndeterminate = false;
                RpuProgressBar.Visibility = Visibility.Collapsed;
                StatusProgressText.Text = string.Empty;
                SetErrorBadge();
                GlobalStatus.Visibility = Visibility.Collapsed;
                ModuleStatus.Text = message;
                InjectorSummary.Text = "⚠ " + message;
                InjectorSummary.Margin = new Thickness(0);
                InjectorSummary.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "WarningText");
                InjectorSummary.Visibility = Visibility.Visible;
            }
            return false;
        }
        finally { _mediaInfoAnalysisInProgress = false; QueueIdleBadge(); }
    }
}

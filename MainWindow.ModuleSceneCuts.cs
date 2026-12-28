using System.Globalization;
using System.Windows;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Settings;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private readonly Dictionary<string, (string Module, CancellationTokenSource Source)> _sceneCutCancellation = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Module, CancellationTokenSource Source)> _sceneCutSelections = [];
    private bool _sceneCancelButtonOwned;
    private readonly Dictionary<string, Task<SceneCutComparison>> _moduleCutJobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _activeSceneCutDisplays = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _appliedSceneCutDelays = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _failedSceneCutJobs = new(StringComparer.OrdinalIgnoreCase);

    private bool IsCurrentModuleSceneCutRunning()
    {
        if (!IsInitialized) return false;
        var inputs = GetModuleCutInputs();
        return inputs is not null && _activeSceneCutDisplays.Contains(inputs.Key);
    }

    private void ApplyModuleSceneCutDelay(CutInputs inputs, SceneCutComparison result)
    {
        if (!IsCurrentCutInput(inputs) || result.Warning is not null ||
            result.Delay is not long delay || delay < int.MinValue || delay > int.MaxValue ||
            !_appliedSceneCutDelays.Add(inputs.Key)) return;

        string value = delay.ToString(CultureInfo.InvariantCulture);
        if (inputs.Module == "Hybrid")
        {
            HybridDelay.Text = value;
            HybridDelayEnabled.IsChecked = delay != 0;
            UpdateHybridAvailability();
        }
        else if (inputs.Module == "Injector")
        {
            InjectorDelay.Text = value;
            UseDelay.IsChecked = delay != 0;
        }
    }
    private sealed record CutInputs(string Module, string VideoPath, VideoAnalysisResult Video,
        string RpuPath, VideoAnalysisResult? RpuVideo, bool HdrJson = false)
    {
        // Delay comparisons depend on both selected streams and the analysis context.
        // Keep module-specific comparisons separate even when the file paths match.
        public string Key => string.Join("|", Module, HdrJson, Identity(VideoPath), Identity(RpuPath),
            Video.StreamLayout?.BaseLayerIndex, Video.FrameCount, Video.IsRawElementaryStream,
            RpuVideo?.StreamLayout?.IsDualLayer, RpuVideo?.StreamLayout?.EnhancementLayerIndex,
            RpuVideo?.StreamLayout?.BaseLayerIndex);
        private static string Identity(string path)
        {
            var file = new FileInfo(path);
            return file.FullName + ":" + file.Length + ":" + file.LastWriteTimeUtc.Ticks;
        }
    }

    private CutInputs? GetModuleHdrCutInputs()
    {
        string source = InputPath.Text.Trim();
        if (!File.Exists(source) || BluRayPlaylists.IsBluRayInput(source)) return null;
        if (_currentModule == "Injector" && _injectorVideo is { } video)
        {
            string json = InjectorHdr10PlusPath.Text.Trim();
            if (HasValidInjectorHdr() && File.Exists(json)) return new("Injector", source, video, json, null, true);
            if (video.HasHdr10Plus) return new("Injector", source, video, source, video, true);
        }
        if (_currentModule == "Hybrid" && _hybridVideo is { } hybrid)
        {
            string donor = HybridSource.Text.Trim();
            if (UseDonorHdr && File.Exists(donor) && _hybridDonor is { HasHdr10Plus: true } donorVideo)
                return new("Hybrid", source, hybrid, donor, donorVideo, true);
            if (hybrid.HasHdr10Plus) return new("Hybrid", source, hybrid, source, hybrid, true);
            if (File.Exists(donor) && _hybridDonor is { HasHdr10Plus: true } fallback)
                return new("Hybrid", source, hybrid, donor, fallback, true);
        }
        return null;
    }

    private CutInputs? GetModuleCutInputs()
    {
        string source = InputPath.Text.Trim();
        if (!File.Exists(source) || BluRayPlaylists.IsBluRayInput(source)) return null;
        if (_currentModule == "Injector" && _injectorVideo is { } video)
        {
            string rpu = InjectorRpuPath.Text.Trim();
            if (_injectorDvValid && FileInputRules.IsDolbyVision(rpu) && File.Exists(rpu))
                return new("Injector", source, video, rpu, null);
            if (video.RpuInspection == RpuInspection.Read)
                return new("Injector", source, video, source, video);
            string hdr = InjectorHdr10PlusPath.Text.Trim();
            if (HasValidInjectorHdr() && File.Exists(hdr))
                return new("Injector", source, video, hdr, null, true);
        }
        if (_currentModule == "Hybrid" && _hybridVideo is { } hybrid)
        {
            string donor = HybridSource.Text.Trim();
            if (File.Exists(donor) && _hybridDonor is { RpuInspection: RpuInspection.Read } dvDonor)
                return new("Hybrid", source, hybrid, donor, dvDonor);
            if (hybrid.RpuInspection == RpuInspection.Read)
                return new("Hybrid", source, hybrid, source, hybrid);
            if (SelectedDv == DvChoice.GenerateSource && SourceHasHdr)
                return new("Hybrid", source, hybrid, source, hybrid, true);
            if (SelectedDv == DvChoice.GenerateDonor && DonorHasHdr &&
                File.Exists(donor) && _hybridDonor is { } hdrDonor)
                return new("Hybrid", source, hybrid, donor, hdrDonor, true);
            if (File.Exists(donor) && DonorHasHdr && _hybridDonor is { } fallbackDonor)
                return new("Hybrid", source, hybrid, donor, fallbackDonor, true);
            if (SourceHasHdr)
                return new("Hybrid", source, hybrid, source, hybrid, true);
        }
        return null;
    }
    private void RefreshModuleSceneCuts(bool automatic = true)
    {
        if (!IsInitialized || InjectorSceneCuts is null || HybridSceneCuts is null) return;
        var inputs = GetModuleCutInputs() ?? GetModuleHdrCutInputs();
        InjectorSceneCuts.Content = HybridSceneCuts.Content = T("Scenecuts analysis");
        InjectorSceneCuts.Visibility = _currentModule == "Injector" && inputs is not null ? Visibility.Visible : Visibility.Collapsed;
        HybridSceneCuts.Visibility = _currentModule == "Hybrid" && inputs is not null ? Visibility.Visible : Visibility.Collapsed;
        bool running = inputs is not null && _moduleCutJobs.TryGetValue(inputs.Key, out var job) && !job.IsCompleted;
        InjectorSceneCuts.IsEnabled = HybridSceneCuts.IsEnabled = inputs is not null && !running && _activeOperationCount == 0;
        if (!automatic || inputs is null || _activeOperationCount != 0) return;
        var options = AppSettings.LoadModule("Options");
        if (!bool.TryParse(options["AutomaticSceneCuts"]?.ToString(), out bool enabled) || !enabled) return;
        if (options["AutomaticSceneCutMode"]?.ToString() != "Always" && inputs.Video.IsRawElementaryStream) return;
        var hdrInputs = GetModuleHdrCutInputs();
        if (hdrInputs is not null && hdrInputs.Key != inputs.Key)
        {
            if (!_failedSceneCutJobs.Contains(inputs.Key) && !_failedSceneCutJobs.Contains(hdrInputs.Key) &&
                (!_moduleCutJobs.ContainsKey(inputs.Key) || !_moduleCutJobs.ContainsKey(hdrInputs.Key)) &&
                !_activeSceneCutDisplays.Contains(inputs.Key) && !_activeSceneCutDisplays.Contains(hdrInputs.Key))
                _ = RunModuleSceneCutSelectionAsync(inputs, hdrInputs, SceneCutMetadata.Both, false);
            return;
        }
        if (_failedSceneCutJobs.Contains(inputs.Key)) return;
        if (!_moduleCutJobs.TryGetValue(inputs.Key, out var existingJob)) _ = RunModuleSceneCutsAsync(inputs, false);
        else if (existingJob.IsCompletedSuccessfully) ShowModuleCutResult(inputs, existingJob.Result);
    }

    private async void ModuleSceneCuts_Click(object sender, RoutedEventArgs e)
    {
        if (_activeOperationCount != 0) return;
        var inputs = GetModuleCutInputs();
        var hdr = GetModuleHdrCutInputs();
        if (inputs is null && hdr is null) return;
        if (inputs?.HdrJson == true) { hdr = inputs; inputs = null; }
        var choice = SceneCutChoiceWindow.Choose(this, inputs is not null, hdr is not null);
        await RunModuleSceneCutSelectionAsync(inputs, hdr, choice, true);
    }

    private async Task RunModuleSceneCutSelectionAsync(CutInputs? rpu, CutInputs? hdr, SceneCutMetadata choice, bool manual)
    {
        if (choice == SceneCutMetadata.None || !ConfirmSceneCutNotice()) return;
        var selected = new List<CutInputs>();
        if (choice.HasFlag(SceneCutMetadata.Rpu) && rpu is not null) selected.Add(rpu);
        if (choice.HasFlag(SceneCutMetadata.Hdr10Plus) && hdr is not null) selected.Add(hdr);
        selected = selected.DistinctBy(item => item.Key).ToList();
        using var selection = new CancellationTokenSource();
        string module = _currentModule;
        _sceneCutSelections.Add((module, selection));
        try
        {
            if (ProcessingSettings.BatchParallelism > 1)
                await Task.WhenAll(selected.Select(item => RunModuleSceneCutsAsync(item, manual, selection.Token)));
            else
                foreach (var item in selected)
                {
                    if (selection.IsCancellationRequested) break;
                    await RunModuleSceneCutsAsync(item, manual, selection.Token);
                }
        }
        finally { _sceneCutSelections.RemoveAll(item => item.Source == selection); }
    }


    private void UpdateSceneCutCancelButton()
    {
        if (CancelOperationButton is null || _operationCancellation is not null) return;
        bool visible = _currentModule is "Injector" or "Hybrid" &&
            _sceneCutCancellation.Values.Any(item => item.Module == _currentModule);
        if (visible)
        {
            _sceneCancelButtonOwned = true;
            CancelOperationButton.Content = "■  " + T("Cancel");
            CancelOperationButton.ToolTip = T("Cancel scene-cut analysis.");
            CancelOperationButton.IsEnabled = !_sceneCutCancellation.Values
                .Where(item => item.Module == _currentModule).All(item => item.Source.IsCancellationRequested);
            CancelOperationButton.Visibility = Visibility.Visible;
        }
        else if (_sceneCancelButtonOwned)
        {
            _sceneCancelButtonOwned = false;
            CancelOperationButton.Visibility = Visibility.Collapsed;
            CancelOperationButton.ToolTip = null;
        }
    }

    private bool CancelModuleSceneCuts()
    {
        if (_currentModule is not ("Injector" or "Hybrid") || _operationCancellation is not null) return false;
        var jobs = _sceneCutCancellation.Values.Where(item => item.Module == _currentModule).ToArray();
        if (jobs.Length == 0) return false;
        foreach (var selection in _sceneCutSelections.Where(item => item.Module == _currentModule).ToArray())
            selection.Source.Cancel();
        foreach (var job in jobs) job.Source.Cancel();
        CancelOperationButton.IsEnabled = false;
        SetMediaInfoProgressBadge(T("Cancelling …"));
        return true;
    }
    private bool IsCurrentCutInput(CutInputs inputs) =>
        _activeOperationCount == 0 && (GetModuleCutInputs()?.Key == inputs.Key ||
            GetModuleHdrCutInputs()?.Key == inputs.Key);

    private void ShowModuleCutResult(CutInputs inputs, SceneCutComparison result)
    {
        if (!IsCurrentCutInput(inputs)) return;
        if (!inputs.HdrJson || GetModuleCutInputs()?.Key == inputs.Key) ApplyModuleSceneCutDelay(inputs, result);
        RenderModuleResults();
        string details = string.Join(Environment.NewLine, result.RpuCuts.Select(frame =>
            string.Format(result.ReferenceIsVideo ? T("Donor video frame {0} · Video: {1}") : inputs.HdrJson ? T("HDR10+ frame {0} · Video: {1}") : T("RPU frame {0} · Video: {1}"), frame,
                SceneCutPresentation.Match(frame, result.MatchedVideoFrames.GetValueOrDefault(frame)))));
        if (result.HasVariableOffset)
            details += Environment.NewLine + string.Join(Environment.NewLine, SceneCutPresentation.DriftLines(result));
        (inputs.Module == "Injector" ? InjectorSceneCuts : HybridSceneCuts).ToolTip =
            OptionTooltips.Text(inputs.Module == "Injector" ? "InjectorSceneCuts" : "HybridSceneCuts") +
            (details.Length > 0 ? Environment.NewLine + details : string.Empty);
    }

    private async Task RunModuleSceneCutsAsync(CutInputs inputs, bool manual, CancellationToken selectionToken = default)
    {
        if (!ConfirmSceneCutNotice()) return;
        string key = inputs.Key;
        if (manual) _failedSceneCutJobs.Remove(key);
        else if (_failedSceneCutJobs.Contains(key)) return;
        _appliedSceneCutDelays.Remove(key);
        if (_moduleCutJobs.TryGetValue(key, out var existing) && !existing.IsCompleted) return;
        if (inputs.Video.IsRawElementaryStream && !long.TryParse(inputs.Video.FrameCount, out long frames))
        {
            var prompt = new RawFrameCountPrompt { Owner = this };
            if (prompt.ShowDialog() != true)
            {
                _failedSceneCutJobs.Add(key);
                _moduleCutJobs.Remove(key);
                RefreshModuleSceneCuts(false);
                return;
            }
        }
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(selectionToken);
        _sceneCutCancellation[key] = (inputs.Module, cancellation);
        UpdateSceneCutCancelButton();
        async Task<SceneCutComparison> Analyze()
        {
            var tools = new ToolLocator();
            var log = new AnalysisDebugLog(inputs.VideoPath, inputs.Module, "Scene-cut analysis");
            var runner = new ProcessRunner(log) { ReportFfmpegProgress = true };
            if (!inputs.HdrJson && inputs.Module == "Hybrid" && inputs.RpuVideo is { } donorVideo &&
                !string.Equals(inputs.VideoPath, inputs.RpuPath, StringComparison.OrdinalIgnoreCase))
            {
                var videoComparison = await new SceneCutAnalyzer(tools, runner).AnalyzeVideosAsync(
                    inputs.VideoPath, inputs.Video, inputs.RpuPath, donorVideo, cancellation.Token,
                    status: message => Dispatcher.Invoke(() => { if (IsCurrentCutInput(inputs)) SetSceneCutStatus(message); }),
                    progress: percent => Dispatcher.Invoke(() =>
                    {
                        if (!IsCurrentCutInput(inputs)) return;
                        RpuProgressBar.Visibility = StatusProgressPanel.Visibility = Visibility.Visible;
                        RpuProgressBar.IsIndeterminate = percent is null;
                        if (percent is double p) RpuProgressBar.Value = p;
                        UpdateSceneCutProgressText(percent);
                    }), onFrame: (frame, total) => Dispatcher.Invoke(() =>
                    {
                        if (IsCurrentCutInput(inputs)) ShowSceneCutFrame(frame, total);
                    }));
                if (videoComparison is not null)
                {
                    SceneCutTrace.WriteResult(log, videoComparison);
                    return videoComparison;
                }
            }
            async Task ProvideRpu(string output, CancellationToken token)
            {
                var extractor = new RpuExtractor(tools, runner);
                string ext = Path.GetExtension(inputs.RpuPath).ToLowerInvariant();
                if (ext == ".bin") File.Copy(inputs.RpuPath, output);
                else if (ext == ".xml")
                {
                    string dovi = tools.Find("dovi_tool.exe") ?? throw new FileNotFoundException(
                        T("Required external tool '{0}' was not found in the tools directory.", "dovi_tool.exe"));
                    var generated = await runner.RunAsync(dovi, new[] { "generate", "--xml", inputs.RpuPath, "--rpu-out", output }, cancellationToken: token);
                    if (!RpuAnalyzer.IsValidXmlGeneration(generated, output))
                        throw new InvalidDataException(T("Dolby Vision XML analysis failed: {0}", generated.StandardError));
                }
                else if (ext is ".hevc" or ".h265")
                    await extractor.ExtractFromHevcAsync(inputs.RpuPath, output, cancellationToken: token);
                else
                {
                    var layout = inputs.RpuVideo?.StreamLayout;
                    long frames = RpuProgressFrames(inputs.RpuVideo);
                    void Observe(object? sender, ProcessOutputEvent outputEvent)
                    {
                        var tool = Path.GetFileNameWithoutExtension(outputEvent.ExecutablePath).ToLowerInvariant();
                        if (tool == "dovi_tool")
                        {
                            if (ReadToolProgress(tool, outputEvent.Text, frames, 0) is double percent)
                                Dispatcher.Invoke(() =>
                                {
                                    if (!IsCurrentCutInput(inputs)) return;
                                    RpuProgressBar.IsIndeterminate = false;
                                    RpuProgressBar.Value = Math.Min(99, percent);
                                    StatusProgressText.Text = $"{RpuProgressBar.Value:0} %";
                                });
                            return;
                        }
                        if (OutputFrame(tool, outputEvent.Text) is not long frame) return;
                        Dispatcher.Invoke(() =>
                        {
                            if (!IsCurrentCutInput(inputs)) return;
                            ShowFfmpegFrame(frame, frames, T("Analyzing RPU …"));
                            RpuProgressBar.IsIndeterminate = frames <= 0;
                            if (frames <= 0) return;
                            RpuProgressBar.Value = Math.Min(99, 100d * frame / frames);
                            StatusProgressText.Text = $"{RpuProgressBar.Value:0} %";
                        });
                    }
                    runner.OutputReceived += Observe;
                    try { await extractor.ExtractFromContainerAsync(inputs.RpuPath,
                        layout?.IsDualLayer == true ? layout.EnhancementLayerIndex : layout?.BaseLayerIndex,
                        output, cancellationToken: token, showProgress: true, singleVideo: inputs.RpuVideo?.VideoCount == "1",
                        allowNativeFallback: false); }
                    finally { runner.OutputReceived -= Observe; }
                }
            }
            IReadOnlyList<long>? hdrCuts = null;
            if (inputs.HdrJson && FileInputRules.IsJson(inputs.RpuPath))
            {
                hdrCuts = await Hdr10PlusSceneCuts.ReadAsync(inputs.RpuPath, cancellation.Token);
            }
            else if (inputs.HdrJson)
            {
                using var temp = TempArtifactRegistry.BeginOperation();
                string json = Path.Combine(temp.DirectoryPath, "hdr-scenes.json");
                await Dispatcher.InvokeAsync(() => { if (IsCurrentCutInput(inputs)) SetMediaInfoProgressBadge(T("Analyzing HDR10+ JSON …")); });
                await new Hdr10PlusStreamExtractor(tools, runner).ExtractAsync(inputs.RpuPath,
                    inputs.RpuVideo?.StreamLayout?.BaseLayerIndex, json, cancellation.Token);
                hdrCuts = await Hdr10PlusSceneCuts.ReadAsync(json, cancellation.Token);
            }
            var analyzer = new SceneCutAnalyzer(tools, runner);
            var comparison = await analyzer.AnalyzeAsync(inputs.VideoPath, inputs.Video, cancellation.Token,
                status: message => Dispatcher.Invoke(() => { if (IsCurrentCutInput(inputs)) SetSceneCutStatus(message); }),
                progress: percent => Dispatcher.Invoke(() =>
                {
                    if (!IsCurrentCutInput(inputs)) return;
                    RpuProgressBar.Visibility = StatusProgressPanel.Visibility = Visibility.Visible;
                    RpuProgressBar.IsIndeterminate = percent is null;
                    if (percent is double p) RpuProgressBar.Value = p;
                    UpdateSceneCutProgressText(percent);
                }), provideRpu: inputs.HdrJson ? null : ProvideRpu, onFrame: (frame, total) => Dispatcher.Invoke(() =>
                {
                    if (IsCurrentCutInput(inputs)) ShowSceneCutFrame(frame, total);
                }), suppliedCuts: hdrCuts);
            SceneCutTrace.WriteResult(log, comparison, inputs.HdrJson);
            return comparison;
        }
        _activeSceneCutDisplays.Add(key);
        if (IsCurrentCutInput(inputs))
        {
            SetMediaInfoFooterCompleted(false);
            WorkflowStatus(2, T("Analyzing Scene cuts …"), true);
            AnalysisStagesPanel.Visibility = Visibility.Collapsed;
            StatusProgressPanel.Visibility = RpuProgressBar.Visibility = Visibility.Visible;
            RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
            RpuProgressBar.IsIndeterminate = true;
            RpuProgressBar.Value = 0;
            StatusProgressText.Text = string.Empty;
        }
        var task = Analyze();
        _moduleCutJobs[key] = task;
        RefreshModuleSceneCuts(false);
        try { var result = await task; cancellation.Token.ThrowIfCancellationRequested(); ShowModuleCutResult(inputs, result); }
        catch (Exception) when (cancellation.IsCancellationRequested)
        {
            _failedSceneCutJobs.Add(key);
            _moduleCutJobs.Remove(key);
        }
        catch (Exception ex)
        {
            _failedSceneCutJobs.Add(key);
            _moduleCutJobs.Remove(key);
            if (IsCurrentCutInput(inputs))
            {
                RenderModuleResults();
                SceneCutStatusTitle.Text = "⚠ " + T("Scenecuts analysis") + " · " + T("Error");
                SetSceneCutBadgeColor(false, error: true);
                SceneCutStatusPanel.ToolTip = ex.Message;
                SceneCutStatusPanel.Visibility = Visibility.Visible;
                SetErrorBadge();
                ReadyBadge.ToolTip = ex.Message;
                if (manual) ToolMessageDialog.Show(this, T("Scene-cut analysis failed.\n\nDetails:\n{0}", ex.Message),
                    T("Scenecuts analysis"), ToolMessageKind.Error);
            }
        }
        finally
        {
            _sceneCutCancellation.Remove(key);
            UpdateSceneCutCancelButton();
            _activeSceneCutDisplays.Remove(key);
            if (IsCurrentCutInput(inputs) && _activeSceneCutDisplays.Count == 0)
            {
                // Restore the measured letterbox after releasing the scene-cut display.
                if (!_badgeError) RenderModuleResults();
                else if (L5CurrentVideo() is { DetectedAreaValues: not null } video)
                {
                    UpdateActiveAreaVisual(video);
                    CompletedLetterboxPanel.Visibility = ActiveAreaVisualPanel.Visibility;
                }
                HideInactiveProgress();
                QueueIdleBadge();
            }
            RefreshModuleSceneCuts(false);
        }
    }
}

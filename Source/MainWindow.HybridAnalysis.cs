using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private CancellationTokenSource? _hybridSourceCancellation, _hybridDonorCancellation;
    private CancellationTokenSource? _hybridAreaCancellation;
    private VideoAnalysisResult? _hybridVideo, _hybridDonor;
    private bool _hybridResetting;

    private void ResetHybridAnalysis()
    {
        _hybridAreaCancellation?.Cancel();
        _hybridSourceCancellation?.Cancel();
        _hybridDonorCancellation?.Cancel();
        _hybridSourceCancellation = _hybridDonorCancellation = null;
        _hybridVideo = _hybridDonor = null;
        ClearHybridAnalysisDisplay();
    }

    private void ClearHybridAnalysisDisplay()
    {
        if (HybridSourceVideoSummary is null || HybridSourceArea is null || HybridSourceSummary is null) return;
        if (_currentModule == "Hybrid") CompletedLetterboxPanel.Visibility = Visibility.Collapsed;
        HybridSourceVideoSummary.Visibility = HybridSourceArea.Visibility = Visibility.Collapsed;
        HybridSourceSummary.Visibility = HybridRpuAreaSummary.Visibility = HybridSourceWarning.Visibility = Visibility.Collapsed;
    }

    private bool _hybridPairPulse;
    private string? _hybridSingleShownKey;
    private bool HybridSingleSourceHdr => !HybridBatchMode && _hybridVideo is not null &&
        _hybridVideo.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(InputPath.Text.Trim(), HybridInputFile(true), StringComparison.OrdinalIgnoreCase);

    private static bool HasHybridBatchVideos(string path)
    {
        try { return HybridVideos(path).Length > 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    private void UpdateHybridPairButtonPulse()
    {
        if (!_hybridUiReady) return;
        if (!IsInitialized || HybridPairButton is null || InputPath is null || HybridSource is null) return;
        bool foldersReady = HybridTwoFolders &&
            HasHybridBatchVideos(InputPath.Text.Trim()) && HasHybridBatchVideos(HybridSource.Text.Trim());
        bool sourceReady = HybridSingleSourceHdr || foldersReady;
        bool donorReady = HybridSingleSourceHdr && _hybridDonor is { } donor &&
            (donor.HasDolbyVision || donor.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase));
        bool canOpen = sourceReady && _activeOperationCount == 0 && _hybridPairingKey is null;
        HybridPairButton.IsEnabled = canOpen;
        HybridPairButton.Visibility = canOpen ? Visibility.Visible : Visibility.Collapsed;
        bool pulse = canOpen && !donorReady && !HybridTwoFolders;
        if (pulse != _hybridPairPulse)
        {
            _hybridPairPulse = pulse;
            if (pulse)
            {
                var animation = new System.Windows.Media.Animation.DoubleAnimation(1, 0.45, TimeSpan.FromMilliseconds(650))
                { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
                HybridPairButton.BeginAnimation(UIElement.OpacityProperty, animation);
            }
            else HybridPairButton.BeginAnimation(UIElement.OpacityProperty, null);
        }
        if (!HybridSingleSourceHdr || string.IsNullOrWhiteSpace(HybridSource.Text)) _hybridSingleShownKey = null;
        if (donorReady && _activeOperationCount == 0 && _hybridPairingKey is null && _currentModule == "Hybrid")
        {
            string key = HybridFolderKey;
            if (_hybridSingleShownKey != key)
            {
                _hybridSingleShownKey = key;
                Dispatcher.BeginInvoke(new Action(() => { if (HybridFolderKey == key && HybridSingleSourceHdr && _hybridDonor is not null) _ = OpenHybridPairingAsync(); }));
            }
        }
    }

    private async Task ValidateHybridBatchSourceFileAsync(string path)
    {
        if (!IsHybridVideoFile(path)) return;
        try
        {
            var analyzer = new VideoAnalyzer(new ToolLocator(), new ProcessRunner(), "Hybrid");
            var (_, video) = await _videoSession.GetDetachedAsync(analyzer, path, CancellationToken.None);
            if (_currentModule != "Hybrid" || !HybridBatchMode ||
                !string.Equals(InputPath.Text.Trim(), path, StringComparison.OrdinalIgnoreCase)) return;
            if (IsHybridProfile5(video))
            {
                SetHybridProfile5SourceWarning();
                HybridStart.IsEnabled = false;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A tool failure alone does not establish an invalid source.
        }
    }
    private void ScheduleHybridAnalysis(bool sourceChanged)
    {
        if (!IsInitialized || _currentModule != "Hybrid" || _hybridResetting) return;
        if (HybridInputKindsConflict) return;
        HybridPairButton.ToolTip = T("Pair assignment");
        UpdateHybridPairButtonPulse();
        if (HybridBatchView.Visibility == Visibility.Visible && (!_hybridPairKey?.Equals(HybridFolderKey, StringComparison.Ordinal) ?? true))
            HideHybridBatchList();
        if (HybridBatchMode)
        {
            if (sourceChanged && IsHybridVideoFile(InputPath.Text.Trim()))
                _ = ValidateHybridBatchSourceFileAsync(InputPath.Text.Trim());
            _hybridSourceCancellation?.Cancel();
            _hybridDonorCancellation?.Cancel();
            _hybridSourceCancellation = _hybridDonorCancellation = null;
            _hybridVideo = _hybridDonor = null;
            ClearHybridAnalysisDisplay();
            HybridOptions.Visibility = Visibility.Visible;
            ConfigureHybridHdr();
            UpdateHybridAvailability();
            if (HybridTwoFolders && _hybridPairKey != HybridFolderKey && _hybridDismissedKey != HybridFolderKey)
                _ = OpenHybridPairingAsync();
            return;
        }
        var previous = sourceChanged ? _hybridSourceCancellation : _hybridDonorCancellation;
        previous?.Cancel();
        if (sourceChanged && !string.IsNullOrWhiteSpace(InputPath.Text) && _sourceFailureModule == "Hybrid")
        {
            _sourceFailureModule = null;
            SourceFailureStatus.Visibility = Visibility.Collapsed;
        }
        if (sourceChanged)
        {
            _hybridAreaCancellation?.Cancel();
            _hybridAreaCancellation = null;
            _hybridAreaDefaultKey = null;
            _hybridVideo = null;
            CompletedLetterboxPanel.Visibility = Visibility.Collapsed;
            HybridSourceVideoSummary.Visibility = HybridSourceArea.Visibility = Visibility.Collapsed;
        }
        else
        {
            _hybridAreaDefaultKey = null;
            _hybridDonor = null;
            HybridSourceSummary.Visibility = HybridRpuAreaSummary.Visibility = HybridSourceWarning.Visibility = Visibility.Collapsed;
            HybridSourceSummary.Text = HybridRpuAreaSummary.Text = HybridSourceWarning.Text = string.Empty;
            DisplayHybridAnalysis();
        }
        RefreshModuleSceneCuts(false);
        string path = HybridInputFile(sourceChanged);
        if (HybridBatchMode && path.Length == 0 && !string.IsNullOrWhiteSpace(InputPath.Text))
            SetInputWarning(sourceChanged ? SourceInputWarning : HybridSourceWarning, T("No matching metadata."));
        if (!File.Exists(path) || Path.GetExtension(path).ToLowerInvariant() is not (".mkv" or ".mp4"))
        {
            if (path.Length > 0)
            {
                var warning = !FileInputRules.IsSource(path, "Hybrid")
                    ? T("Please select a supported input ({0}).", "MKV / MP4") : T("Check the file path");
                SetInputWarning(sourceChanged ? SourceInputWarning : HybridSourceWarning, warning);
            }
            if (string.IsNullOrWhiteSpace(HybridSource.Text) && _hybridVideo is not null)
            {

                ConfigureHybridHdr();
                UpdateHybridAvailability();
                HybridOptions.Visibility = _hybridVideo is not null ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            HybridOptions.Visibility = _hybridVideo is not null ? Visibility.Visible : Visibility.Collapsed; UpdateHybridAvailability();
            return;
        }
        RefreshModuleSceneCuts(false);
        HybridOptions.Visibility = _hybridVideo is not null ? Visibility.Visible : Visibility.Collapsed;
        var cancellation = new CancellationTokenSource();
        if (sourceChanged) _hybridSourceCancellation = cancellation;
        else _hybridDonorCancellation = cancellation;
        UpdateHybridAvailability();
        _ = RunHybridAnalysisAsync(path, sourceChanged, cancellation);
    }

    private void QueueHybridActiveArea()
    {
        if (_hybridAreaCancellation is not null || _hybridVideo is not { } video) return;
        string path = HybridInputFile(true);
        if (!File.Exists(path)) return;
        var cancellation = _hybridAreaCancellation = new CancellationTokenSource();
        _ = RunHybridActiveAreaAsync(path, video, cancellation);
    }

    private async Task RunHybridActiveAreaAsync(string path, VideoAnalysisResult video, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        try
        {
            await _analysisQueue.Enqueue(async () =>
            {
                bool Current() => !token.IsCancellationRequested &&
                    string.Equals(HybridInputFile(true), path, StringComparison.OrdinalIgnoreCase);
                if (!Current()) return;
                if (_currentModule == "Hybrid")
                {
                    BeginSharedAnalysisStatus();
                    SetAnalysisStages(2);
                }
                var analyzer = new VideoAnalyzer(new ToolLocator(), new ProcessRunner(), "Hybrid");
                bool failed = false;
                var detection = await _videoSession.GetActiveAreaAsync(analyzer, path, video.DurationSeconds,
                    video.RpuActiveAreaValues, token, status: status => Dispatcher.Invoke(() =>
                    {
                        if (Current() && _currentModule == "Hybrid") ApplyAnalysisStatus(status, ref failed);
                    }));
                if (ActiveAreaPreviewService.AlwaysRender)
                    await ActiveAreaPreviewService.PrepareAsync(video, path, token);
                if (!Current() || _hybridVideo is null) return;
                var updated = _hybridVideo with
                {
                    DetectedAreaValues = detection.Area,
                    DetectedActiveArea = FormatActiveAreaValue(detection.Area),
                    HasMultipleActiveAreas = detection.HasMultipleAreas,
                    AllSamplesDifferFromRpu = detection.AllSamplesDifferFromRpu
                };
                _hybridVideo = updated;
                if (_currentModule != "Hybrid") return;
                ApplyHybridAreaDefaults();
                SetHybridDetectedManualArea(detection.HasMultipleAreas ? ActiveArea.Zero : detection.Area);
                UpdateActiveAreaVisual(updated);
                CompletedLetterboxPanel.Visibility = Visibility.Visible;
                DisplayHybridAnalysis();
                UpdateHybridAvailability();
                CompleteSharedAnalysisStatus(updated);
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested && _currentModule == "Hybrid" &&
                string.Equals(HybridInputFile(true), path, StringComparison.OrdinalIgnoreCase))
            {
                SetErrorBadge();
                ToolMessageDialog.Show(this, T("The Active Area analysis failed.\n\nDetails:\n{0}", ex.Message),
                    T("Active Area error"), ToolMessageKind.Error);
            }
        }
        finally
        {
            if (_hybridAreaCancellation == cancellation) _hybridAreaCancellation = null;
            cancellation.Dispose();
        }
    }

    private async Task RunHybridAnalysisAsync(string path, bool source, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        try
        {
            await _analysisQueue.Enqueue(async () =>
            {
                await Task.Delay(250, token);
                bool Current() => !token.IsCancellationRequested && _currentModule == "Hybrid" &&
                    string.Equals(HybridInputFile(source), path, StringComparison.OrdinalIgnoreCase);
                if (!Current()) return;
                if (source) BeginSharedAnalysisStatus();
                var analyzer = new VideoAnalyzer(new ToolLocator(), new ProcessRunner(), "Hybrid");

                bool failed = false;
                void Status(string status)
                {
                    Dispatcher.Invoke(() => { if (source && Current()) ApplyAnalysisStatus(status, ref failed); });
                }
                var (_, video) = await _videoSession.GetDetachedAsync(analyzer, path, token, analysisStatus: Status);
                if (!Current()) return;
                if (source && IsHybridProfile5(video))
                {
                    // Keep the shared source available to other modules.
                    _hybridVideo = null;
                    HybridOptions.Visibility = _hybridVideo is not null ? Visibility.Visible : Visibility.Collapsed;
                    UpdateHybridAvailability();
                    SetHybridProfile5SourceWarning();
                    SetMediaInfoFooterCompleted(false);
                    _sourceFailureModule = _currentModule;
                    SourceFailureStatus.Visibility = Visibility.Collapsed;
                    return;
                }
                // Publish available badges before starting the optional area scan.
                int.TryParse(video.RpuProfile, out int earlyProfile);
                var summary = source ? HybridSourceVideoSummary : HybridSourceSummary;
                SetHybridVideoSummary(summary, video, earlyProfile, useRpuPrimaries: !source);
                summary.Visibility = Visibility.Visible;
                UpdateMkvToMp4SourceFrame();
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                if (!Current()) return;
                if (source && (HybridRpuReference() is not null || DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders ||
                    (HybridAreaEnabled.IsChecked == true && HybridAreaMode.SelectedIndex == 0)))
                {
                    var area = await _videoSession.GetActiveAreaAsync(analyzer, path, video.DurationSeconds,
                        video.RpuActiveAreaValues, token, status: Status);
                    if (ActiveAreaPreviewService.AlwaysRender) await ActiveAreaPreviewService.PrepareAsync(video, path, token);
                    video = video with { DetectedAreaValues = area.Area, DetectedActiveArea = FormatActiveAreaValue(area.Area),
                        HasMultipleActiveAreas = area.HasMultipleAreas, AllSamplesDifferFromRpu = area.AllSamplesDifferFromRpu };
                }
                if (!Current()) return;
                if (source) _hybridVideo = video; else _hybridDonor = video;
                if (source && HybridAreaEnabled.IsChecked == true && HybridAreaMode.SelectedIndex == 0 &&
                    video.DetectedAreaValues is null)
                    _ = Dispatcher.BeginInvoke(new Action(QueueHybridActiveArea));
                if (source && video.DetectedAreaValues is not null) ApplyHybridAreaDefaults();
                if (source)
                {
                    CompleteSharedAnalysisStatus(video);
                    if (video.DetectedAreaValues is { } manualArea)
                        SetHybridDetectedManualArea(video.HasMultipleActiveAreas ? ActiveArea.Zero : manualArea);
                    UpdateActiveAreaVisual(video);
                    CompletedLetterboxPanel.Visibility = video.DetectedAreaValues is not null ? Visibility.Visible : Visibility.Collapsed;
                }
                DisplayHybridAnalysis();
                ConfigureHybridHdr();
                ApplyHybridAreaDefaults();
                ApplyPendingL5HybridHandoff();
                UpdateHybridAvailability();
                HybridOptions.Visibility = _hybridVideo is not null ? Visibility.Visible : Visibility.Collapsed;
                RenderModuleResults();
            RefreshModuleSceneCuts();
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested && _currentModule == "Hybrid")
            {
                if (source)
                {
                    HandleSourceVideoAnalysisFailure(path);
                    return;
                }
                if (!source && string.Equals(HybridSource.Text.Trim(), path, StringComparison.OrdinalIgnoreCase))
                {
                    if (ex is UnsupportedVideoInputException)
                    {
                        SetInputWarning(HybridSourceWarning, T("This file is not supported by DDVT and is not a valid video file."));
                    }
                    else SetInputWarning(HybridSourceWarning, T("The source video could not be analyzed. Check that the file is a supported video."));
                    UpdateHybridAvailability();
                }
            }
        }
        finally
        {
            if (_hybridSourceCancellation == cancellation) _hybridSourceCancellation = null;
            if (_hybridDonorCancellation == cancellation) _hybridDonorCancellation = null;
            cancellation.Dispose();
        }
    }

    private void DisplayHybridAnalysis()
    {
        HybridSourceInfo.Inlines.Clear();
        HybridSourceInfo.Visibility = Visibility.Collapsed;
        if (_hybridVideo is { } video)
        {
            int.TryParse(video.RpuProfile, out int profile);
            SetHybridVideoSummary(HybridSourceVideoSummary, video, profile, useRpuPrimaries: false);
            HybridSourceVideoSummary.Visibility = Visibility.Visible;
            if (video.DetectedAreaValues is { } area)
            {
                DetectedValueBadges.RenderActiveArea(HybridSourceArea, area);

                HybridSourceArea.Visibility = Visibility.Visible;
            }
        }
        if (_hybridDonor is not { } donor)
        {
            UpdateMkvToMp4SourceFrame();
            return;
        }
        int.TryParse(donor.RpuProfile, out int donorProfile);
        SetHybridVideoSummary(HybridSourceSummary, donor, donorProfile, useRpuPrimaries: true);
        if (donor.RpuInspection == RpuInspection.NotDetected)
        {
            SetSourceInfoMessage(HybridSourceInfo, T("No Dolby Vision RPU detected."));
            HybridSourceInfo.Visibility = Visibility.Visible;
        }
        HybridSourceSummary.Visibility = Visibility.Visible;
        HybridRpuAreaSummary.Inlines.Clear();
        if (donor.RpuActiveAreaValues is { } rpuArea)
        {
            RenderHybridRpuArea(DisplayedRpuArea(rpuArea, _hybridVideo?.DetectedAreaValues)!, _hybridVideo?.DetectedAreaValues);
            HybridRpuAreaSummary.Visibility = Visibility.Visible;
        }
        UpdateMkvToMp4SourceFrame();
    }

    private void RenderHybridRpuArea(ActiveArea area, ActiveArea? reference)
    {
        DetectedValueBadges.RenderActiveArea(HybridRpuAreaSummary, area, true, reference);
    }

    private static string? HybridPrimaries(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.Contains("2020", StringComparison.OrdinalIgnoreCase)) return "BT.2020";
        if (value.Contains("P3", StringComparison.OrdinalIgnoreCase) &&
            (value.Contains("D65", StringComparison.OrdinalIgnoreCase) || value.Contains("Display", StringComparison.OrdinalIgnoreCase)))
            return "Display P3";
        return null;
    }

    private void SetHybridVideoSummary(System.Windows.Controls.TextBlock target, VideoAnalysisResult video, int profile, bool useRpuPrimaries)
    {
        string? sourcePrimaries = HybridPrimaries(_hybridVideo?.MasteringPrimaries);
        string? donorPrimaries = HybridPrimaries(_hybridDonor?.RpuL9MasteringDcp);
        string? primaries = useRpuPrimaries ? donorPrimaries : sourcePrimaries;
        bool mismatch = MasteringPrimariesComparison.Mismatch(sourcePrimaries, donorPrimaries);
        string summary = DemuxPanel.FormatVideoSummary(video, profile, video.HasDolbyVision,
            video.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase), useRpuPrimaries);
        var parts = summary.Split("    ·    ").Where(part =>
            HybridPrimaries(part.TrimStart('⚠', ' ')) is null).ToList();
        target.Inlines.Clear();
        for (int i = 0; i < parts.Count; i++)
        {
            DetectedValueBadges.Add(target.Inlines, parts[i], DetectedValueBadges.Green);
            if (i == 1 && primaries is not null)
                DetectedValueBadges.Add(target.Inlines, primaries,
                    mismatch ? DdvtPalette.Get("WarningText") : DetectedValueBadges.Green);
        }
    }
}




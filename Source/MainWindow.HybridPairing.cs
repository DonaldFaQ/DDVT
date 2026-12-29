using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using DDVT.Toolset.Core.Settings;
using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private string? _hybridPairKey, _hybridPairingKey, _hybridDismissedKey, _hybridPulseFilesKey;
    private string? _hybridFolderSnapshot;
    private readonly Dictionary<string, List<HybridPair>> _hybridSessionAssignments = new(StringComparer.OrdinalIgnoreCase);

    private List<HybridPair> RefreshHybridAssignments(List<HybridPairFile> files, string key)
    {
        if (!_hybridSessionAssignments.TryGetValue(key, out var saved))
            return CreateHybridPairs(files);

        var available = files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<HybridPair>();
        // Reserve explicitly assigned files before generating new automatic pairs.
        foreach (var old in saved.Where(p => p.IsManual || p.SourceMissing))
        {
            if (!available.TryGetValue(old.Source.Path, out var source) || used.Contains(source.Path)) continue;
            HybridPairFile? donor = null;
            if (old.Donor is not null && (!available.TryGetValue(old.Donor.Path, out donor) || used.Contains(donor.Path) ||
                string.Equals(source.Path, donor.Path, StringComparison.OrdinalIgnoreCase))) continue;
            var pair = old.Copy();
            pair.Source = source;
            pair.Donor = donor;
            result.Add(pair);
            used.Add(source.Path);
            if (donor is not null) used.Add(donor.Path);
        }
        foreach (var automatic in CreateHybridPairs(files.Where(f => !used.Contains(f.Path)).ToList()))
        {
            var previous = saved.FirstOrDefault(p => string.Equals(p.Source.Path, automatic.Source.Path, StringComparison.OrdinalIgnoreCase)
                && string.Equals(p.Donor?.Path, automatic.Donor?.Path, StringComparison.OrdinalIgnoreCase));
            if (previous is null) result.Add(automatic);
            else
            {
                var pair = previous.Copy();
                pair.Source = automatic.Source;
                pair.Donor = automatic.Donor;
                pair.Reason = automatic.Reason;
                result.Add(pair);
            }
        }
        return result;
    }

    private void InvalidateHybridFolderAssignments()
    {
        _hybridPairKey = _hybridDismissedKey = _hybridPulseFilesKey = null;
        _hybridFolderSnapshot = null;
        _hybridPairDraft = [];
        _hybridPairFiles = [];
    }

    private static string CaptureHybridFolderSnapshot(string source, string metadata)
    {
        // Read the directory on each selection. Include file identity hints so replacements
        // at the same path also invalidate the old assignment.
        return string.Join("\n", new[] { source, metadata }.SelectMany(HybridVideos)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
            .Select(path =>
            {
                var file = new FileInfo(path);
                return path.ToUpperInvariant() + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks;
            }));
    }
    private List<HybridPair> _hybridPairDraft = [];
    private List<HybridPairFile> _hybridPairFiles = [];
    private static bool IsHybridBatchInput(string path) => Directory.Exists(path) || IsHybridVideoFile(path);
    private bool HybridTwoFolders => HybridBatchMode &&
        IsHybridBatchInput(InputPath.Text.Trim()) && IsHybridBatchInput(HybridSource.Text.Trim());
    private string HybridFolderKey => InputPath.Text.Trim().ToUpperInvariant() + "|" + HybridSource.Text.Trim().ToUpperInvariant() + "|" + ProcessingSettings.DiscardSingleHdr10PlusPairs;
    private IEnumerable<HybridPair> HybridAssigned => HybridTwoFolders && _hybridPairKey == HybridFolderKey
        ? _hybridPairDraft : [];

    private async void OpenHybridPairingClick(object sender, RoutedEventArgs e) => await OpenHybridPairingAsync(true);

    private async Task OpenHybridPairingAsync(bool reopen = false)
    {
        if (!IsInitialized || _activeOperationCount > 0 || _currentModule != "Hybrid" || _hybridPairingKey is not null || HybridInputKindsConflict) return;
        if (!HybridTwoFolders) { await OpenHybridSinglePairAsync(); return; }
        string snapshot;
        try { snapshot = CaptureHybridFolderSnapshot(InputPath.Text.Trim(), HybridSource.Text.Trim()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            InvalidateHybridFolderAssignments();
            ToolMessageDialog.Show(this, ex.Message, T("Hybrid"), ToolMessageKind.Error);
            return;
        }
        if (_hybridFolderSnapshot != snapshot)
        {
            InvalidateHybridFolderAssignments();
            _hybridFolderSnapshot = snapshot;
        }
        string key = HybridFolderKey;
        if (!reopen && (_hybridPairKey == key || _hybridDismissedKey == key)) return;
        _hybridPairingKey = key;
        HideHybridBatchList();
        HybridPairButton.IsEnabled = false;
        try
        {
            await Task.Delay(250);
            if (!HybridTwoFolders || HybridFolderKey != key || _currentModule != "Hybrid") return;
            if (_hybridPairKey != key)
            {
                string[] paths = HybridVideos(InputPath.Text.Trim()).Concat(HybridVideos(HybridSource.Text.Trim()))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var files = new List<HybridPairFile>();
                var analyzer = new VideoAnalyzer(new ToolLocator(), new ProcessRunner(), "Hybrid", skipUnsupportedInputs: true);
                using var limit = new SemaphoreSlim(3);
                WorkflowStatus(1, T("Analyzing Video …"), true);
                var jobs = paths.Select(async path =>
                {
                    await limit.WaitAsync();
                    try
                    {
                        var (_, video) = await _videoSession.GetDetachedAsync(analyzer, path, CancellationToken.None);
                        return new HybridPairFile(path, video);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { return null; }
                    finally { limit.Release(); }
                });
                files.AddRange((await Task.WhenAll(jobs)).OfType<HybridPairFile>());
                ClearHybridPairingStatus();
                if (!HybridTwoFolders || HybridFolderKey != key || _currentModule != "Hybrid") return;
                if (File.Exists(InputPath.Text.Trim()) &&
                    files.FirstOrDefault(f => string.Equals(f.Path, InputPath.Text.Trim(), StringComparison.OrdinalIgnoreCase)) is { } sourceFile &&
                    IsHybridProfile5(sourceFile.Video))
                {
                    SetHybridProfile5SourceWarning();
                    _hybridDismissedKey = key;
                    return;
                }
                _hybridPulseFilesKey = key;
                _hybridPairFiles = files;
                UpdateHybridPairButtonPulse();
                _hybridPairDraft = RefreshHybridAssignments(files, key);
            }
            var window = new HybridPairingWindow(this, _hybridPairDraft, _hybridPairFiles, AnalyzeHybridPairAsync, CreateHybridPairs(_hybridPairFiles));
            if (await window.ShowForResultAsync() && HybridFolderKey == key)
            {
                _hybridPairDraft = window.Result.Select(p => p.Copy()).ToList();
                _hybridDismissedKey = null;
                _hybridPairKey = key;
                _hybridSessionAssignments[key] = _hybridPairDraft.Select(p => p.Copy()).ToList();
                RefreshHybridPairList();
                UpdateHybridOutput();
                ScheduleHybridAnalysis(true);
                ScheduleHybridAnalysis(false);
            }
            else { _hybridDismissedKey = key; RefreshHybridPairList(); }
        }
        catch (Exception ex)
        {
            _hybridDismissedKey = key;
            ToolMessageDialog.Show(this, ex.Message, T("Hybrid"), ToolMessageKind.Error);
        }
        finally
        {
            _hybridPairingKey = null;
            ClearHybridPairingStatus();
            UpdateHybridPairButtonPulse();
            if (HybridTwoFolders && HybridFolderKey != key && _currentModule == "Hybrid")
                _ = OpenHybridPairingAsync();
        }
    }

    private void ClearHybridPairingStatus()
    {
        if (_currentModule != "Hybrid" || _activeOperationCount != 0 ||
            _analysisGroups.Values.Any(group => group.Running)) return;
        RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
        RpuProgressBar.IsIndeterminate = false;
        RpuProgressBar.Value = 0;
        RpuProgressBar.Visibility = StatusProgressPanel.Visibility = Visibility.Collapsed;
        StatusProgressText.Text = RpuProgressText.Text = string.Empty;
        RpuProgressText.Visibility = Visibility.Collapsed;
        SetMediaInfoProgressBadge(T("● Ready"));
        QueueIdleBadge();
    }
    private async Task OpenHybridSinglePairAsync()
    {
        if (!HybridSingleSourceHdr || _hybridVideo is null) return;
        string key = HybridFolderKey;
        var source = new HybridPairFile(InputPath.Text.Trim(), _hybridVideo);
        HybridPairFile? donor = _hybridDonor is null ? null : new HybridPairFile(HybridSource.Text.Trim(), _hybridDonor);
        if (donor is { HasMetadata: false }) donor = null;
        var pair = new HybridPair(string.Empty, source, donor);
        _hybridPairingKey = key;
        HideHybridBatchList();
        UpdateHybridPairButtonPulse();
        try
        {
            var files = donor is null ? new[] { source } : new[] { source, donor };
            var window = new HybridPairingWindow(this, new[] { pair }, files, AnalyzeHybridPairAsync, new[] { pair });
            if (await window.ShowForResultAsync() && HybridFolderKey == key && window.Result.FirstOrDefault() is { } result)
            {
                if (result.EditedArea is { } area)
                {
                    HybridAreaEnabled.IsChecked = true;
                    HybridAreaMode.SelectedIndex = 2;
                    SetHybridDetectedManualArea(area);
                    _syncingL5 = true;
                    try
                    {
                        HybridLeft.Text = area.Left.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        HybridTop.Text = area.Top.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        HybridRight.Text = area.Right.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        HybridBottom.Text = area.Bottom.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                    finally { _syncingL5 = false; }
                    StoreL5FromFields();
                }
                if (result.SceneDelay is long delay && delay >= int.MinValue && delay <= int.MaxValue)
                {
                    HybridDelayEnabled.IsChecked = true;
                    HybridDelay.Text = delay.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    HybridSceneFix.IsChecked = true;
                }
                UpdateHybridAvailability();
            }
        }
        catch (Exception ex)
        {
            _hybridSingleShownKey = key;
            ToolMessageDialog.Show(this, ex.Message, T("Hybrid"), ToolMessageKind.Error);
        }
        finally { _hybridPairingKey = null; UpdateHybridPairButtonPulse(); }
    }

    private static (int Season, int Episode)? HybridEpisodeTag(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        var match = System.Text.RegularExpressions.Regex.Match(stem,
            @"(?<![A-Za-z0-9])S(?<season>\d{1,2})[\s._-]*E(?<episode>\d{1,3})(?![A-Za-z0-9])",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return match.Success ? (int.Parse(match.Groups["season"].Value), int.Parse(match.Groups["episode"].Value)) : null;
    }

    private static bool SameHybridEpisode(string source, string donor)
    {
        var a = HybridEpisodeTag(source);
        var b = HybridEpisodeTag(donor);
        return a == b;
    }

    private static string[] HybridNameTokens(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return System.Text.RegularExpressions.Regex.Split(name, @"[^a-z0-9]+")
            .Where(token => token.Length > 0 && token is not (
                "hdr" or "hdr10" or "hdr10plus" or "dv" or "dolby" or "vision" or "metadata" or
                "2160p" or "1080p" or "720p" or "uhd" or "bluray" or "bdrip" or "webdl" or
                "webrip" or "hevc" or "h265" or "x265" or "remux" or "hybrid"))
            .ToArray();
    }

    private static double HybridNameSimilarity(string[] source, string[] donor)
    {
        if (source.Length == 0 || donor.Length == 0) return 0;
        var a = source.ToHashSet(StringComparer.Ordinal);
        var b = donor.ToHashSet(StringComparer.Ordinal);
        int overlap = a.Intersect(b).Count();
        return overlap == 0 ? 0 : (double)overlap / a.Union(b).Count();
    }
    private static List<HybridPair> CreateHybridPairs(List<HybridPairFile> files)
    {
        var result = new List<HybridPair>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sources = files.Where(f => (f.Hdr || f.Video.HasDolbyVision) && !IsHybridProfile5(f.Video))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var source in sources)
        {
            if (used.Contains(source.Path)) continue;
            var candidates = files.Where(f => f.Path != source.Path && !used.Contains(f.Path) && f.HasMetadata &&
                SameHybridEpisode(source.Path, f.Path)).ToArray();
            string[] sourceTokens = HybridNameTokens(source.Path);
            var named = candidates.Select(file => (File: file, Score: HybridNameSimilarity(sourceTokens, HybridNameTokens(file.Path))))
                .Where(candidate => candidate.Score >= 0.60)
                .OrderByDescending(candidate => candidate.Score)
                .ThenByDescending(candidate => candidate.File.Video.HasDolbyVision)
                .ThenBy(candidate => Math.Abs(candidate.File.Video.DurationSeconds - source.Video.DurationSeconds))
                .ThenBy(candidate => candidate.File.Path, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            var donor = named.File;
            string reason = named.Score >= 1 ? T("Matching file name") : T("Similar file name");
            if (donor is null && HybridEpisodeTag(source.Path) is not null)
            {
                donor = candidates.Where(file => HybridEpisodeTag(file.Path) is not null)
                    .OrderByDescending(file => HybridNameSimilarity(sourceTokens, HybridNameTokens(file.Path)))
                    .ThenBy(file => Math.Abs(file.Video.DurationSeconds - source.Video.DurationSeconds))
                    .ThenByDescending(file => file.Video.HasDolbyVision)
                    .ThenBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (donor is not null) reason = T("Matching season and episode");
            }            if (donor is null && source.Video.DurationSeconds > 0)
            {
                donor = candidates.Where(f => f.Video.DurationSeconds > 0 && Math.Abs(f.Video.DurationSeconds - source.Video.DurationSeconds) <= 2)
                    .OrderBy(f => Math.Abs(f.Video.DurationSeconds - source.Video.DurationSeconds))
                    .ThenBy(f => Math.Abs(new FileInfo(f.Path).Length - new FileInfo(source.Path).Length)).FirstOrDefault();
                reason = T("Similar duration");
            }
            if (donor is null && !source.Hdr10Plus) continue;
            result.Add(new HybridPair(reason, source, donor));
            used.Add(source.Path);
            if (donor is not null) used.Add(donor.Path);
        }
        foreach (var file in files.Where(f => !ProcessingSettings.DiscardSingleHdr10PlusPairs && f.Hdr10Plus && !IsHybridProfile5(f.Video) && !used.Contains(f.Path)))
        {
            result.Add(new HybridPair(T("HDR10+ · Single file"), file));
            used.Add(file.Path);
        }
        return result.OrderByDescending(p => p.Donor is not null).ToList();
    }

    private async Task<string> AnalyzeHybridPairAsync(HybridPair pair, bool scenes, CancellationToken token, Action<double?, int?, int?> progress)
    {
        var tools = new ToolLocator();
        var runner = new ProcessRunner { ReportFfmpegProgress = true };
        var source = pair.Source;
        if (!scenes)
        {
            var analyzer = new VideoAnalyzer(tools, runner, "Hybrid");
            var area = await _videoSession.GetActiveAreaAsync(analyzer, source.Path, source.Video.DurationSeconds,
                pair.Donor?.Video.RpuActiveAreaValues ?? source.Video.RpuActiveAreaValues, token, status: message =>
                {
                    var parts = message.Split('|');
                    if (parts.Length >= 4 && parts[0] == "CROPDETECT" &&
                        (parts[1] is "DONE" or "COMPLETE") && int.TryParse(parts[2], out int done) &&
                        int.TryParse(parts[3], out int total) && total > 0) progress(100.0 * done / total, done, total);
                });
            token.ThrowIfCancellationRequested();
            progress(100, null, null);
            pair.MeasuredArea = area.Area;
            pair.EditedArea = area.Area;
            pair.AreaFailed = false;
            return FormatActiveAreaValue(area.Area);
        }
        if (BluRayPlaylists.IsBluRayInput(source.Path) || (pair.Donor is not null && BluRayPlaylists.IsBluRayInput(pair.Donor.Path)))
        {
            pair.SceneFailed = true;
            return T("Delay unavailable");
        }
        var rpuCarrier = pair.Donor?.Video.RpuInspection == RpuInspection.Read ? pair.Donor :
            source.Video.RpuInspection == RpuInspection.Read ? source : null;
        var hdrCarrier = SelectedDv == DvChoice.GenerateSource && source.Hdr10Plus ? source :
            pair.Donor?.Hdr10Plus == true ? pair.Donor : source.Hdr10Plus ? source : null;
        using var temp = TempArtifactRegistry.BeginOperation();
        IReadOnlyList<long>? cuts = null;
        if (rpuCarrier is null)
        {
            if (hdrCarrier is null) { pair.SceneFailed = true; return T("Delay unavailable"); }
            string json = Path.Combine(temp.DirectoryPath, "scenes.json");
            await new Hdr10PlusStreamExtractor(tools, runner).ExtractAsync(hdrCarrier.Path,
                hdrCarrier.Video.StreamLayout?.BaseLayerIndex, json, token);
            cuts = await Hdr10PlusSceneCuts.ReadAsync(json, token);
        }
        async Task ProvideRpu(string output, CancellationToken ct)
        {
            var layout = rpuCarrier!.Video.StreamLayout;
            await new RpuExtractor(tools, runner).ExtractFromContainerAsync(rpuCarrier.Path,
                layout?.IsDualLayer == true ? layout.EnhancementLayerIndex : layout?.BaseLayerIndex,
                output, cancellationToken: ct, singleVideo: rpuCarrier.Video.VideoCount == "1");
        }
        var resultCuts = await new SceneCutAnalyzer(tools, runner).AnalyzeAsync(source.Path, source.Video, token,
            progress: value => progress(value, null, null), provideRpu: cuts is null ? ProvideRpu : null, suppliedCuts: cuts,
            metadataSource: (rpuCarrier ?? hdrCarrier)?.Path);
        token.ThrowIfCancellationRequested();
        pair.SceneDelay = resultCuts.Delay;
        pair.ScannedDelay = resultCuts.Delay;
        pair.ScannedMatches = resultCuts.RpuCuts
            .Where(f => resultCuts.MatchedVideoFrames.TryGetValue(f, out var match) && match.HasValue)
            .Select(f => (f, resultCuts.MatchedVideoFrames[f]!.Value)).ToList();
        pair.EditedMatches = [.. pair.ScannedMatches];
        pair.SceneFailed = resultCuts.Delay is null;
        return resultCuts.Delay is long delay ? T("Delay: {0} frames", delay) : T("Delay unavailable");
    }
}

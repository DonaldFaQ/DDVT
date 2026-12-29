using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Settings;
using DDVT.Toolset.Core.Tools;
using Microsoft.Win32;
using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private CancellationTokenSource? _removalAnalysis, _removalExport;
    private HybridRunLog? _mkvBatchLog;
    private bool _mp4AudioUserOverride, _mp4AudioRememberedOverride, _updatingMp4Audio;
    private bool _mp4AudioForced, _mp4AudioBeforeForce;

    private void ReleaseForcedMp4Audio()
    {
        if (!_mp4AudioForced) return;
        _mp4AudioForced = false;
        ConvertAudio.IsEnabled = true;
        ConvertAudio.IsChecked = (_mp4AudioUserOverride || _mp4AudioRememberedOverride) && _mp4AudioBeforeForce;
    }

    private void UpdateAutomaticMp4Audio(bool incompatible)
    {
        if (!IsMKVtoMP4) return;
        _updatingMp4Audio = true;
        try
        {
            if (incompatible)
            {
                if (!_mp4AudioForced)
                {
                    _mp4AudioBeforeForce = ConvertAudio.IsChecked == true;
                    _mp4AudioForced = true;
                    if (!_mp4AudioUserOverride && !_mp4AudioRememberedOverride) Mp4Audio.SelectedIndex = 0;
                }
                ConvertAudio.IsChecked = true;
                ConvertAudio.IsEnabled = false;
                return;
            }
            ConvertAudio.IsEnabled = true;
            if (_mp4AudioForced)
            {
                ReleaseForcedMp4Audio();
            }
            else if (!_mp4AudioUserOverride && !_mp4AudioRememberedOverride) ConvertAudio.IsChecked = false;
        }
        finally { _updatingMp4Audio = false; }
    }

    private void CloseMkvBatchLog()
    {
        _mkvBatchLog?.Dispose();
        _mkvBatchLog = null;
    }

    private bool IsMKVtoMP4 => _currentModule == "MKVtoMP4";
    private bool SupportsInput(string path) => IsMKVtoMP4 ? Path.GetExtension(path).Equals(".mkv", StringComparison.OrdinalIgnoreCase) : RemoverSource.Supports(path);
    private static bool HasMatroskaHeader(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[4096];
        int length = stream.Read(header);
        var data = header[..length];
        if (!data.StartsWith(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 })) return false;
        int position = 4;
        static bool ReadVint(ReadOnlySpan<byte> bytes, ref int offset, bool id, out ulong value)
        {
            value = 0;
            if (offset >= bytes.Length || bytes[offset] == 0) return false;
            int size = 1;
            byte mask = 0x80;
            while ((bytes[offset] & mask) == 0) { size++; mask >>= 1; }
            if (size > (id ? 4 : 8) || offset + size > bytes.Length) return false;
            value = id ? bytes[offset] : (uint)(bytes[offset] & (mask - 1));
            offset++;
            for (int i = 1; i < size; i++) value = (value << 8) | bytes[offset++];
            return true;
        }
        if (!ReadVint(data, ref position, false, out ulong headerSize)) return false;
        int end = position + (int)Math.Min(headerSize, (ulong)(data.Length - position));
        while (position < end)
        {
            if (!ReadVint(data[..end], ref position, true, out ulong id) ||
                !ReadVint(data[..end], ref position, false, out ulong size) || size > (ulong)(end - position)) return false;
            if (id == 0x4282) return data.Slice(position, (int)size).SequenceEqual("matroska"u8);
            position += (int)size;
        }
        return false;
    }
    private string? Rejection(RemoverSource? source) => IsMKVtoMP4
        ? source == null || !source.CanConvertMp4 ? T("Select an MKV with a supported video track or a recognized Profile 7 layer pair.") : null
        : source == null ? T("Please select a supported input ({0}).", "HEVC · MKV / MP4 / HEVC / H265") : source.Rejection();

    private void ShowRemover(ModuleInfo module)
    {
        if (_currentModule == module.Key) return;
        _currentModule = module.Key;
        if (IsMKVtoMP4)
        {
            var saved = RememberPositions ? AppSettings.LoadModule("Positions")["Modules"]?["MKVtoMP4"] : null;
            _mp4AudioRememberedOverride = saved?[nameof(ConvertAudio)] is not null || saved?[nameof(Mp4Audio)] is not null;
        }
        SetPanels(ModulePanel);
        _beforeWorkflow = CaptureMediaInfoFooter();
        HighlightNavigation(_currentModule);
        ModuleTitle.Text = T(module.Title);
        ModuleDescription.Text = T(module.Description);
        InputHeading.Text = T("Input file or folder") + (IsMKVtoMP4 ? "   ·   MKV" : "   ·   MKV / MP4 / HEVC / H265");
        InputHelp.Visibility = ModuleNote.Visibility = ModuleStatusCard.Visibility = Visibility.Collapsed;
        MediaInfoPanel.Visibility = RpuEditorPanel.Visibility = Visibility.Collapsed;
        ClearButton.Content = T("Reset");
        RunButton.Content = IsMKVtoMP4 ? T("MKV to MP4") : T("Remove metadata");
        RemovalOptions.Visibility = IsMKVtoMP4 ? Visibility.Collapsed : Visibility.Visible;
        Mp4Options.Visibility = IsMKVtoMP4 ? Visibility.Visible : Visibility.Collapsed;
        ConvertAudio.Content = Mp4Audio.ToolTip = T("Convert audio");
        ConvertAudio.ToolTip = OptionTooltips.Text("ConvertAudio");
        FakeProfile.Content = T("Fake Profile 5");
        FakeProfile.ToolTip = OptionTooltips.Text("FakeProfile");
        Profile7TrackLayout.Content = T("Save video in Dual Layer mode");
        Profile7TrackLayout.ToolTip = T("When enabled, save the Dolby Vision base and enhancement layers in separate video tracks. When disabled, save both layers in one video track.");
        BrowseRemoverFolder.Visibility = RunButton.Visibility = ClearButton.Visibility = Visibility.Visible;
        InputPath.IsEnabled = BrowseButton.IsEnabled = ClearButton.IsEnabled = true;
        RemoveHdr.ToolTip = OptionTooltips.Text("RemoveHdr");
        RemoveDv.ToolTip = OptionTooltips.Text("RemoveDv");
        if (IsMKVtoMP4) ConfigureWorkflowFooter();
        else ConfigureWorkflowFooter();
        AfterModuleSwitch(() => { _ = PrepareRemovalAsync(); });
    }

    private void WorkflowBusy(bool busy)
    {
        SetOperationRunning(busy);
        Navigation.IsEnabled = RemovalPanel.IsEnabled = BrowseRemoverFolder.IsEnabled =
            InputPath.IsEnabled = BrowseButton.IsEnabled = ClearButton.IsEnabled = !busy;
        RunButton.IsEnabled = !busy && CanRemove;
    }

    private VideoAnalysisResult? _removalVideoForSpace;
    private RemoverSource? _removalSource;
    private string[] _removalFiles = [];
    private string _removalFolder = "";
    private bool _batchRemoval;
    private int _removalFolderFileCount;
    private string? _removalSummaryText;
    private string? _removalOptionsSource;
    private Removal Selection => new((_batchRemoval || _removalSource?.Hdr == true) && RemoveHdr.IsChecked == true,
        (_batchRemoval || _removalSource?.Dv == true) && RemoveDv.IsChecked == true);
    private bool CanRemove => (_batchRemoval ? _removalSelected.Count > 0 : _removalFiles.Length > 0) && (IsMKVtoMP4 || Selection.Any) && (_batchRemoval || _removalSource != null)
        && (!IsMKVtoMP4 || (_batchRemoval
            ? _removalSelected.All(file => _removalBatchSources.TryGetValue(file, out var source) && Mp4VideoSupport.CanCopy(source.Video))
            : _removalSource != null && Mp4VideoSupport.CanCopy(_removalSource.Video)));

    private void BrowseRemoverFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_sourceChangesLocked) return;
        if (!_batchRemoval && IsMKVtoMP4 && _removalSource is { } source)
        {
            string? path = ShowOutputSaveDialog(".mp4", T("Output file"), T("MP4") + "|*.mp4", ".mp4");
            if (path != null && Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
                RemovalFolder.Text = path;
            return;
        }
        var dialog = new OpenFolderDialog { Title = T("Select input folder") };
        if (dialog.ShowDialog(this) != true) return;
        if (InputPath.Text == dialog.FolderName) _ = PrepareRemovalAsync();
        else InputPath.Text = dialog.FolderName;
    }

    private void RemovalDestination_Click(object sender, RoutedEventArgs e)
    {
        if (!_removalFiles.Any()) return;
        if (!_batchRemoval && IsMKVtoMP4 && _removalSource is { } source)
        {
            string? path = ShowOutputSaveDialog(".mp4", T("Output file"), T("MP4") + "|*.mp4", ".mp4");
            if (path != null && Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
                RemovalFolder.Text = path;
            return;
        }
        var dialog = new OpenFolderDialog { Title = T("Select output folder"), InitialDirectory = OutputFolderPreference.GetDialogDirectory(_removalFolder, _removalFiles[0]) };
        if (dialog.ShowDialog(this) != true) return;
        _removalFolder = dialog.FolderName;
        if (!OutputFolderPreference.RememberSelectedDirectory(_removalFolder, _removalFiles[0]))
            ToolMessageDialog.ShowFolderSaveWarning(this);
        PreviewRemoval();
    }

    private void RemovalOption_Click(object sender, RoutedEventArgs e) => PreviewRemoval();

    private void RemovalNotice(string message, bool output = false, bool status = false)
    {
        if (status)
        {
            ShowSessionLogHeaderWarning(message);
            return;
        }
        if (message.Length == 0)
        {
            SetInputWarning(SourceInputWarning, null);
            SetInputWarning(RemovalOutputWarning, null);
            MkvToMp4InfoText.Text = string.Empty;
            MkvToMp4InfoText.Visibility = Visibility.Collapsed;
            ShowSessionLogHeaderWarning("");
            return;
        }
        SetInputWarning(output ? RemovalOutputWarning : SourceInputWarning, message);
    }

    private void PreviewRemoval()
    {
        if (_currentModule is not ("Remover" or "MKVtoMP4")) return;
        FakeProfileOptions.Visibility = IsMKVtoMP4 && (_batchRemoval || _removalSource?.CanFakeProfile == true)
            ? Visibility.Visible : Visibility.Collapsed;
        Profile7TrackOptions.Visibility = IsMKVtoMP4 && (_batchRemoval || _removalSource?.IsProfile7 == true)
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateRemovalFormatSwitches();
        if (_batchRemoval) RenderRemovalBatchSummary();
        RemovalDestinationLabel.Text = _batchRemoval ? T("Output folder") : T("Output file");
        if (string.IsNullOrWhiteSpace(RemovalFolder.Text) || _batchRemoval)
            RemovalFolder.Text = IsMKVtoMP4 && !_batchRemoval && _removalFiles.Length > 0 ? Path.Combine(_removalFolder, Path.ChangeExtension(Path.GetFileName(_removalFiles[0]), ".mp4")) : _removalFolder;
        RemovalFolder.ToolTip = _removalFolder;
        RemovalCounts.Visibility = Visibility.Collapsed;
        if (IsMKVtoMP4)
        {
            RenderMp4OutputPreview();
            RemovalNotice("");
            SetSourceInfoMessage(MkvToMp4InfoText, T("Text subtitles are converted. Image subtitles and chapters are omitted."));
            MkvToMp4InfoText.Visibility = Visibility.Visible;
            UpdateMkvToMp4SourceFrame();
            RunButton.IsEnabled = CanRemove;
            WorkflowStatus(-1, CanRemove ? T("● Ready") : T("Check input or output"));
            UpdateMp4AudioWarning();
            return;
        }
        RemovalPreview.Inlines.Clear();
        if (CanRemove && _removalSource is { } source)
            RenderRemovalOutput(source, source.OutputName(Selection));
        else if (_batchRemoval && !IsMKVtoMP4)
        {
            var names = _removalFiles.Where(_removalSelected.Contains)
                .Where(_removalBatchSources.ContainsKey)
                .Select(file => _removalBatchSources[file])
                .Where(source => source.Rejection() is null && source.Effective(Selection).Any)
                .Select(source => source.OutputName(source.Effective(Selection))).ToArray();
            RemovalPreview.Text = T("{0} output files", names.Length) +
                (names.Length == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, names));
        }
        RemovalNotice("");
        if (!CanRemove)
            RemovalNotice(T("Select at least one type of metadata to remove."));
        RunButton.IsEnabled = CanRemove;
        WorkflowStatus(_batchRemoval ? -1 : 1, CanRemove ? T("Ready to remove metadata") : T("Select metadata"));
    }

    private void UpdateMp4AudioWarning()
    {
        bool incompatible = IsMKVtoMP4 && (_batchRemoval
            ? _removalSelected.Any(file => _removalBatchSources.TryGetValue(file, out var source) && source.Video.AudioTracks.Any(t => !Mp4AudioSupport.CanCopy(t)))
            : _removalSource?.Video.AudioTracks.Any(t => !Mp4AudioSupport.CanCopy(t)) == true);
        UpdateAutomaticMp4Audio(incompatible);
        Mp4SingleAudioBadges.Visibility = incompatible && !_batchRemoval ? Visibility.Visible : Visibility.Collapsed;
        SetSourceInfoMessage(Mp4SingleAudioMessage, T("Audio conversion required"));
        Mp4AudioWarningBadge.Visibility = incompatible ? Visibility.Visible : Visibility.Collapsed;
        if (!incompatible) return;
        string message = T("Selected files contain audio codecs unsupported by MP4. Audio conversion to a compatible codec is recommended.");
        Mp4AudioWarningText.Inlines.Clear();
        Mp4AudioWarningText.Inlines.Add(new System.Windows.Documents.InlineUIContainer(
            InfoVectorBadge.WarningIcon(DdvtPalette.Get("WarningText")))
        { BaselineAlignment = System.Windows.BaselineAlignment.Center });
        Mp4AudioWarningText.Inlines.Add(new System.Windows.Documents.Run(" " + message));
        Mp4AudioWarningText.Visibility = Visibility.Visible;
        Mp4AudioWarningBadge.ToolTip = message;
    }

    private void UpdateRemovalSelectionCountBadge()
    {
        if (RemovalSelectionCountBadge is null) return;
        bool visible = _batchRemoval && _currentModule is ("Remover" or "MKVtoMP4");
        bool statusVisible = visible && _removalExport is null;
        MkvSelectionStatusBadge.Visibility = statusVisible ? Visibility.Visible : Visibility.Collapsed;
        if (statusVisible)
        {
            if (MkvSelectionStatusRow.Children.Count == 1)
            {
                var icon = InfoVectorBadge.InfoIcon((System.Windows.Media.Brush)FindResource("SuccessText"));
                icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "SuccessText");
                MkvSelectionStatusRow.Children.Insert(0, icon);
            }
            MkvSelectionStatusText.Text = T("Selected {0} / {1}", _removalSelected.Count, _removalFiles.Length);
        }
        RemovalSelectionCountBadge.Visibility = Visibility.Collapsed;
        RemovalSelectionCountBadge.Inlines.Clear();
    }
    private void RenderRemovalBatchSummary()
    {
        UpdateRemovalSelectionCountBadge();
        string summary = T("{0} files in folder   ·   {1} supported video files", IsMKVtoMP4 ? _removalFolderFileCount : _removalFiles.Length, _removalFiles.Length);
        if (_removalSummaryText != summary || RemovalSummary.Inlines.Count == 0)
        {
            _removalSummaryText = summary;
            RemovalSummary.Inlines.Clear();
            DetectedValueBadges.Add(RemovalSummary.Inlines,
                summary, DetectedValueBadges.Green);
        }
        RemovalSummary.Visibility = Visibility.Visible;
        UpdateMkvToMp4SourceFrame();
    }

    private void RefreshRemovalLanguage()
    {
        UpdateMp4AudioWarning();
        if (_batchRemoval)
        {
            RenderRemovalBatchSummary();
            if (_removalBatchList?.Child is System.Windows.Controls.StackPanel panel &&
                panel.Children.Count > 0 && panel.Children[0] is System.Windows.Controls.CheckBox all)
                all.Content = T("Select all");
            void RefreshAudioBadges(DependencyObject node)
            {
                if (node is System.Windows.Controls.Border frame &&
                    frame.Child is System.Windows.Controls.StackPanel { Tag: ValueTuple<bool, string> badge })
                {
                    string prefix = !badge.Item1 && string.IsNullOrEmpty(badge.Item2) ? T("Unsupported audio codec") :
                        T(badge.Item1 ? "Unsupported video format: {0}" : "Unsupported audio codec: {0}", "__CODEC__").Replace("__CODEC__", "").TrimEnd() + " ";
                    var label = InfoVectorBadge.WarningLabel(prefix, badge.Item2,
                        new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 213, 79)));
                    label.Tag = badge;
                    frame.Child = label;
                }
                foreach (object child in LogicalTreeHelper.GetChildren(node))
                    if (child is DependencyObject dependency) RefreshAudioBadges(dependency);
            }
            if (_removalBatchList != null) RefreshAudioBadges(_removalBatchList);
        }
        else if (_removalSource is { } source) RenderRemovalInput(source);
        RemovalDestinationLabel.Text = _batchRemoval ? T("Output folder") : T("Output file");
        if (IsMKVtoMP4 && (_batchRemoval || _removalSource != null)) RenderMp4OutputPreview();
    }

    private void RenderRemovalOutput(RemoverSource source, string filename)
    {
        RemovalPreview.Text = filename;
    }

    private void RemovalFolder_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (IsInitialized && IsMKVtoMP4 && RemovalPreview != null) RenderMp4OutputPreview();
    }

    private void RenderMp4OutputPreview()
    {
        if (!_batchRemoval)
        {
            RemovalPreview.Text = _removalFiles.Length == 0 ? "" : Path.GetFileName(RemovalFolder.Text.Trim().Trim('"'));
            return;
        }
        var names = _removalFiles.Where(_removalSelected.Contains)
            .Where(file => _removalBatchSources.TryGetValue(file, out var source) && Mp4VideoSupport.CanCopy(source.Video))
            .Select(file => Path.ChangeExtension(Path.GetFileName(file), ".mp4")).ToArray();
        RemovalPreview.Text = T("{0} output files", names.Length) +
            (names.Length == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, names));
    }

    private void RenderRemovalInput(RemoverSource source)
    {
        RemovalSummary.Inlines.Clear();
        var video = source.Video;
        DetectedValueBadges.Add(RemovalSummary.Inlines, video.Resolution, DetectedValueBadges.Green);
        if (!IsMKVtoMP4 || Mp4VideoSupport.CanCopy(video))
            DetectedValueBadges.Add(RemovalSummary.Inlines, source.Dual ? "HEVC" :
                IsMKVtoMP4 ? VideoAnalyzer.GetVideoCodecName(video.Codec) : video.Codec, DetectedValueBadges.Green);
        void AddLayerFrames()
        {
            foreach (string badge in DemuxPanel.LayerFrameBadges(video))
                DetectedValueBadges.Add(RemovalSummary.Inlines, badge, DetectedValueBadges.Green);
        }
        if (IsMKVtoMP4)
        {
            if (!Mp4VideoSupport.CanCopy(video))
                DetectedValueBadges.AddUnsupportedVideo(RemovalSummary.Inlines, Mp4VideoSupport.Name(video));
            if (video.FrameRate is not ("" or "N/A"))
                DetectedValueBadges.Add(RemovalSummary.Inlines, video.FrameRate, DetectedValueBadges.Green);
            AddLayerFrames();
            RemovalSummary.Visibility = RemovalSummary.Inlines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateMkvToMp4SourceFrame();
            return;
        }
        foreach (string format in source.Format(default).Split(" + "))
            DetectedValueBadges.Add(RemovalSummary.Inlines, format,
                DetectedValueBadges.Green);
        if (video.FrameRate is not ("" or "N/A"))
            DetectedValueBadges.Add(RemovalSummary.Inlines, video.FrameRate, DetectedValueBadges.Green);
        AddLayerFrames();
        RemovalSummary.Visibility = RemovalSummary.Inlines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateMkvToMp4SourceFrame();
    }
    private async Task<RemoverSource> AnalyzeRemovalAsync(string path, CancellationToken token)
    {
        var tools = new ToolLocator();
        var missing = tools.FindMissing(["ffmpeg.exe", "dovi_tool.exe", "ffprobe.exe"]);
        if (missing.Count > 0) throw new DemuxException(DemuxError.Tool, string.Join(", ", missing));
        if (_removalExport != null && !_batchRemoval) WorkflowStatus(0, T("Analyzing Video …"), true);
        var runner = new ProcessRunner();
        using var progress = new DemuxProgress(runner, update => { if (!_batchRemoval || _removalExport is null) ShowDemuxProgress(update); });
        var (identity, video) = await _videoSession.GetDetachedAsync(new VideoAnalyzer(tools, runner, _currentModule), path, token,
            analysisStatus: status =>
            {
                if (_removalExport != null && !_batchRemoval && status.EndsWith("|START")) WorkflowStatus(0, T("Checking RPU …"), true);
            });
        token.ThrowIfCancellationRequested();
        return new RemoverSource(identity, video);
    }

    private async Task PrepareRemovalAsync()
    {
        if (_removalExport != null) return;
        if (MkvNoFilesInfoText is not null) MkvNoFilesInfoText.Visibility = Visibility.Collapsed;
        CloseMkvBatchLog();
        _removalVideoForSpace = null;
        _removalAnalysis = null;
        _removalSource = null;
        _removalFiles = [];
        _removalBatchSources.Clear();
        FakeProfileOptions.Visibility = Visibility.Collapsed;
        Profile7TrackOptions.Visibility = Visibility.Collapsed;
        RemovalSummary.Inlines.Clear();
        RemovalSummary.Visibility = Visibility.Collapsed;
        RemovalSummaryPanel.Visibility = Visibility.Collapsed;
        RunButton.IsEnabled = false;
        ClearRemovalBatchSelection();
        RemovalPanel.Visibility = Visibility.Collapsed;
        RemovalFolder.Clear();
        RemovalNotice("");
        BrowseButton.Content = T("File …");
        BrowseRemoverFolder.Content = T("Folder …");
        RemoveHdr.Content = T("Remove HDR10+");
        RemoveDv.Content = T("Remove Dolby Vision");
        RemovalDestination.Content = T("Browse…");
        string path = InputPath.Text.Trim().Trim('"');
        _batchRemoval = Directory.Exists(path);
        WorkflowStatus(-1, string.IsNullOrEmpty(path) ? T("Choose or drop a file or folder") : T("Check the file path"));
        if (!_batchRemoval && !File.Exists(path)) { _removalOptionsSource = null; return; }
        using var cancellation = _removalAnalysis = new CancellationTokenSource();
        string module = _currentModule;
        bool Current() => _removalAnalysis == cancellation && _currentModule == module && !cancellation.IsCancellationRequested && InputPath.Text.Trim().Trim('"') == path;
        var token = cancellation.Token;
        try
        {
            if (_batchRemoval)
            {
                WorkflowStatus(0, T("Reading folder …"), true);
                var snapshot = await Task.Run(() =>
                {
                    var files = new List<string>();
                    foreach (var file in Directory.EnumerateFiles(Path.GetFullPath(path)))
                    {
                        token.ThrowIfCancellationRequested();
                        files.Add(file);
                    }
                    return files.Order(StringComparer.OrdinalIgnoreCase).ToArray();
                }, token);
                token.ThrowIfCancellationRequested();
                if (!Current()) return;
                _removalFolderFileCount = snapshot.Length;
                {
                    var matches = new System.Collections.Concurrent.ConcurrentDictionary<string, RemoverSource>(StringComparer.OrdinalIgnoreCase);
                    var unsupportedVideo = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    await Parallel.ForEachAsync(snapshot.Where(SupportsInput), new ParallelOptions
                    {
                        CancellationToken = token,
                        MaxDegreeOfParallelism = DDVT.Toolset.Core.Settings.ProcessingSettings.AutomaticAnalysisParallelism
                    }, async (file, ct) =>
                    {
                        try
                        {
                            if (module == "MKVtoMP4" && !HasMatroskaHeader(file)) return;
                            var source = await AnalyzeRemovalAsync(file, ct);
                            if (module == "MKVtoMP4" && !Mp4VideoSupport.CanCopy(source.Video))
                            {
                                unsupportedVideo[file] = Mp4VideoSupport.Name(source.Video);
                                return;
                            }
                            if (module == "MKVtoMP4" ? source.CanConvertMp4 : !source.IsDolbyVisionProfile5 && (source.Hdr || source.Dv)) matches[file] = source;
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                    });
                    if (!Current()) return;
                    _removalFormats.Clear();
                    foreach (var entry in matches)
                    {
                        _removalFormats[entry.Key] = (entry.Value.Hdr, entry.Value.Dv);
                        _removalBatchSources[entry.Key] = entry.Value;
                    }
                    _removalFiles = snapshot.Where(file => matches.ContainsKey(file)).ToArray();
                    if (module == "MKVtoMP4")
                    {
                        _mkvBatchLog = new HybridRunLog(path, _removalFiles.Length, "MKVtoMP4");
                        foreach (var entry in unsupportedVideo.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
                            _mkvBatchLog.Diagnostic("Skipped", $"{entry.Key} — Unsupported video format: {entry.Value}");
                    }
                }
                int candidates = _removalFiles.Length;
                if (candidates == 0)
                {
                    if (IsMKVtoMP4)
                    {
                        ShowIdleInputHint();
                        if (MkvNoFilesInfoText is not null)
                            SetSourceInfoMessage(MkvNoFilesInfoText, T("No files to convert were found."));
                        UpdateMkvToMp4SourceFrame();
                    }
                    else
                    {
                        RemovalNotice(T("No HDR10+ or Dolby Vision metadata found."));
                        WorkflowStatus(0, T("Check input or output"), error: true);
                    }
                    return;
                }

            }
            else
            {
                var source = SupportsInput(path) && (!IsMKVtoMP4 || HasMatroskaHeader(path)) ? await AnalyzeRemovalAsync(path, token) : null;
                if (!Current()) return;
                string? reason = Rejection(source);
                if (reason != null || source == null)
                {
                    RemovalNotice(reason!);
                    if (IsMKVtoMP4) ShowIdleInputHint();
                    else WorkflowStatus(0, T("Check input or output"), error: true);
                    return;
                }
                _removalVideoForSpace = source.Video;
                _removalSource = source;
                _removalFiles = [source.File.FullPath];
                var v = _removalVideoForSpace = source.Video;
                var parts = new List<string> { v.Resolution, source.Dual ? "HEVC" : v.Codec, source.Format(default) };
                if (v.FrameRate is not ("" or "N/A")) parts.Add(v.FrameRate);
                if (v.FrameCount is not ("" or "N/A")) parts.Add(v.FrameCount + " " + T("Frames"));
                RenderRemovalInput(source);
            }
            _removalFolder = OutputFolderPreference.GetInitialDirectory(_removalFiles[0]);
            FakeProfile.IsEnabled = _batchRemoval || _removalSource!.CanFakeProfile;
            RemoveHdr.IsEnabled = _batchRemoval || _removalSource!.Hdr;
            RemoveDv.IsEnabled = _batchRemoval || _removalSource!.Dv;
            if (!string.Equals(_removalOptionsSource, path, StringComparison.OrdinalIgnoreCase))
            {
                RemoveHdr.IsChecked = RememberedToggle(nameof(RemoveHdr), true);
                RemoveDv.IsChecked = RememberedToggle(nameof(RemoveDv), true);
                _removalOptionsSource = path;
            }
            RemovalDestination.IsEnabled = _batchRemoval || IsMKVtoMP4;
            ShowRemovalBatchSelection(_batchRemoval ? _removalFiles : []);
            RemovalPanel.Visibility = Visibility.Visible;
            PreviewRemoval();
        }
        catch (Exception ex)
        {
            if (Current())
            {
                if (!_batchRemoval) HandleSourceVideoAnalysisFailure(path);
                else RemovalFailure(ex, 0);
            }
        }
        finally
        {
            if (_removalAnalysis == cancellation) _removalAnalysis = null;
        }
    }

    private async Task RunRemovalAsync()
    {
        if (!CanRemove || _removalExport != null) return;
        string? selected = null; bool approved = false;
        if (IsMKVtoMP4 && !_batchRemoval)
        {
            selected = Path.GetFullPath(RemovalFolder.Text.Trim().Trim('"'));
            if (!selected.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(Path.GetDirectoryName(selected))) { RemovalNotice(T("Check the file path"), output: true); return; }
            _removalFolder = Path.GetDirectoryName(selected)!;
        }
        else if (_batchRemoval)
        {
            string folder = RemovalFolder.Text.Trim().Trim('"');
            if (!Directory.Exists(folder)) { RemovalNotice(T("Check the file path"), output: true); return; }
            _removalFolder = Path.GetFullPath(folder);
        }
        else if (_removalSource is { } single)
        {
            string ext = IsMKVtoMP4 ? ".mp4" : Path.GetExtension(single.OutputName(Selection));
            selected = ShowOutputSaveDialog(IsMKVtoMP4 ? ext : Selection.Suffix + ext, T("Output file"), T("Source video files") + "|*" + ext, ext, allow => approved = allow);
            if (selected == null) return;
            if (!Path.GetExtension(selected).Equals(ext, StringComparison.OrdinalIgnoreCase))
            {
                RemovalNotice(T("Keep the original output extension {0}.", ext), output: true);
                return;
            }
            _removalFolder = Path.GetDirectoryName(selected)!;
            RemovalDestinationLabel.Text = _batchRemoval ? T("Output folder") : T("Output file");
        if (string.IsNullOrWhiteSpace(RemovalFolder.Text) || _batchRemoval)
            RemovalFolder.Text = IsMKVtoMP4 && !_batchRemoval && _removalFiles.Length > 0 ? Path.Combine(_removalFolder, Path.ChangeExtension(Path.GetFileName(_removalFiles[0]), ".mp4")) : _removalFolder;
            RenderRemovalOutput(single, Path.GetFileName(selected));
        }
        var requested = Selection;
        HashSet<string>? approvedBatch = null;
        if (_batchRemoval)
        {
            var files = _removalFiles.Where(_removalSelected.Contains).ToArray();
            var outputs = IsMKVtoMP4
                ? files.Select(file => Path.Combine(_removalFolder, Path.ChangeExtension(Path.GetFileName(file), ".mp4"))).ToArray()
                : files.Where(_removalBatchSources.ContainsKey).Select(file => _removalBatchSources[file])
                    .Where(source => source.Rejection() is null && source.Effective(requested).Any)
                    .Select(source => Path.Combine(_removalFolder, source.OutputName(source.Effective(requested)))).ToArray();
            if (outputs.Distinct(StringComparer.OrdinalIgnoreCase).Count() != outputs.Length)
            {
                ToolMessageDialog.Show(this, T("Output file names must be unique."), T("Remover"), ToolMessageKind.Warning);
                return;
            }
            // Each file receives its own space check with its actual video analysis below.
            approvedBatch = ConfirmOutputFilesCore(outputs, files, checkSpace: false);
            if (approvedBatch is null) return;
        }
        using var operation = BeginCancelableOperation();
        using var cancellation = _removalExport = CancellationTokenSource.CreateLinkedTokenSource(operation.Token);
        var token = cancellation.Token;
        int stage = 0, saved = 0, skipped = 0, errors = 0;
        string Counts() => T("{0}/{1} processed   ·   {2} saved   ·   {3} skipped   ·   {4} errors",
            saved + skipped + errors, _removalFiles.Length, saved, skipped, errors);
        MkvSelectionStatusBadge.Visibility = Visibility.Collapsed;
        WorkflowBusy(true);
        RemovalNotice("");
        RemovalCounts.Visibility = Visibility.Collapsed;
        if (_batchRemoval)
        {
            _removalFinished.Clear();
            foreach (var file in _removalSelected)
                if (_removalStates.TryGetValue(file, out var badge))
                {
                    badge.Text.Text = T("Waiting");
                    ColorBatchBadge(badge.Frame, badge.Text, "waiting");
                }
            WorkflowStatus(2, T("Processing …"), true);
        }
        try
        {
            using var batchReport = _batchRemoval ? (IsMKVtoMP4 ? _mkvBatchLog ?? new HybridRunLog(InputPath.Text.Trim(), _removalSelected.Count, "MKVtoMP4") : new HybridRunLog(InputPath.Text.Trim(), _removalSelected.Count, "REMOVER")) : null;
            if (IsMKVtoMP4) _mkvBatchLog = null;
            using var batchRoute = batchReport is null ? null : AnalysisDebugLog.RedirectTo(batchReport.Diagnostic);
            var log = new AnalysisDebugLog(InputPath.Text, _currentModule, _batchRemoval ? "Folder" : "File");
            log.Write("Requested", IsMKVtoMP4 ? _removalFolder : $"{requested}\n{_removalFolder}");
            using var batchGate = new SemaphoreSlim(_batchRemoval ? DDVT.Toolset.Core.Settings.ProcessingSettings.BatchParallelism : 1);
            async Task ProcessFile(string file)
            {
                await batchGate.WaitAsync(token);
                using var fileReport = batchReport?.CreatePair(Array.FindIndex(_removalSelected.ToArray(), f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase)) + 1);
                using var fileRoute = fileReport is null ? null : AnalysisDebugLog.RedirectTo(fileReport.Diagnostic);
                fileReport?.BeginFile(file);
                try
                {
                    var runner = new ProcessRunner { CaptureFileToolProgress = true };
                    if (!_batchRemoval) TrackOperationBadge(runner, token);
                    else TrackProcessStages(runner, token, file, operation.Module);
                    var workflow = new RemoverWorkflow(new ToolLocator(), runner);
                    int fileStage = 0;
                token.ThrowIfCancellationRequested();
                SetRemovalFileStatus(file, T("Processing …"), "running");
                if (_removalBars.TryGetValue(file, out var activeBar))
                {
                    activeBar.Value = 0;
                    activeBar.IsIndeterminate = true;
                    activeBar.Visibility = Visibility.Visible;
                }
                RemovalCounts.Text = Counts();
                try
                {
                    if (!SupportsInput(file))
                    {
                        log.Write("Skipped", file + " (extension)");
                        fileReport?.Diagnostic("Skipped", file + " — Unsupported file extension.");
                        SetRemovalStatusReason(file, T("Please select a supported input ({0}).", "HEVC · MKV / MP4 / HEVC / H265"));
                        SetRemovalFileStatus(file, T("Skipped"), "skipped");
                        Interlocked.Increment(ref skipped);
                        return;
                    }
                    var source = _removalSource ?? (_removalBatchSources.TryGetValue(file, out var validated) ? validated : await AnalyzeRemovalAsync(file, token));
                    if (!_batchRemoval) _removalVideoForSpace = source.Video;
                    var action = source.Effective(requested);
                    if (!IsMKVtoMP4)
                    {
                        if (requested.Dv && !source.Dv)
                            log.Write("Skipped step", file + " · Dolby Vision removal requested, but no matching metadata was detected.");
                        if (requested.Hdr && !source.Hdr)
                            log.Write("Skipped step", file + " · HDR10+ removal requested, but no matching metadata was detected.");
                    }
                    if (!IsMKVtoMP4 && source.Dual && requested.Dv && source.Dv && source.Video.RpuProfile == "7")
                        log.Write("Profile 7", file + " · Enhancement Layer will be removed completely.");
                    string? reason = Rejection(source);
                    if (reason != null || (!IsMKVtoMP4 && !action.Any))
                    {
                        log.Write("Skipped", file + " · " + (reason ?? "No matching metadata."));
                        fileReport?.Diagnostic("Skipped", file + " — " + (reason ?? "No matching metadata for the selected options."));
                        SetRemovalStatusReason(file, reason ?? T("No HDR10+ or Dolby Vision metadata found."));
                        SetRemovalFileStatus(file, T("Skipped"), "skipped");
                        Interlocked.Increment(ref skipped);
                        return;
                    }
                    string name = IsMKVtoMP4 ? Path.ChangeExtension(Path.GetFileName(file), ".mp4") : source.OutputName(action);
                    
                    string path = selected ?? Path.Combine(_removalFolder, name);
                    if (IsMKVtoMP4 && !_batchRemoval)
                    {
                        var confirmed = ConfirmOutputFiles([path], file);
                        if (confirmed is null) { Interlocked.Increment(ref skipped); return; }
                        approved = confirmed.Contains(path);
                    }
                    fileReport?.Diagnostic("Output", path);
                    bool allowOverwrite = _batchRemoval ? approvedBatch?.Contains(Path.GetFullPath(path)) == true : approved;
                    if (_batchRemoval && File.Exists(path) && !allowOverwrite)
                    {
                        Interlocked.Increment(ref skipped);
                        SetRemovalFileStatus(file, T("Skipped"), "skipped");
                        SetRemovalStatusReason(file, T("The output already exists.\n{0}\n\nPlease select another output folder.", path));
                        fileReport?.Diagnostic("Skipped", file + " — Output already exists: " + path);
                        return;
                    }
                    if (_batchRemoval && !CheckOperationSpaceForVideo([path], source.Video, file))
                    {
                        Interlocked.Increment(ref skipped);
                        SetRemovalFileStatus(file, T("Skipped"), "skipped");
                        SetRemovalStatusReason(file, T("Insufficient disk space"));
                        fileReport?.Diagnostic("Skipped", file + " — Disk space check failed. Output: " + path);
                        return;
                    }
                    string target = await workflow.RunAsync(source, requested, path, allowOverwrite, step =>
                    {
                        fileStage = step switch { RemoverStep.Demux => 0, RemoverStep.Filter or RemoverStep.Prepare => 1, _ => 2 };
                        if (operation.Module == "Remover")
                        {
                            if (_batchRemoval) SetBatchProcessPhase(operation.Module, file, fileStage);
                            else if (_currentModule == operation.Module) ShowProcessStages(operation.Module, fileStage);
                        }
                        if (!_batchRemoval) stage = fileStage;
                        string message = step switch
                        {
                            RemoverStep.Demux => T("Extracting video …"),
                            RemoverStep.Prepare => T("Processing video …"),
                            RemoverStep.Mux => T("Muxing output …"),
                            RemoverStep.Check => T("Checking outputs …"),
                            _ when action.Hdr && action.Dv => T("Removing HDR10+ and Dolby Vision …"),
                            _ when action.Dv => T("Removing Dolby Vision …"),
                            _ => T("Removing HDR10+ …")
                        };
                        SetRemovalFileStatus(file, message);
                        if (!_batchRemoval) WorkflowStatus(fileStage, message, true);
                    }, update =>
                    {
                        if (!_batchRemoval) ShowDemuxProgress(update);
                        Dispatcher.InvokeAsync(() =>
                        {
                            if (update.ContainerWriting is bool writing)
                            {
                                string message = writing ? T("Muxing output …") : T("Processing video …");
                                SetRemovalFileStatus(file, message);
                                if (operation.Module == "Remover")
                                {
                                    if (_batchRemoval) SetBatchProcessPhase(operation.Module, file, writing ? 2 : 1);
                                    else if (_currentModule == operation.Module) ShowProcessStages(operation.Module, writing ? 2 : 1);
                                }
                                if (!_batchRemoval) WorkflowStatus(writing ? 2 : 1, message, true);
                            }
                            if (!_removalBars.TryGetValue(file, out var bar) || bar.Visibility != Visibility.Visible) return;
                            if (update.Reset) { bar.Value = 0; bar.IsIndeterminate = true; }
                            if (update.Percent is int percent) { bar.IsIndeterminate = false; bar.Value = percent; }
                        });
                    }, token, IsMKVtoMP4 ? new Mp4OptionsData(ConvertAudio.IsChecked == true ? Mp4Audio.SelectedIndex + 1 : 0, FakeProfile.IsChecked == true && source.CanFakeProfile, Profile7TrackLayout.IsChecked == true) : null);
                    SetRemovalFileStatus(file, T("Completed"));
                    if (_removalBars.TryGetValue(file, out var completedBar)) completedBar.Visibility = Visibility.Collapsed;
                    Interlocked.Increment(ref saved);
                    log.Write("Done", $"{file} -> {target}");
                    fileReport?.Diagnostic("Completed", file + " -> " + target);
                }
                catch (Exception ex) when (_batchRemoval && !token.IsCancellationRequested && ex is not OperationCanceledException)
                {
                    Interlocked.Increment(ref errors); SetRemovalFileStatus(file, T("Failed"), "warning");
                    MarkProcessWarning(operation.Module, 1, file + ": " + RemovalError(ex));
                    log.Write("File result", $"{file}\n{RemovalError(ex)}\n{ex}");
                    fileReport?.Diagnostic("Failed", $"{file}\n{RemovalError(ex)}\n{ex}");
                }
                }
                finally
                {
                    if (_removalBars.TryGetValue(file, out var bar)) bar.Visibility = Visibility.Collapsed;
                    RemovalCounts.Text = Counts();
                    if (_batchRemoval) SetBatchProcessPhase(operation.Module, file, 3);
                    batchGate.Release();
                }
            }
            var files = _batchRemoval ? _removalFiles.Where(_removalSelected.Contains).ToArray() : _removalFiles;
            if (_batchRemoval) BeginBatchProcessStages(operation.Module, files);
            await Task.WhenAll(files.Select(ProcessFile));
            log.Write("Summary", Counts());

            WorkflowStatus(errors > 0 ? 2 : 3, _batchRemoval ? T("Folder processing complete") : T("One file saved"), error: errors > 0);
            if (errors > 0 || skipped > 0) RemovalNotice(T("See the session log in the logs folder for details."), status: true);
            ReadyBadge.ToolTip = _batchRemoval ? Counts() : selected;
            batchReport?.Finish(saved, skipped + errors, skipped + errors == 0 ? "Completed" : "Completed with skipped or failed files");
            if (errors > 0) SetOperationOutcome(false, operation.Module);
            if (errors == 0 && skipped == 0) SetOperationOutcome(true, operation.Module);
            else ToolMessageDialog.Show(this, Counts(), T("Task completed with warnings"), ToolMessageKind.Warning);
        }
        catch (Exception ex)
        {
            if (_batchRemoval && (ex is OperationCanceledException || token.IsCancellationRequested))
            {
                foreach (var file in _removalSelected)
                    if (_removalStates.TryGetValue(file, out var badge) &&
                        badge.Text.Text != T("Completed") && badge.Text.Text != "⚠ " + T("Skipped") && badge.Text.Text != T("Failed"))
                        SetRemovalFileStatus(file, T("Cancelled"), "cancelled");
            }
            RemovalFailure(ex, stage);
        }
        finally
        {
            RemovalCounts.Text = Counts();
            _removalExport = null;
            WorkflowBusy(false);
            if (_batchRemoval) EndBatchProcessStages(operation.Module);
        }
    }

    private static string RemovalError(Exception ex) => ex switch
    {
        DemuxException { Reason: DemuxError.Layout } => T("Could not identify the video tracks for remuxing."),
        DemuxException { Reason: DemuxError.Tool } e => T("Missing from the tools folder: {0}.", e.Detail),
        DemuxException { Reason: DemuxError.Conflict } e => T("The output already exists.\n{0}\n\nPlease select another output folder.", e.Detail),
        DemuxException { Reason: DemuxError.Changed } => T("The source file changed. Please select it again."),
        DemuxException { Reason: DemuxError.Output } e => T("Output failed ({0}). Check the session log in the logs folder.", e.Detail),
        DemuxException { Reason: DemuxError.Timestamps } => T("The MP4 video tracks contain invalid or mismatched presentation timestamps. The output was not saved."),
        UnauthorizedAccessException => T("Access denied. Check source and output permissions."),
        IOException => T("File access failed. Check the paths and available space."),
        _ => T("The operation failed. See the session log in the logs folder for details.")
    };

    private void RemovalFailure(Exception ex, int stage)
    {
        if (ex is OperationCanceledException || _removalExport?.IsCancellationRequested == true)
        {
            WorkflowStatus(stage, T("Cancelled"));
            return;
        }
        if (ex is DemuxException { Reason: DemuxError.Changed })
        {
            _removalSource = null;
            _videoSession.Clear();
            ClearRemovalBatchSelection();
        RemovalPanel.Visibility = Visibility.Collapsed;
        }
        bool warning = ex is DemuxException { Reason: DemuxError.Conflict or DemuxError.Layout };
        if (ex is DemuxException { Reason: DemuxError.Layout or DemuxError.Changed })
        {
            SetInputWarning(SourceInputWarning, RemovalError(ex));
            return;
        }
        if (ex is DemuxException { Reason: DemuxError.Conflict })
        {
            SetInputWarning(RemovalOutputWarning, RemovalError(ex));
            return;
        }        WorkflowStatus(stage, warning ? T("Check input or output") : T("Error"), error: true);
        ToolMessageDialog.Show(this, RemovalError(ex), T(_modules[_currentModule].Title), warning ? ToolMessageKind.Warning : ToolMessageKind.Error);
    }
}

using DDVT.Toolset.Core.Analysis;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private readonly Dictionary<string, ActiveArea> _l5Edits = new(StringComparer.OrdinalIgnoreCase);
    private L5EditorWindow? _l5Editor;
    private L5EditorWindow? _mediaInfoAreaEditor;
    private string? _l5EditorKey;
    private bool _syncingL5;

    private string? L5SourceKey()
    {
        try
        {
            string path = Path.GetFullPath(InputPath.Text.Trim());
            if (BluRayPlaylists.GetSelection(path) is { } selection && BluRayIsoMounts.IsRememberedIso(path))
                path = selection.Source;
            if (!File.Exists(path)) return null;
            var info = new FileInfo(path);
            string key = _currentModule + "|" + path + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
            string? donor = _currentModule switch
            {
                "Injector" => InjectorRpuPath.Text.Trim(),
                "Hybrid" => HybridSource.Text.Trim(),
                _ => null
            };
            if (donor is not null && File.Exists(donor))
            {
                var rpu = new FileInfo(donor);
                key += "|" + rpu.FullName + "|" + rpu.Length + "|" + rpu.LastWriteTimeUtc.Ticks;
            }
            return key;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException) { return null; }
    }

    private ActiveArea? GetEditedL5Area() =>
        L5SourceKey() is string key && _l5Edits.TryGetValue(key, out var area) ? area : null;

    private VideoAnalysisResult? L5CurrentVideo() => _currentModule switch
    {
        "Injector" => _injectorVideo, "Hybrid" => _hybridVideo,
        "Generator" => _generatorVideo, _ => _currentVideoAnalysis
    };

    // Equality with the video only decides the mode. Correcting a different
    // original RPU still requires the export switch to stay on.
    private void SelectL5Target(ActiveArea target)
    {
        if (L5CurrentVideo()?.DetectedAreaValues is not { } measured) return;
        var original = _currentModule switch
        {
            "Hybrid" => HybridRpuReference(),
            "Injector" => _injectorVideo?.RpuActiveAreaValues,
            "Generator" => ActiveArea.Zero, // new RPU without offsets
            _ => null
        };
        bool manual = !target.Matches(measured);
        bool enabled = manual || !target.Matches(original);
        switch (_currentModule)
        {
            case "Injector":
                InjectorAreaMode.SelectedIndex = manual ? 2 : 0;
                InjectorUseArea.IsChecked = enabled;
                InjectorManualArea.Visibility = VisibilityFromL5Mode(manual);
                break;
            case "Hybrid":
                HybridAreaMode.SelectedIndex = manual ? 2 : 0;
                HybridAreaEnabled.IsChecked = enabled;
                HybridManualArea.Visibility = VisibilityFromL5Mode(manual);
                break;
            case "Generator":
                GenAreaMode.SelectedIndex = manual ? 1 : 0;
                GenArea.IsChecked = enabled;
                break;
        }
    }

    private void ApplyL5Fields(ActiveArea area)
    {
        TextBox[]? fields = _currentModule switch
        {
            "Injector" => [AreaLeft, AreaTop, AreaRight, AreaBottom],
            "Hybrid" => [HybridLeft, HybridTop, HybridRight, HybridBottom],
            "Generator" => [GenLeft, GenTop, GenRight, GenBottom],
            _ => null
        };
        if (fields is null) return;
        _syncingL5 = true;
        try
        {
            int[] values = [area.Left, area.Top, area.Right, area.Bottom];
            for (int i = 0; i < fields.Length; i++)
                fields[i].Text = values[i].ToString(CultureInfo.InvariantCulture);
            SelectL5Target(area);
        }
        finally { _syncingL5 = false; }
    }

    private static System.Windows.Visibility VisibilityFromL5Mode(bool visible) => visible ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    private void StoreL5FromFields()
    {
        if (_syncingL5 || _resettingFileInput || L5SourceKey() is not string key) return;
        TextBox[]? fields = _currentModule switch
        {
            "Injector" when InjectorUseArea.IsChecked == true && InjectorAreaMode.SelectedIndex == 2 =>
                [AreaLeft, AreaTop, AreaRight, AreaBottom],
            "Hybrid" when HybridAreaEnabled.IsChecked == true && HybridAreaMode.SelectedIndex == 2 =>
                [HybridLeft, HybridTop, HybridRight, HybridBottom],
            "Generator" when GenArea.IsChecked == true && GenAreaMode.SelectedIndex == 1 =>
                [GenLeft, GenTop, GenRight, GenBottom],
            _ => null
        };
        if (fields is null || L5CurrentVideo() is not { } video) return;
        var values = fields.Select(f => int.TryParse(f.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : -1).ToArray();
        if (values.Any(n => n < 0)) { _l5Edits.Remove(key); return; }
        var size = Regex.Match(video.Resolution, @"(\d+)\s*[×xX]\s*(\d+)");
        if (!size.Success || !int.TryParse(size.Groups[1].Value, out int w) || !int.TryParse(size.Groups[2].Value, out int h) ||
            (long)values[0] + values[2] >= w || (long)values[1] + values[3] >= h) return;
        var area = new ActiveArea(values[0], values[1], values[2], values[3]);
        _l5Edits[key] = area;
        _syncingL5 = true;
        try { SelectL5Target(area); }
        finally { _syncingL5 = false; }
        if (_l5EditorKey == key && _l5Editor is not null) _l5Editor.SetArea(area);
    }

    private void ApplyStoredL5()
    {
        if (GetEditedL5Area() is not { } area) return;
        ApplyL5Fields(area);
    }

    private void GeneratorAreaChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || _syncingL5 || _currentModule != "Generator") return;
        if (GenArea.IsChecked == true && GenAreaMode.SelectedIndex == 0 && _generatorVideo is { DetectedAreaValues: null }) { _ = PrepareGeneratorAsync(); return; }
        // Selecting manual mode must not collapse the fields before the first edit.
        RefreshGeneratorL5Visual();
    }

    private void GeneratorAreaFieldChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized || _syncingL5 || _currentModule != "Generator") return;
        StoreL5FromFields();
        RefreshGeneratorL5Visual();
    }

    private void RefreshGeneratorL5Visual()
    {
        RefreshGeneratorAreaControls();
        if (_generatorVideo?.DetectedAreaValues is not { } measured) return;
        var target = GenArea.IsChecked == true
            ? GenAreaMode.SelectedIndex == 1 ? GetEditedL5Area() : measured
            : null;
        UpdateActiveAreaVisual(_generatorVideo with { RpuActiveAreaValues = target }, false);
        SetInputWarning(GeneratorManualWarning, null);
        if (GenArea.IsChecked == true && GenAreaMode.SelectedIndex == 1)
        {
            ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
            bool valid(TextBox field, out int value) =>
                int.TryParse(field.Text, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out value) && value >= 0;
            bool left = valid(GenLeft, out int l), top = valid(GenTop, out int t);
            bool right = valid(GenRight, out int r), bottom = valid(GenBottom, out int b);
            if (left && top && right && bottom && !measured.Matches(new ActiveArea(l, t, r, b)))
                SetActiveAreaStatusBadge(T("⚠ Manual Active Area differs from the reference values."), yellow: true);
        }
        CompletedLetterboxPanel.Visibility = Visibility.Visible;
    }

    private bool _openingL5Editor;
    private async void OpenL5Editor(object sender, MouseButtonEventArgs e) => await OpenL5EditorAsync();

    private static string? L5PreviewDropFile(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files || !File.Exists(files[0]))
            return null;
        string extension = Path.GetExtension(files[0]).ToLowerInvariant();
        return extension is ".mkv" or ".mp4" or ".m2ts" or ".ts" or ".hevc" or ".h265" or ".265" or ".h264" or ".264"
            ? files[0] : null;
    }

    private void L5Preview_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = _currentModule == "MediaInfo" &&
            L5CurrentVideo()?.DetectedAreaValues is not null && L5PreviewDropFile(e) is not null
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void L5Preview_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_currentModule != "MediaInfo" ||
            L5CurrentVideo()?.DetectedAreaValues is null || L5PreviewDropFile(e) is not string path) return;
        await OpenL5EditorAsync();
        if (_l5Editor is { } editor && _l5EditorKey == L5SourceKey())
            await editor.OpenComparisonSourceAsync(path);
    }

    private async Task OpenL5EditorAsync()
    {
        if (_openingL5Editor) return;
        string path = InputPath.Text.Trim(), module = _currentModule;
        if (BluRayIsoMounts.IsMissingIso(path))
        {
            SetInputWarning(SourceInputWarning, T("The source ISO cannot be processed because it is no longer at its original location. Select the ISO again."));
            return;
        }
        _openingL5Editor = true;
        try
        {
            using var mount = await Task.Run(() => BluRayIsoMounts.Acquire(path));
            if (_currentModule != module || InputPath.Text.Trim() != path) return;
            var original = L5CurrentVideo();
            VideoAnalysisResult? selectedVideo = null;
            string? editorTitle = null;
            if (original?.StreamLayout is { IsDualLayer: false } layout && layout.AllVideoStreams.Count > 1)
            {
                var picker = new VideoStreamPicker(this, original);
                if (picker.ShowDialog() != true || picker.SelectedIndex is not int ordinal) return;
                var stream = layout.AllVideoStreams[ordinal];
                var track = original.VideoTracks.ElementAtOrDefault(ordinal);
                var rpu = original.RpuTracks.FirstOrDefault(t => t.StreamIndex == stream.Index);
                double duration = original.DurationSeconds;
                if (double.TryParse(track?.Fields.GetValueOrDefault("Duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) && ms > 0)
                    duration = ms / 1000;
                var selectedArea = rpu?.Analysis?.ActiveArea;
                var analyzer = new VideoAnalyzer(new DDVT.Toolset.Core.Tools.ToolLocator(),
                    new DDVT.Toolset.Core.Processes.ProcessRunner(), module);
                var measured = await analyzer.AnalyzeActiveAreaAsync(mount.Path, duration, selectedArea,
                    videoStreamIndex: stream.Index);
                selectedVideo = original with
                {
                    SelectedVideoStreamIndex = stream.Index,
                    Resolution = $"{stream.Width} × {stream.Height}", Codec = stream.CodecName,
                    DurationSeconds = duration, RpuActiveAreaValues = selectedArea,
                    DetectedAreaValues = measured.Area
                };
                editorTitle = Path.GetFileName(path) + $" · Stream#{ordinal + 1}";
            }
            else if (module == "MediaInfo" && original is { DetectedAreaValues: null })
                await AnalyzeActiveAreaCoreAsync();
            if (_currentModule != module || InputPath.Text.Trim() != path) return;
            await OpenL5EditorCoreAsync(selectedVideo, editorTitle);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            SetInputWarning(SourceInputWarning, T("The Blu-ray playlist or video clip could not be read."));
        }
        finally { _openingL5Editor = false; }
    }

    private async Task OpenL5EditorCoreAsync(VideoAnalysisResult? selectedVideo = null, string? editorTitle = null)
    {
        var video = selectedVideo ?? L5CurrentVideo();
        if (video?.DetectedAreaValues is not { } measured || L5SourceKey() is not string key) return;
        var size = Regex.Match(video.Resolution, @"(\d+)\s*[×xX]\s*(\d+)");
        if (!size.Success || !int.TryParse(size.Groups[1].Value, out int w) || !int.TryParse(size.Groups[2].Value, out int h) ||
            w <= 0 || h <= 0) return;
        if (_l5Editor is not null)
        {
            if (_l5EditorKey == key && selectedVideo is null) { _l5Editor.Activate(); return; }
            _l5Editor.Close();
        }
        var reference = _currentModule == "Hybrid" ? HybridRpuReference() : video.RpuActiveAreaValues;
        var edited = GetEditedL5Area();
        bool autoBorders = DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders;
        var initial = autoBorders
            ? video.HasMultipleActiveAreas ? ActiveArea.Zero : measured
            : edited ?? reference ?? (_currentModule is "Injector" or "Hybrid" ? ActiveArea.Zero : measured);
        var editor = new L5EditorWindow(this, w, h, ActiveAreaPreviewService.FallbackImage, measured, initial, video, _currentModule == "MediaInfo" && int.TryParse(video.RpuProfile, out int profile) && profile == 7);
        if (editorTitle is not null) editor.Title = "L5 Editor · " + editorTitle + " - " + DdvtWindowTitle.Brand;
        if (_currentModule == "MediaInfo" && selectedVideo is null)
        {
            _mediaInfoAreaEditor = editor;
            string editorSource = InputPath.Text.Trim();
            editor.ConfigureApply((area, delay) => ApplyMediaInfoRpuAreaAsync(editorSource, area, delay), video.RpuActiveAreaValues);
            editor.SetApplyAvailable(CanApplyMediaInfoRpuArea(_currentVideoAnalysis, editorSource));
        }
        _l5Editor = editor; _l5EditorKey = key;
        if (BluRayIsoMounts.IsRememberedIso(InputPath.Text.Trim())) editor.ConfigureIsoEject(InputPath.Text.Trim());
        editor.AreaChanged += area =>
        {
            if (selectedVideo is not null) return;
            _l5Edits[key] = area;
            if (L5SourceKey() != key) return;
            ApplyL5Fields(area);
            if (_currentModule == "Generator") RefreshGeneratorL5Visual();
            else if (L5CurrentVideo() is { } current) UpdateActiveAreaVisual(current, false);
            if (_currentModule is "Injector" or "Hybrid") RefreshManualAreaStyle();
        };
        editor.PreviewChanged += image =>
        {
            if (L5SourceKey() == key) SetActiveAreaPreview(image);
        };
        editor.PreviewFailed += () =>
        {
            if (L5SourceKey() != key || L5CurrentVideo() is not { DetectedAreaValues: not null } current) return;
            UpdateActiveAreaVisual(current, false);
            SetActiveAreaPreview(ActiveAreaPreviewService.FallbackImage, false);
        };
        editor.Closed += (_, _) =>
        {
            if (_mediaInfoAreaEditor == editor) _mediaInfoAreaEditor = null;
            if (_l5Editor == editor) { _l5Editor = null; _l5EditorKey = null; }
            if (L5SourceKey() == key && L5CurrentVideo() is { DetectedAreaValues: not null } current &&
                _activeOperationCount == 0 && !_analysisGroups.Values.Any(group => group.Running))
            {
                if (_currentModule == "Generator") RefreshGeneratorL5Visual();
                else UpdateActiveAreaVisual(current, false);
                SetMediaInfoFooterCompleted(true);
                CompletedLetterboxPanel.Visibility = ActiveAreaVisualPanel.Visibility;
            }
        };
        string path = InputPath.Text.Trim();
        editor.ConfigureFrameSource(path);
        if (selectedVideo is null && _currentModule != "Hybrid")
            editor.ConfigureHybridHandoff((source, donor, area, delay) =>
            {
                editor.Close();
                SendL5PairToHybrid(source, donor, area, delay);
                return Task.CompletedTask;
            });
        if (_currentModule == "Injector")
            editor.ConfigureInjectorScenes(_injectorDvValid ? InjectorRpuPath.Text.Trim() : null,
                HasValidInjectorHdr() ? InjectorHdr10PlusPath.Text.Trim() : null);
        if (_currentModule == "Hybrid" && !HybridBatchMode)
        {
            int? delay = HybridDelayEnabled.IsChecked == true &&
                int.TryParse(HybridDelay.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int configuredDelay)
                ? configuredDelay : null;
            editor.ConfigureHybridComparisonSource(HybridInputFile(false), _hybridDonor, delay);
        }
        editor.RescanRequested = async (progress, token) =>
            await ActiveAreaPreviewService.RescanEditorAsync(video, path, progress, token);
        editor.Show();
        await editor.RunScanAsync(async (progress, token) =>
            BluRayIsoMounts.IsRememberedIso(path)
                ? await ActiveAreaPreviewService.RescanEditorAsync(video, path, progress, token)
                : await ActiveAreaPreviewService.PrepareEditorAsync(video, path, token, progress));
    }

    private static bool CanApplyMediaInfoRpuArea(VideoAnalysisResult? video, string path)
    {
        if (video is null || !video.HasDolbyVision || !int.TryParse(video.RpuProfile, out _) ||
            !File.Exists(path)) return false;
        return Path.GetExtension(path).ToLowerInvariant() is ".mkv" or ".mp4" or ".hevc" or ".h265" or ".265";
    }

    private void RefreshMediaInfoAreaEditor()
    {
        _mediaInfoAreaEditor?.SetApplyAvailable(_currentModule == "MediaInfo" && _l5EditorKey == L5SourceKey() &&
            _activeOperationCount == 0 && CanApplyMediaInfoRpuArea(_currentVideoAnalysis, InputPath.Text.Trim()));
    }

    private async Task ApplyMediaInfoRpuAreaAsync(string source, ActiveArea? area, long delay)
    {
        if (delay < int.MinValue || delay > int.MaxValue || _currentModule != "MediaInfo" || _activeOperationCount != 0 ||
            !IsSameMediaInfoPath(source, InputPath.Text.Trim()) || !CanApplyMediaInfoRpuArea(_currentVideoAnalysis, source)) return;
        string ext = Path.GetExtension(source).ToLowerInvariant();
        bool raw = ext is ".hevc" or ".h265" or ".265";
        string outputExt = raw ? ".hevc" : ext;
        bool approved = false;
        string? output = ShowOutputSaveDialog("_[L5-FIXED]" + outputExt, T("Change Active Area in RPU"),
            "*" + outputExt + "|*" + outputExt, outputExt, value => approved = value);
        if (output is null) return;
        await RunMediaInfoActionsAsync(T("RPU Active Area applied"), output, async (operations, input, destination, token) =>
        {
            if (_currentVideoAnalysis?.StreamLayout is { IsDualLayer: true } layout && !raw)
            {
                await new DualLayerAreaWorkflow(new DDVT.Toolset.Core.Tools.ToolLocator(),
                    operations.Runner).RunAsync(input, destination, layout, area, approved, token, (int)delay);
                return new[] { destination };
            }
            var workflow = new InjectorWorkflow(new DDVT.Toolset.Core.Tools.ToolLocator(), operations.Runner);
            var request = new InjectorRequest(input, destination, null, null, area, 0,
                FixSceneCuts: false, MuxContainer: !raw, PreserveSource: true, VideoAnalysis: _currentVideoAnalysis, RpuDelay: (int)delay);
            await workflow.RunAsync(request, token, overwriteApproved: approved);
            return new[] { destination };
        });
    }

    private ActiveArea? HybridRpuReference() => SelectedDv switch
    {
        DvChoice.Keep => _hybridVideo?.RpuActiveAreaValues,
        DvChoice.Import => _hybridDonor?.RpuActiveAreaValues,
        DvChoice.GenerateSource => _hybridVideo?.RpuActiveAreaValues ?? ActiveArea.Zero,
        DvChoice.GenerateDonor => _hybridDonor?.RpuActiveAreaValues ?? ActiveArea.Zero,
        _ => null
    };
    private bool HasEditorRpuReference() => _currentModule switch
    {
        "Injector" => _injectorVideo is not null && _injectorDvValid && File.Exists(InjectorRpuPath.Text.Trim()),
        "Hybrid" => _hybridVideo is not null && (SelectedDv == DvChoice.GenerateSource || HybridRpuReference() is not null || SelectedDv is DvChoice.Import or DvChoice.GenerateDonor && _hybridDonor is not null),
        _ => false
    };

    private bool CanUseInjectorL6 => _injectorVideo is not null && _injectorDvValid && File.Exists(InjectorRpuPath.Text.Trim());
    private bool CanUseHybridL6 => HybridBatchMode || _hybridVideo is not null && _hybridDonor?.HasDolbyVision == true &&
        int.TryParse(_hybridDonor.RpuProfile, out _) && File.Exists(HybridInputFile(false));

    private void UpdateRpuEditorAvailability()
    {
        if (!IsInitialized || InjectorL6Enabled is null || HybridL6Enabled is null) return;
        bool injector = CanUseInjectorL6;
        bool hybrid = CanUseHybridL6;
        InjectorL6Enabled.IsEnabled = injector;
        HybridL6Enabled.IsEnabled = hybrid;
        UpdateEditorHover();
    }

    private void UpdateEditorHover()
    {
        if (ActiveAreaVisualBorder is null) return;
        const bool available = true;
        ActiveAreaVisualBorder.Cursor = available ? Cursors.Hand : null;
        ActiveAreaVisualBorder.ToolTip = available ? T("Start RPU L5 Editor") : null;
    }
}

using DDVT.Toolset.Core.Settings;
using DDVT.Toolset.Core.Analysis;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;

namespace DDVT.Toolset;

public partial class MainWindow
{
    // Refresh existing controls in place so edits, selections and analysis results survive.
    private void RefreshVisibleLanguage(LanguageCatalog.Pack previous)
    {
        ToolConsoleButton.ToolTip = T("Open live tool output");
        var keys = LanguageCatalog.Languages.SelectMany(p => p.Strings.Keys)
            .Concat(previous.Strings.Keys).Distinct(StringComparer.Ordinal).ToArray();
        var exact = new Dictionary<string, string>(StringComparer.Ordinal);
        var formats = new List<(Regex Pattern, int[] Slots, string Key)>();
        foreach (string key in keys)
        {
            string old = previous.Strings.GetValueOrDefault(key, key);
            exact.TryAdd(old, key);
            if (!old.Contains('{')) continue;
            var pieces = Regex.Split(old, @"(\{\d+\})");
            var slots = new List<int>();
            string pattern = "^";
            foreach (string piece in pieces)
            {
                if (Regex.IsMatch(piece, @"^\{\d+\}$") && int.TryParse(piece[1..^1], out int slot) && slot < 32)
                { slots.Add(slot); pattern += "(.*?)"; }
                else pattern += Regex.Escape(piece);
            }
            if (slots.Count > 0) formats.Add((new Regex(pattern + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant), slots.ToArray(), key));
        }
        // Prefixes are used for status messages assembled with a filename or a value.
        var prefixes = exact.Where(p => p.Key.Length >= 4 && (p.Key.EndsWith(": ") || p.Key.EndsWith(" · ")))
            .OrderByDescending(p => p.Key.Length).ToArray();

        string Translate(string text)
        {
            if (exact.TryGetValue(text, out string? key)) return T(key);
            foreach (string marker in new[] { "⚠ ", "● ", "✓ ", "■  " })
                if (text.StartsWith(marker, StringComparison.Ordinal) && exact.TryGetValue(text[marker.Length..], out key))
                    return marker + T(key);
            foreach (var prefix in prefixes)
                if (text.StartsWith(prefix.Key, StringComparison.Ordinal))
                    return T(prefix.Value) + text[prefix.Key.Length..];
            foreach (var (pattern, slots, formatKey) in formats)
            {
                var match = pattern.Match(text);
                if (!match.Success) continue;
                var args = new object?[slots.Max() + 1];
                for (int i = 0; i < slots.Length; i++)
                {
                    string value = match.Groups[i + 1].Value;
                    args[slots[i]] = exact.TryGetValue(value, out var nested) ? T(nested) : value;
                }
                try { return string.Format(CultureInfo.CurrentCulture, T(formatKey), args); }
                catch (FormatException) { return text; }
            }
            return text;
        }

        if (_beforeWorkflow is { } saved)
            _beforeWorkflow = saved with
            {
                ProgressText = Translate(saved.ProgressText),
                ReadyBadgeText = Translate(saved.ReadyBadgeText),
                ReadyBadgeToolTip = saved.ReadyBadgeToolTip is string tip ? Translate(tip) : saved.ReadyBadgeToolTip
            };
        _demuxMessage = Translate(_demuxMessage);
        var visited = new HashSet<DependencyObject>();
        void Visit(DependencyObject node)
        {
            if (!visited.Add(node)) return;
            if (node is FrameworkElement element && element.ToolTip is string tip)
                element.ToolTip = Translate(tip);
            if (node is TextBlock block && !BindingOperations.IsDataBound(block, TextBlock.TextProperty)
                && block.Inlines.All(i => i is Run))
            {
                string translated = Translate(block.Text);
                if (translated != block.Text) block.Text = translated;
            }
            if (node is Run run) run.Text = Translate(run.Text);
            if (node is ContentControl content && content.Content is string value &&
                !BindingOperations.IsDataBound(content, ContentControl.ContentProperty))
                content.Content = Translate(value);
            if (node is HeaderedContentControl header && header.Header is string title) header.Header = Translate(title);
            if (node is ComboBox combo && !(_currentModule == "Demuxer" && combo.Name is "Conversion" or "ContentMapping"))
            {
                int selected = combo.SelectedIndex;
                if (combo.ItemsSource is IEnumerable<string> source)
                {
                    var items = source.ToArray();
                    var translated = items.Select(Translate).ToArray();
                    if (!items.SequenceEqual(translated)) { combo.ItemsSource = translated; combo.SelectedIndex = selected; }
                }
                else if (combo.ItemsSource is null)
                {
                    for (int i = 0; i < combo.Items.Count; i++)
                        if (combo.Items[i] is string item && Translate(item) is string updated && updated != item)
                            combo.Items[i] = updated;
                    combo.SelectedIndex = selected;
                }
            }
            foreach (object child in LogicalTreeHelper.GetChildren(node).Cast<object>().ToArray())
                if (child is DependencyObject dependency) Visit(dependency);
        }
        Visit(this);
        if (_currentModule == "Demuxer") Demux.RefreshLanguage();
        if (_currentModule == "MediaInfo" && _currentVideoAnalysis is { } video &&
            !string.IsNullOrWhiteSpace(AnalysisResults.Text) &&
            string.Equals(InputPath.Text.Trim(), _mediaInfoAnalysisPath, StringComparison.OrdinalIgnoreCase))
        {
            RenderCompactDynamicRangeBadges(video);
            _ = RefreshLocalizedMediaInfoReportAsync(InputPath.Text.Trim(), video.NativeMediaInfoReport);
            UpdateDolbyVisionWarning(video);
        }
        if (_currentModule == "MediaInfo" && _standaloneMetadata is { } metadata &&
            string.Equals(InputPath.Text.Trim(), metadata.Path, StringComparison.OrdinalIgnoreCase))
            AnalysisResults.Text = FormatStandaloneMetadata(metadata);
        if (_currentModule is "Remover" or "MKVtoMP4") RefreshRemovalLanguage();
        if (_currentModule == "Hybrid") RefreshHybridLanguage();
        if (_currentModule is "Injector" or "Hybrid") RefreshManualAreaStyle();
        if (_analysisFooterFinalized) RenderModuleResults();
        if (_currentModule == "Logs") UpdateLogHeaders();
    }
    internal static string FormatMediaInfoReport(VideoAnalysisResult a, string path)
    {
    const int labelWidth = MediaInfoLabelWidth;
    string Field(string label, object? value) =>
        $"{label.PadRight(labelWidth)} : {System.Text.RegularExpressions.Regex.Replace(value?.ToString() ?? string.Empty, @"[\r\n]+", " ")}";

    string displayPath = Path.GetFullPath(path);
    if (BluRayPlaylists.GetSelection(path) is { } selection)
    {
        string source = Path.GetFullPath(selection.Source);
        bool iso = Path.GetExtension(source).Equals(".iso", StringComparison.OrdinalIgnoreCase);
        if (!iso && File.Exists(source))
        {
            source = Path.GetDirectoryName(source) ?? source;
            if (Path.GetFileName(source).Equals("PLAYLIST", StringComparison.OrdinalIgnoreCase))
                source = Path.GetDirectoryName(source) ?? source;
        }
        displayPath = source + " " + (iso ? T("(Blu-ray)") : T("(Blu-ray compatible folder structure)"));
    }
    var rows = new List<string>
    {
        T("Source"),
        Field(T("File"), displayPath),
        Field(T("Container"), a.Container)
    };
    (string Key, string Label)[] sourceFields =
    [
        ("File size", T("File size")), ("Duration", T("Duration")),
        ("Overall bit rate mode", T("Overall bit rate mode")), ("Overall bit rate", T("Overall bit rate")),
        ("Frame rate", T("Frame rate")), ("Encoded date", T("Encoded date")),
        ("Writing application", T("Writing application")), ("Writing library", T("Writing library"))
    ];
    foreach (var (key, label) in sourceFields)
    {
        if (!a.SourceDetails.TryGetValue(key, out string? value)) continue;
        if (key == "Overall bit rate mode")
            value = value switch { "Variable" => T("Variable"), "Constant" => T("Constant"), _ => value };
        rows.Add(Field(label, value));
    }
    rows.Add("");
    void AddRpuFields(RpuTrackResult? track = null)
    {
        if (!a.DetectedFormat.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase) &&
            !a.VideoTracks.Any(t => t.DetectedFormat.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase))) return;
        var report = track is null ? a : WithRpuTrack(a, track);
        foreach (var (label, value) in RpuReportFields(report)) rows.Add(Field(label, value));
        if (!string.IsNullOrWhiteSpace(a.RpuSampleStatus))
            rows.Add(Field(a.IsRawElementaryStream ? T("RPU analysis") : T("RPU sample"), a.RpuSampleStatus));
    }
    bool multipleVideoTracks = a.VideoTracks.Count > 1;
    if (multipleVideoTracks)
    {
        for (int i = 0; i < a.VideoTracks.Count; i++)
        {
            if (i > 0) rows.Add("");
            rows.Add(T("Video #{0}", i + 1));
            var rpuTrack = a.RpuTracks.FirstOrDefault(t => t.VideoOrdinal == i);
            AddVideoTrackHeaderFields(rows, a.VideoTracks[i], i, a, Field,
                rpuTrack is not null ? () => AddRpuFields(rpuTrack) : null);
            AddVideoTrackFields(rows, a.VideoTracks[i], Field);
        }
    }
    else
    {
        rows.Add(T("Video"));
        var videoTrack = a.VideoTracks.FirstOrDefault();
        if (!a.IsRawElementaryStream)
            rows.Add(Field(T("ID"), videoTrack?.Fields.GetValueOrDefault("ID") ?? "N/A"));
        rows.Add(Field(T("Video format"),
            a.DetectedFormat.Equals("Dolby Vision", StringComparison.OrdinalIgnoreCase)
                ? T("Dolby Vision (no HDR10 fallback)")
                : a.DetectedFormat == VideoAnalyzer.UnrecognizedFormat
                    ? VideoAnalyzer.GetVideoCodecName(a.Codec) : a.DetectedFormat));
        AddRpuFields();
        rows.Add(Field(T("Resolution"), a.Resolution));
        rows.Add(Field(T("Codec"), a.Codec));
        rows.Add(Field(T("Frame rate"), a.FrameRate));
        if (!a.IsRawElementaryStream)
            rows.Add(Field(T("Frames"), a.FrameCount));
        if (videoTrack is not null) AddVideoTrackFields(rows, videoTrack, Field);
    }
    rows.Add("");
    // Audio and subtitle tracks are presented as independent MediaInfo-style blocks.
    // Their headings intentionally have no aligned colon and there is no redundant Count row.
    for (int i = 0; i < a.AudioTracks.Count; i++)
    {
        if (i > 0) rows.Add("");
        rows.Add(T("Audio #{0}", i + 1));
        AddTrackFields(rows, a.AudioTracks[i], Field);
    }
    if (a.AudioTracks.Count > 0 && a.SubtitleTracks.Count > 0) rows.Add("");
    for (int i = 0; i < a.SubtitleTracks.Count; i++)
    {
        if (i > 0) rows.Add("");
        rows.Add(T("Subtitle #{0}", i + 1));
        AddTrackFields(rows, a.SubtitleTracks[i], Field);
    }
    if (!a.IsRawElementaryStream && a.Chapters.Count > 0)
    {
        if (rows.Count == 0 || !string.IsNullOrEmpty(rows[^1])) rows.Add("");
        rows.Add(T("Chapters"));
        for (int i = 0; i < a.Chapters.Count; i++)
        {
            var chapter = a.Chapters[i];
            var time = TimeSpan.FromSeconds(chapter.StartSeconds);
            string stamp = $"{(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000}";
            string title = string.IsNullOrWhiteSpace(chapter.Title) ? T("Chapter {0}", (i + 1).ToString("00")) : chapter.Title;
            var titles = chapter.Titles.Count > 0 ? chapter.Titles
                : new[] { new ChapterTitle(ChapterLanguages.Normalize(chapter.Language), title) };
            string displays = string.Join("    |    ", titles.Select(entry =>
                ChapterLanguages.Normalize(entry.Language) + ":" +
                (string.IsNullOrWhiteSpace(entry.Title) ? title : entry.Title)));
            rows.Add(stamp.PadRight(MediaInfoLabelWidth) + " : " + displays);
        }
    }
    if (rows.Count > 0 && string.IsNullOrEmpty(rows[^1])) rows.RemoveAt(rows.Count - 1);
    // Video/RPU auto-analysis deliberately omits Active Area output until
    // the user has run the dedicated crop analysis successfully.
    if (a.DetectedAreaValues is { } detectedArea)
        AppendActiveAreaResultBlock(rows, a, detectedArea);

        return string.Join(Environment.NewLine, rows);
    }

    private void RefreshHybridLanguage()
    {
        HybridDelayHint.Text = T("Delay (frames) · positive = duplicate frames, negative = remove frames").Replace(" · ", Environment.NewLine);
        foreach (var item in HybridDvMode.Items.OfType<ComboBoxItem>())
            item.Content = item.Tag switch
            {
                DvChoice.Keep => T("Keep source video Dolby Vision"),
                DvChoice.Import => T("Use metadata video Dolby Vision"),
                DvChoice.GenerateSource => T("Generate from source video HDR10+"),
                DvChoice.GenerateDonor => T("Generate from metadata video HDR10+"),
                _ => item.Content
            };
        if (HybridDvMode.Items.Count > 0)
            HybridDv.Content = HybridDvMode.Items.Count > 1 ? T("Dolby Vision") :
                _hybridVideo?.HasDolbyVision == true ? T("Keep Dolby Vision") :
                _hybridDonor?.HasDolbyVision == true ? T("Use metadata video Dolby Vision") : T("Generate Dolby Vision from HDR10+");
    }}

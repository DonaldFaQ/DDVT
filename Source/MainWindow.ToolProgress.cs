using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private long _sceneCutFrame, _sceneCutFrameTotal;
    private string? _sceneCutPassTitle;

    private void SetSceneCutStatus(string message)
    {
        _sceneCutPassTitle = message;
        SetMediaInfoProgressBadge(message);
    }

    private void ShowSceneCutFrame(long frame, long total)
    {
        _sceneCutFrame = frame;
        _sceneCutFrameTotal = total;
        ShowFfmpegFrame(frame, total, _sceneCutPassTitle ?? T("Analyzing video scene cuts …"));
        UpdateSceneCutProgressText(total > 0 ? 100.0 * frame / total : null);
    }

    private void UpdateSceneCutProgressText(double? percent)
    {
        if (percent is null) _sceneCutFrame = _sceneCutFrameTotal = 0;
        StatusProgressText.Text = percent is double p ? $"{p:0} %" : "";
    }
    internal static string FormatFfmpegFrame(long current, long total = 0) => total > 0
        ? T("FFmpeg Frame {0}/{1}", current, total)
        : T("FFmpeg Frame {0}", current);

    private void ShowFfmpegFrame(long current, long total = 0, string? analysis = null)
    {
        ReadyBadge.Visibility = Visibility.Visible;
        string title = analysis ?? (_activeOperationCount > 0
            ? _mediaInfoOperationBadgeText ?? T("Processing …")
            : T("Analyzing Video …"));
        if (title == T("Analyzing RPU …"))
        {
            ReadyBadge.Text = "● " + (total > 0
                ? T("{0} · Frame {1} / {2}", title, current, total)
                : T("{0} · Frame {1}", title, current));
            return;
        }
        ReadyBadge.Text = "● " + title + " · " + FormatFfmpegFrame(current, total);
    }

    private static long? OutputFrame(string tool, string text)
    {
        if (tool != "ffmpeg" || !text.TrimStart().StartsWith("frame=", StringComparison.Ordinal)) return null;
        return long.TryParse(Regex.Match(text, @"^\s*frame=\s*(\d+)").Groups[1].Value, out long frame) ? frame : null;
    }

    private static double? ReadToolProgress(string tool, string text, long frames, double duration)
    {
        string line = text.Trim();
        if (tool == "ffmpeg")
        {
            if (frames > 0)
            {
                if (line.StartsWith("frame=", StringComparison.Ordinal))
                {
                    var match = Regex.Match(line, @"^frame=\s*(\d+)");
                    if (long.TryParse(match.Groups[1].Value, out var n)) return Math.Min(100, n * 100d / frames);
                }
            }
            if (duration > 0 && line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(12), out long us) && us >= 0)
                return Math.Min(100, us / (duration * 10000));
            return null;
        }
        if (tool is not ("cm_analyze" or "hdr_analyzer_mvp" or "mkvmerge" or "mkvextract" or "mp4box" or "dovi_tool" or "hdr10plus_tool" or "madmeasurehdr")) return null;
        line = Regex.Replace(line, @"\x1B\[[0-?]*[ -/]*[@-~]", "");
        if (tool == "cm_analyze" && frames > 0 && line.StartsWith("Frame ", StringComparison.Ordinal) &&
            long.TryParse(Regex.Match(line, @"^Frame (\d+)").Groups[1].Value, out var frame))
            return Math.Min(100, (frame + 1d) * 100 / frames);
        var pct = Regex.Match(line, @"(?<![\d.,])(\d{1,3}(?:[.,]\d+)?)\s*%");
        if (pct.Success && double.TryParse(pct.Groups[1].Value.Replace(',', '.'), NumberStyles.Float,
            CultureInfo.InvariantCulture, out double value) && value <= 100) return value;
        var ratio = Regex.Match(line, @"(?:^|[\s\[(])(\d+)\s*/\s*(\d+)(?:[\s\])]|$)");
        if (ratio.Success && long.TryParse(ratio.Groups[1].Value, out long current) &&
            long.TryParse(ratio.Groups[2].Value, out long total) && total > 0 && current <= total)
            return current * 100d / total;
        return null;
    }

    private static long ProgressFrames(VideoAnalysisResult? video)
    {
        if (video == null) return 0;
        if (video.VideoTracks.Count > 1)
            return long.TryParse(video.VideoTracks[0].Fields.GetValueOrDefault("FrameCount"), out long track) ? track : 0;
        return long.TryParse(video.FrameCount, out long frames) ? frames : 0;
    }

    private static long RpuProgressFrames(VideoAnalysisResult? video)
    {
        if (video is null) return 0;
        // Extraction follows the RPU-bearing stream, which need not be the first
        // video track (in particular for separate Profile 7 layers).
        int? streamIndex = video.RpuTracks.FirstOrDefault()?.StreamIndex
            ?? video.StreamLayout?.EnhancementLayerIndex;
        if (streamIndex is int index && video.StreamLayout is { } layout)
        {
            int ordinal = layout.AllVideoStreams.ToList().FindIndex(s => s.Index == index);
            if (ordinal >= 0 && ordinal < video.VideoTracks.Count &&
                long.TryParse(video.VideoTracks[ordinal].Fields.GetValueOrDefault("FrameCount"),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out long count) && count > 0)
                return count;
        }
        return long.TryParse(video.RpuFrames, NumberStyles.Integer, CultureInfo.InvariantCulture, out long frames)
            && frames > 0 ? frames : 0;
    }


    private void TrackOperationBadge(ProcessRunner runner, CancellationToken token, bool trackContainerAndFfmpeg = true)
    {
        TrackProcessStages(runner, token);
        string module = _currentModule;
        if (trackContainerAndFfmpeg) runner.ReportFfmpegProgress = true;
        runner.OutputReceived += (_, output) =>
        {
            if (!trackContainerAndFfmpeg) return;
            string tool = Path.GetFileNameWithoutExtension(output.ExecutablePath).ToLowerInvariant();
            if (tool is not ("mkvextract" or "mkvmerge" or "mp4box" or "ffmpeg")) return;
            if (tool == "ffmpeg" ? !(output.Text.StartsWith("frame=", StringComparison.Ordinal) ||
                    output.Text.StartsWith("out_time_us=", StringComparison.Ordinal) || output.Text == "progress=end")
                : !output.Text.Contains('%') && !(tool == "mp4box" && output.Text.Contains("/100)", StringComparison.Ordinal))) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_currentModule != module || token.IsCancellationRequested || _activeOperationCount <= 0) return;
                var video = L5CurrentVideo() ?? _currentVideoAnalysis;
                double? value = tool == "ffmpeg" && output.Text.Trim() == "progress=end" ? 100 :
                    ReadToolProgress(tool, output.Text, ProgressFrames(video), video?.DurationSeconds ?? 0);
                if (value is not double percent) return;
                StatusProgressPanel.Visibility = RpuProgressBar.Visibility = Visibility.Visible;
                RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
                RpuProgressBar.IsIndeterminate = false;
                RpuProgressBar.Value = Math.Clamp(percent, 0, 100);
                StatusProgressText.Text = $"{percent:0} %";
            }));
        };
        runner.CommandStarting += (executable, args) =>
        {
            string tool = Path.GetFileNameWithoutExtension(executable).ToLowerInvariant();
            bool Has(string value) => args.Contains(value, StringComparer.OrdinalIgnoreCase);
            string? message = tool switch
            {
                "dovi_tool" => args.FirstOrDefault(a => a is "extract-rpu" or "inject-rpu" or "remove" or
                    "demux" or "mux" or "convert" or "editor" or "generate" or "export" or "plot") switch
                {
                    "extract-rpu" => T("Extracting RPU …"),
                    "inject-rpu" => T("Injecting Dolby Vision …"),
                    "remove" => Has("--drop-hdr10plus") ? T("Removing HDR10+ and Dolby Vision …") : T("Removing Dolby Vision …"),
                    "demux" => T("Extracting video layers …"),
                    "mux" => T("Muxing output …"),
                    "convert" => T("Converting Dolby Vision …"),
                    "editor" => T("Editing RPU …"),
                    "generate" => T("Generating Dolby Vision RPU …"),
                    "export" => T("Exporting RPU metadata …"),
                    "plot" => T("Plotting Dolby Vision …"),
                    _ => null
                },
                "hdr10plus_tool" => Has("remove") ? T("Removing HDR10+ …") :
                    Has("inject") ? T("Injecting HDR10+ …") :
                    Has("extract") ? T("Extracting HDR10+ …") : null,
                "mkvextract" => Has("timestamps_v2") ? T("Extracting timestamps …") :
                    Has("chapters") ? T("Extracting chapters …") : T("Extracting video …"),
                "mkvmerge" => Has("-J") ? T("Reading container tracks …") : T("Muxing output …"),
                "mp4box" => Has("-raw") ? T("Extracting video …") : T("Muxing output …"),
                "mp4muxer" => T("Muxing output …"),
                "ffmpeg" => Has("-filter_complex") || Has("-vf") ? T("Processing video …") :
                    args.LastOrDefault() == "-" ? T("Extracting video …") : T("Processing video …"),
                _ => null
            };
            if (message is null) return;
            Dispatcher.Invoke(() =>
            {
                if (_currentModule != module || token.IsCancellationRequested || _activeOperationCount <= 0) return;
                _mediaInfoOperationBadgeText = message;
                _demuxMessage = message;
                SetMediaInfoProgressBadge(message);
                ReadyBadge.ToolTip = message;
            });
        };
    }

    private void TrackToolProgress(ProcessRunner runner, VideoAnalysisResult? video, CancellationToken token,
        VideoAnalysisResult? donor = null, string? donorPath = null)
    {
        TrackOperationBadge(runner, token, trackContainerAndFfmpeg: false);
        string module = _currentModule;
        runner.ReportFfmpegProgress = true;
        runner.CaptureFileToolProgress = true;
        long frames = ProgressFrames(video);
        double duration = video?.DurationSeconds ?? 0;
        int last = -1;
        int stepGeneration = 0;
        long? lastFrame = null;
        var gate = new object();
        string? frameBadge = null;
        long lastGeneratorDisplay = 0;
        void Display(int percent, long? frame = null, long total = 0)
        {
            int generation = stepGeneration;
            // Frame output can arrive many times per percent. Avoid flooding the
            // dispatcher while retaining every step change and completion.
            if (module == "Generator" && percent is >= 0 and < 100)
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                long previous = System.Threading.Interlocked.Read(ref lastGeneratorDisplay);
                if (previous != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds < 100) return;
                System.Threading.Interlocked.Exchange(ref lastGeneratorDisplay, now);
            }
            _ = Dispatcher.InvokeAsync(() =>
        {
            if (_currentModule != module || token.IsCancellationRequested || _activeOperationCount <= 0 ||
                generation != Volatile.Read(ref stepGeneration)) return;
            if (frame.HasValue)
            {
                ShowFfmpegFrame(frame.Value, total);
                frameBadge = ReadyBadge.Text;
            }
            else if (ReadyBadge.Text == frameBadge)
                SetMediaInfoProgressBadge(_mediaInfoOperationBadgeText ?? T("Processing …"));
            StatusProgressPanel.Visibility = RpuProgressBar.Visibility = Visibility.Visible;
            RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
            RpuProgressBar.IsIndeterminate = percent < 0;
            RpuProgressBar.Value = Math.Max(0, percent);
            StatusProgressText.Text = percent < 0 ? "" : $"{percent} %";
        });
        }
        runner.StepStarting += args =>
        {
            var source = donor != null && args.Contains(donorPath, StringComparer.OrdinalIgnoreCase) ? donor : video;
            lock (gate)
            {
                Interlocked.Increment(ref stepGeneration);
                frames = ProgressFrames(source);
                duration = source?.DurationSeconds ?? 0;
                last = -1;
                lastFrame = null;
                Display(-1);
            }
        };
        runner.OutputReceived += (_, e) =>
        {
            string tool = Path.GetFileNameWithoutExtension(e.ExecutablePath).ToLowerInvariant();
            lock (gate)
            {
                if (tool == "ffmpeg" && e.Text.Trim() == "progress=end")
                {
                    Display(last = 100, lastFrame, frames);
                    return;
                }
                var frame = OutputFrame(tool, e.Text);
                if (frame.HasValue) lastFrame = frame;
                double? reported = ReadToolProgress(tool, e.Text, frames, duration);
                int percent = reported is double value ? (int)Math.Clamp(value, 0, 100) : -1;
                // File tools may restart their own progress within a command.
                // Show the reported value rather than retaining a previous pass's 99%.
                if (tool is "dovi_tool" or "hdr10plus_tool" && percent >= 0)
                {
                    if (percent == last) return;
                    last = percent;
                    Display(last);
                    return;
                }
                if (percent <= last && !frame.HasValue) return;
                last = Math.Max(last, percent);
                Display(last, tool == "ffmpeg" ? lastFrame : null, tool == "ffmpeg" ? frames : 0);
            }
        };
    }
}



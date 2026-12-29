using DDVT.Toolset.Core.Processes;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DDVT.Toolset.Core.Analysis;

public readonly record struct DemuxProgressUpdate(int? Percent, long? Frame = null, long? Total = null,
    string? FfmpegStatus = null, bool Reset = false, bool ToolReported = false, bool? ContainerWriting = null);

/// <summary>Measures one pass. Only the workflow can confirm successful completion.</summary>
public sealed class DemuxProgress : IDisposable
{
    private readonly ProcessRunner _runner;
    private readonly Action<DemuxProgressUpdate> _report;
    private readonly bool _previousFfmpeg;
    private long _frames;
    private double _duration;
    private bool _directInput;
    private bool _containerPass;
    private bool _trackMp4MuxPasses;
    private bool? _mp4Writing;
    private string? _stats;
    private int _last = -1;

    public DemuxProgress(ProcessRunner runner, Action<DemuxProgressUpdate> report)
    {
        _runner = runner;
        _report = report;
        _previousFfmpeg = runner.ReportFfmpegProgress;
        runner.ReportFfmpegProgress = true;
        runner.OutputReceived += OnOutput;
    }

    public void Dispose()
    {
        _runner.OutputReceived -= OnOutput;
        _runner.ReportFfmpegProgress = _previousFfmpeg;
    }

    public void Begin(DemuxSource source, DemuxStep step)
    {
        _last = -1;
        _frames = 0;
        _duration = source.Video?.DurationSeconds ?? 0;
        _stats = null;
        _directInput = false;
        _containerPass = false;
        _trackMp4MuxPasses = false;
        _mp4Writing = null;
        if (source.Video is not { } video ||
            step is not (DemuxStep.Rpu or DemuxStep.Hdr10Plus or DemuxStep.Layers or DemuxStep.Bl or DemuxStep.El))
            return;
        _directInput = video.IsRawElementaryStream;

        // Match the video track by its order among video streams, not its absolute stream ID.
        int track = 0;
        if (video.StreamLayout is { IsDualLayer: true } layout)
        {
            int id = step is DemuxStep.Rpu or DemuxStep.El ? layout.EnhancementLayerIndex : layout.BaseLayerIndex;
            track = layout.AllVideoStreams.TakeWhile(s => s.Index != id).Count();
        }
        var fields = video.VideoTracks.ElementAtOrDefault(track)?.Fields;
        if (!long.TryParse(fields?.GetValueOrDefault("FrameCount"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out _frames) || _frames <= 0)
        {
            // Multi-stream totals may be concatenated and cannot stand in for one layer.
            if (video.VideoTracks.Count <= 1 && video.StreamLayout?.IsDualLayer != true)
                long.TryParse(video.FrameCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out _frames);
        }
    }

    public void BeginDirectPass()
    {
        _last = -1;
        _directInput = true;
        _containerPass = false;
        _trackMp4MuxPasses = false;
        _mp4Writing = null;
        _report(new(null, Reset: true));
    }

    public void BeginContainerPass() => BeginContainerPass(false);

    public void BeginContainerPass(bool trackMp4MuxPasses)
    {
        _last = -1;
        _directInput = false;
        _containerPass = true;
        _trackMp4MuxPasses = trackMp4MuxPasses;
        _mp4Writing = null;
        _report(new(null, Reset: true));
    }

    public void SetFrameTotal(long frames) => _frames = Math.Max(0, frames);

    public void EndContainerPass() => _containerPass = false;

    public void Report(long current, double total, bool toolReported = false)
    {
        if (current < 0 || total <= 0 || !double.IsFinite(total)) return;
        int value = (int)Math.Clamp(current * 100.0 / total, 0, toolReported ? 100 : 99);
        if (toolReported ? value == _last : value <= _last) return;
        _last = value;
        _report(new(value, ToolReported: toolReported));
    }

    private void OnOutput(object? sender, ProcessOutputEvent output)
    {
        string tool = Path.GetFileNameWithoutExtension(output.ExecutablePath).ToLowerInvariant();
        string line = output.Text.Trim();
        if ((_containerPass || tool is "mkvextract" or "mkvmerge" or "mp4box") && tool is ("mkvextract" or "mkvmerge" or "mp4box"))
        {
            string clean = Regex.Replace(line, @"\x1B\[[0-?]*[ -/]*[@-~]", "");
            if (_trackMp4MuxPasses && tool == "mp4box")
            {
                bool? writing = clean.Contains("ISO File Writing:", StringComparison.OrdinalIgnoreCase) ? true :
                    clean.Contains("Import:", StringComparison.OrdinalIgnoreCase) ? false : null;
                if (writing is null) return;
                if (_mp4Writing != writing)
                {
                    _mp4Writing = writing;
                    _last = -1;
                    _report(new(null, Reset: true, ContainerWriting: writing));
                }
            }
            // mkvextract: Progress: 42%  |  MP4Box: Exporting: ... (42/100)
            var match = tool != "mp4box"
                ? Regex.Match(clean, @"(?:\bProgress:\s*|#GUI#progress\s+)(\d{1,3})%", RegexOptions.IgnoreCase)
                : Regex.Match(clean, @"\((\d{1,3})\s*/\s*100\)", RegexOptions.IgnoreCase);
            if (match.Success && int.TryParse(match.Groups[1].Value, out int percent) && percent <= 100)
                Report(percent, 100, toolReported: true);
        }
        else if (tool == "ffmpeg")
        {
            int split = line.IndexOf('=');
            if (split <= 0) return;
            string key = line[..split];
            string value = line[(split + 1)..].Trim();
            if (key == "out_time_us" && _frames <= 0 && _duration > 0 &&
                long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long microseconds) && microseconds >= 0)
            {
                Report(microseconds, _duration * 1_000_000);
                return;
            }
            if (key == "frame" && long.TryParse(value, out var frame) && frame >= 0)
            {
                if (_frames > 0)
                {
                    int percent = (int)Math.Min(99, frame * 100.0 / _frames);
                    _report(new(percent, frame, _frames));
                }
                else { _stats = $"FFmpeg   frame={frame}"; _report(new(null, frame)); }
            }
            else if (_stats != null)
            {
                if (key is "fps" or "speed" && value is not ("" or "N/A"))
                    _stats += $"   {key}={value}";
                if (key == "progress")
                {
                    _report(new(null, FfmpegStatus: _stats));
                    _stats = null;
                }
            }
        }
        else if (_directInput && tool is ("dovi_tool" or "hdr10plus_tool"))
        {
            // Some releases expose their terminal progress even when output is redirected.
            var clean = Regex.Replace(line, @"\x1B\[[0-?]*[ -/]*[@-~]", "").Trim();
            var pct = Regex.Match(clean, @"(?<!\d)(\d{1,3})(?:[.,]\d+)?\s*%");
            if (pct.Success && int.TryParse(pct.Groups[1].Value, out int percent) && percent <= 100)
            {
                Report(percent, 100, toolReported: true);
            }
            else
            {
                var ratio = Regex.Match(clean, @"(?:^|\s|\[)(\d+)\s*/\s*(\d+)(?:\s|\]|$)");
                if (ratio.Success && long.TryParse(ratio.Groups[1].Value, out long current) &&
                    long.TryParse(ratio.Groups[2].Value, out long total) && current <= total && total > 0)
                {
                    Report(current, total, toolReported: true);
                }
            }
        }
    }
}

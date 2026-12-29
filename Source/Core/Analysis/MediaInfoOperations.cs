using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using DDVT.Toolset.Core.Media;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Native C# operations for media metadata analysis and plots.</summary>
public sealed class MediaInfoOperations
{
    private const string LavSplitterClsid = "{B98D13E7-55DB-4385-A33D-09FD1BA26338}";
    private readonly ToolLocator _tools;
    private readonly ProcessRunner _runner;
    internal ProcessRunner Runner => _runner;
    private readonly Action<string>? _ffmpegOutput;

    public MediaInfoOperations(ToolLocator tools, ProcessRunner runner, Action<string>? ffmpegOutput = null)
    {
        _tools = tools;
        _runner = runner;
        _ffmpegOutput = ffmpegOutput;
        if (_ffmpegOutput is not null) _runner.OutputReceived += OnProcessOutput;
    }

    private void OnProcessOutput(object? sender, ProcessOutputEvent output)
    {
        string line = output.Text.Trim();
        string executable = Path.GetFileName(output.ExecutablePath);
        bool fromFfmpeg = executable.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase);
        bool bitrateProgress = line.StartsWith("Progress:", StringComparison.OrdinalIgnoreCase);
        if (line.Length > 0 && (fromFfmpeg || bitrateProgress)) _ffmpegOutput?.Invoke(line);
    }

    public async Task<string> CreateBitratePlotAsync(string input, string outputPath, CancellationToken token = default)
    {
        using var tempOperation = TempArtifactRegistry.BeginOperation();
        string work = tempOperation.DirectoryPath;
        try
        {
            string rawPlot = Path.Combine(work, "bitrate.png");
            using var timeline = await BluRayPlotTimeline.CreateAsync(input, _tools, _runner, false, token);
            if (timeline is not null)
                await VideoBitratePlot.CreatePlaylistAsync(RequireTool("ffprobe.exe"), timeline, rawPlot,
                    Path.GetFileName(input), line => _ffmpegOutput?.Invoke(line), token, _runner.DebugLog);
            else await VideoBitratePlot.CreateAsync(RequireTool("ffprobe.exe"), Path.GetFullPath(input), rawPlot,
                line => _ffmpegOutput?.Invoke(line), token, _runner.DebugLog);
            if (!File.Exists(rawPlot)) throw new InvalidDataException(T("The bitrate plot was not created."));
            string output = Path.GetFullPath(outputPath);
            File.Copy(rawPlot, output, overwrite: true);
            return output;
        }
        finally { TryDeleteDirectory(work); }
    }

    public async Task<IReadOnlyList<string>> CreateDolbyVisionPlotAsync(string input, string outputPath, CancellationToken token = default, string? generatedRpu = null, string? plotTitle = null)
    {
        using var tempOperation = TempArtifactRegistry.BeginOperation();
        string work = tempOperation.DirectoryPath;
        var outputs = new List<string>();
        try
        {
            if (generatedRpu is null)
                generatedRpu = await new BluRayPlaylistRpu(_tools, _runner).CreateAsync(input, work, token);
            string rpu = generatedRpu ?? string.Empty;
            if (generatedRpu is null)
            {
                var streams = await new StreamAnalyzer(_tools, _runner).AnalyzeAsync(input, token);
                if (streams.HevcStreams.Count == 0) throw new InvalidDataException(T("No HEVC stream was found for Dolby Vision RPU extraction."));
                rpu = Path.Combine(work, "RPU.bin");
                var extractor = new RpuExtractor(_tools, _runner);
                await extractor.ExtractFromContainerAsync(input,
                    streams.IsDualLayer ? streams.EnhancementLayerIndex : streams.BaseLayerIndex,
                    rpu, cancellationToken: token, showProgress: true, singleVideo: streams.AllVideoStreams.Count == 1);
            }
            string rawPlot = Path.Combine(work, "dv-l1.png");
            var plotted = await RunToolAsync("dovi_tool.exe", new[] { "plot", rpu, "-t", "", "-o", rawPlot }, token);
            EnsureSuccess(plotted, "Dolby Vision metadata plot");
            if (!File.Exists(rawPlot)) throw new InvalidDataException(T("dovi_tool did not produce the DV plot."));
            string output = Path.GetFullPath(outputPath);
            bool ddvtDesign = (AppSettings.LoadModule("Options")["PlotDesign"]?.ToString() ?? "DDVT") == "DDVT";
            if (ddvtDesign)
            {
                var metadata = await new RpuAnalyzer(_tools, _runner).AnalyzeAsync(rpu, token, trackActivity: false);
                string Value(string? value) => string.IsNullOrWhiteSpace(value) ? "N/A" : value;
                var details = new List<string>
                {
                    PlotText.Format("RPU Profile") + ": " + Value(metadata.ProfileDescription) + "   |   " + PlotText.Format("RPU DM Version") + ": " + Value(metadata.DmVersion),
                    PlotText.Format("RPU Frames") + ": " + (metadata.FrameCount?.ToString() ?? "N/A") + "   |   " + PlotText.Format("SceneCuts") + ": " + (metadata.ShotCount?.ToString() ?? "N/A"),
                    PlotText.Format("RPU Mastering Display") + ": " + Value(metadata.MasteringDisplay),
                    PlotText.Format("RPU L2 Trims") + ": " + Value(metadata.L2Trims),
                    PlotText.Format("RPU L5 Offsets") + ": " + Value(metadata.L5Offsets),
                    PlotText.Format("RPU L6 Metadata") + ": " + Value(metadata.L6Metadata)
                };
                if (!string.IsNullOrWhiteSpace(metadata.L9MasteringDcp))
                    details.Add(PlotText.Format("RPU L9 Mastering DCP") + ": " + metadata.L9MasteringDcp);
                string framesJson = Path.Combine(work, "frames.json");
                var exported = await RunToolAsync("dovi_tool.exe", new[] { "export", "-i", rpu, "-d", "all=" + framesJson }, token);
                EnsureSuccess(exported, "Dolby Vision L1 statistics export");
                if (!File.Exists(framesJson)) throw new InvalidDataException(T("The RPU metadata export was not created."));
                var statistics = await L1PlotStatistics.ReadAsync(framesJson, token);
                _runner.Trace?.Invoke("DOLBY VISION L1 STATISTICS", $"Samples: {statistics.SampleCount}; MaxCLL frame: {statistics.MaxCllFrame}; MaxFALL frame: {statistics.MaxFallFrame}");
                await PlotHeaderRenderer.RenderAsync(rawPlot, output, plotTitle ?? Path.GetFileName(input),
                    PlotText.Format("Dolby Vision L1 Plot"), details, token, statistics);
            }
            else
                await AddPlotTitleAsync(rawPlot, output, (plotTitle ?? Path.GetFileName(input)) + " (Dolby Vision L1 Plot)", token);
            outputs.Add(output);
            return outputs;
        }
        finally { TryDeleteDirectory(work); }
    }

    public async Task<string> CreateDolbyVisionL5PlotAsync(string input, string outputPath, CancellationToken token = default)
    {
        using var temp = TempArtifactRegistry.BeginOperation();
        string work = temp.DirectoryPath;
        var streams = await new StreamAnalyzer(_tools, _runner).AnalyzeAsync(input, token);
        if (streams.HevcStreams.Count == 0)
            throw new InvalidDataException(T("No HEVC stream was found for Dolby Vision RPU extraction."));
        string? playlistRpu = await new BluRayPlaylistRpu(_tools, _runner).CreateAsync(input, work, token);
        string rpu = playlistRpu ?? Path.Combine(work, "RPU.bin");
        if (playlistRpu is null) await new RpuExtractor(_tools, _runner).ExtractFromContainerAsync(input,
            streams.IsDualLayer ? streams.EnhancementLayerIndex : streams.BaseLayerIndex,
            rpu, cancellationToken: token, showProgress: true, singleVideo: streams.AllVideoStreams.Count == 1);
        var summary = await new RpuAnalyzer(_tools, _runner).AnalyzeAsync(rpu, token, trackActivity: false);
        string levels = Path.Combine(work, "level5.json");
        var exported = await RunToolAsync("dovi_tool.exe", ["export", "-i", rpu, "-l", "level5=" + levels, "-f", "json"], token);
        EnsureSuccess(exported, "Dolby Vision Level 5 export");
        if (!File.Exists(levels)) throw new InvalidDataException(T("No Level 5 metadata was found in the RPU."));
        string output = Path.GetFullPath(outputPath);
        await L5PlotRenderer.RenderAsync(levels, output, Path.GetFileName(input), summary.FrameCount ?? 0, token);
        return output;
    }
    public async Task<string> CreateSceneCutsTextAsync(string input, string outputPath, CancellationToken token = default,
        bool hdr10Plus = false)
    {
        using var tempOperation = TempArtifactRegistry.BeginOperation();
        string work = tempOperation.DirectoryPath;
        try
        {
            if (hdr10Plus)
            {
                string json;
                using (var timeline = await BluRayPlotTimeline.CreateAsync(input, _tools, _runner, true, token))
                {
                    if (timeline is not null)
                        json = await BluRayHdr10PlusPlot.CreateJsonAsync(timeline, _tools, _runner, work, token);
                    else
                    {
                        var streams = await new StreamAnalyzer(_tools, _runner).AnalyzeAsync(input, token);
                        json = Path.Combine(work, "HDR10Plus.json");
                        await new Hdr10PlusStreamExtractor(_tools, _runner).ExtractAsync(input,
                            streams.BaseLayerIndex, json, token);
                    }
                }
                var cuts = await Hdr10PlusSceneCuts.ReadAsync(json, token);
                string hdrOutput = Path.GetFullPath(outputPath);
                WriteOutput(hdrOutput, string.Join(Environment.NewLine, cuts));
                return hdrOutput;
            }
            string? playlistRpu = await new BluRayPlaylistRpu(_tools, _runner).CreateAsync(input, work, token);
            string rpu = playlistRpu ?? Path.Combine(work, "RPU.bin");
            if (playlistRpu is null)
            {
                var streams = await new StreamAnalyzer(_tools, _runner).AnalyzeAsync(input, token);
                if (streams.HevcStreams.Count == 0)
                    throw new InvalidDataException(T("No HEVC stream was found for Dolby Vision RPU extraction."));
                await new RpuExtractor(_tools, _runner).ExtractFromContainerAsync(input,
                    streams.IsDualLayer ? streams.EnhancementLayerIndex : streams.BaseLayerIndex,
                    rpu, cancellationToken: token, showProgress: true, singleVideo: streams.AllVideoStreams.Count == 1);
            }
            string scenes = Path.Combine(work, "scenes.txt");
            var exported = await RunToolAsync("dovi_tool.exe", new[] { "export", "-i", rpu, "-d", "scenes=" + scenes }, token);
            EnsureSuccess(exported, "Dolby Vision scene cuts export");
            if (!File.Exists(scenes)) throw new InvalidDataException(T("The RPU scene-cut export was not created."));
            var matches = Regex.Matches(await File.ReadAllTextAsync(scenes, token), @"\d+");
            string output = Path.GetFullPath(outputPath);
            WriteOutput(output, string.Join(Environment.NewLine, matches.Select(m => m.Value)));
            return output;
        }
        finally { TryDeleteDirectory(work); }
    }
    public async Task<string> CreateHdr10PlusPlotAsync(string input, string outputPath, CancellationToken token = default, VideoAnalysisResult? video = null, string? generatedJson = null)
    {
        using var tempOperation = TempArtifactRegistry.BeginOperation();
        string work = tempOperation.DirectoryPath;
        try
        {
            if (generatedJson is null)
            {
                using var timeline = await BluRayPlotTimeline.CreateAsync(input, _tools, _runner, true, token);
                if (timeline is not null)
                    generatedJson = await BluRayHdr10PlusPlot.CreateJsonAsync(timeline, _tools, _runner, work, token);
            }
            string json = generatedJson ?? "";
            if (generatedJson is null)
            {
                var streams = await new StreamAnalyzer(_tools, _runner).AnalyzeAsync(input, token);
                var stream = streams.HevcStreams.FirstOrDefault(s => !streams.IsDualLayer || s.Index == streams.BaseLayerIndex)
                    ?? throw new InvalidDataException(T("No HEVC base layer was found for HDR10+ extraction."));
                json = Path.Combine(work, "HDR10Plus.json");
                await new Hdr10PlusStreamExtractor(_tools, _runner).ExtractAsync(input, stream.Index, json, token);
                if (!File.Exists(json)) throw new InvalidDataException(T("No HDR10+ metadata was extracted from this video."));
            }
            string rawPlot = Path.Combine(work, "hdr10plus.png");
            var plotted = await RunToolAsync("hdr10plus_tool.exe", new[] { "plot", json, "-t", "", "-o", rawPlot }, token);
            EnsureSuccess(plotted, "HDR10+ metadata plot");
            if (!File.Exists(rawPlot)) throw new InvalidDataException(T("hdr10plus_tool did not produce a plot."));
            string output = Path.GetFullPath(outputPath);
            if ((AppSettings.LoadModule("Options")["PlotDesign"]?.ToString() ?? "DDVT") == "DDVT")
            {
                var (statistics, frames, scenes) = await L1PlotStatistics.ReadHdr10PlusAsync(json, token);
                string format = T("HDR10+");
                if (video?.HdrFormat.Contains("HDR", StringComparison.OrdinalIgnoreCase) == true)
                    format = "HDR" + " | " + format;
                if (video?.HasDolbyVision == true)
                    format += " | Dolby Vision " + video.DolbyVisionProfile;
                if (!string.IsNullOrWhiteSpace(video?.Resolution) && video.Resolution != "N/A")
                    format += " (" + video.Resolution + ")";
                string mastering = string.Join(" ", new[] { video?.MasteringLuminance, video?.MasteringPrimaries }
                    .Where(v => !string.IsNullOrWhiteSpace(v) && v != "N/A"));
                var details = new List<string>
                {
                    PlotText.Format("Video: {0}", format),
                    PlotText.Format("Frames: {0}, SceneCuts: {1}", frames, scenes),
                    "", "", "",
                    PlotText.Format("Mastering display luminance: {0}", string.IsNullOrEmpty(mastering) ? "N/A" : mastering)
                };
                _runner.Trace?.Invoke("HDR10+ L1 STATISTICS", $"Frames: {frames}; Scenes: {scenes}; MaxCLL frame: {statistics.MaxCllFrame}; MaxFALL frame: {statistics.MaxFallFrame}");
                await PlotHeaderRenderer.RenderAsync(rawPlot, output, Path.GetFileName(input),
                    PlotText.Format("HDR10+ Plot"), details, token, statistics);
            }
            else
                await AddPlotTitleAsync(rawPlot, output, Path.GetFileName(input) + " (HDR10+ Plot)", token);
            return output;
        }
        finally { TryDeleteDirectory(work); }
    }

    public async Task<string> CreateHdrPlotAsync(string input, string outputPath, CancellationToken token = default, VideoAnalysisResult? video = null)
    {
        if (VideoAnalyzer.IsRawElementaryStreamPath(input))
            throw new NotSupportedException(T("HDR plot is unavailable for RAW streams."));
        using var temp = TempArtifactRegistry.BeginOperation();
        string intermediate = Path.Combine(temp.DirectoryPath, "hdr-plot.png");
        string preferred = DDVT.Toolset.Core.Settings.ProcessingSettings.HdrPlotAnalysisMethod;
        bool useCm = preferred == "CmAnalyze";
        bool usedFallback = false;
        using var timeline = await BluRayPlotTimeline.CreateAsync(input, _tools, _runner, false, token);
        async Task<HdrFrameMeasurements> ReadSelectedAsync(string path, int? streamIndex = null, int? expectedFrames = null, Task<HdrFrameMeasurements>? parallelFrames = null)
        {
            if (useCm)
            {
                try
                {
                    var cmFrames = await CmHdrFrameAnalysis.ReadAsync(Path.GetFullPath(path), streamIndex,
                        temp.DirectoryPath, _tools, _runner, token);
                    if (expectedFrames is int count && cmFrames.Frames.Count != count)
                        throw new InvalidDataException("CM Analyze frames could not be aligned with the playlist.");
                    return cmFrames;
                }
                catch (Exception ex) when (ex is not OperationCanceledException && !token.IsCancellationRequested)
                {
                    _runner.Trace?.Invoke("HDR PLOT", "CM Analyze unavailable, using HDR Analyzer: " + ex.Message);
                    useCm = false;
                    usedFallback = true;
                }
            }
            string? analyzer = preferred == "FFmpeg" ? null : _tools.Find("hdr_analyzer_mvp.exe");
            if (analyzer is not null)
            {
                try
                {
                    var probe = await _runner.RunAsync(RequireTool("ffprobe.exe"),
                        ["-v", "error", "-select_streams", "v:0", "-show_entries", "stream=index,color_transfer",
                         "-of", "json", Path.GetFullPath(path)], cancellationToken: token);
                    if (probe.ExitCode != 0) throw new IOException(probe.StandardError);
                    using var json = JsonDocument.Parse(probe.StandardOutput);
                    var streams = json.RootElement.GetProperty("streams");
                    if (streams.GetArrayLength() == 0 || !streams[0].TryGetProperty("color_transfer", out var transfer) ||
                        transfer.GetString() != "smpte2084" ||
                        (streamIndex is int index && streams[0].GetProperty("index").GetInt32() != index))
                        throw new InvalidDataException("HDR-Analyze cannot measure the requested stream.");
                    string output = Path.Combine(temp.DirectoryPath, "hdr-" + Guid.NewGuid().ToString("N") + ".bin");
                    List<string> args = ["--input", Path.GetFullPath(path), "--output", output, "--transfer", "pq",
                        "--no-crop", "--downscale", "1", "--disable-optimizer", "--peak-source", "max", "--hist-bin-ema-beta", "0"];
                    args.AddRange(["--hwaccel", "cuda"]);
                    var result = await _runner.RunAsync(analyzer, args, cancellationToken: token, captureTerminal: true);
                    if (result.ExitCode != 0 && !token.IsCancellationRequested)
                    {
                        args.RemoveRange(args.Count - 2, 2);
                        result = await _runner.RunAsync(analyzer, args, cancellationToken: token, captureTerminal: true);
                    }
                    if (result.ExitCode != 0) throw new IOException(result.StandardError);
                    var frames = await HdrFrameMeasurements.ReadAnalyzerSidecarAsync(output + ".l1.json", token);
                    if (expectedFrames is int count && frames.Frames.Count != count)
                        throw new InvalidDataException("HDR-Analyze frames could not be aligned with the playlist.");
                    _runner.Trace?.Invoke("HDR PLOT", "HDR-Analyze frame luminance measurements");
                    return frames with { UsedFallback = usedFallback };
                }
                catch (Exception ex) when (ex is not OperationCanceledException && !token.IsCancellationRequested)
                {
                    _runner.Trace?.Invoke("HDR PLOT", "HDR-Analyze unavailable, using FFmpeg: " + ex.Message);
                }
            }
            if (parallelFrames is not null) return (await parallelFrames) with { UsedFallback = true };
            var ffmpegFrames = await HdrFrameMeasurements.ReadAsync(_runner, RequireTool("ffprobe.exe"),
                RequireTool("ffmpeg.exe"), Path.GetFullPath(path), token, streamIndex,
                DDVT.Toolset.Core.Settings.ProcessingSettings.HdrPlotLegacyComparison);
            return ffmpegFrames with { UsedFallback = usedFallback || preferred != "FFmpeg" };
        }
        async Task<HdrFrameMeasurements> ReadLuminanceAsync(string path, int? streamIndex = null, int? expectedFrames = null)
        {
            bool legacy = DDVT.Toolset.Core.Settings.ProcessingSettings.HdrPlotLegacyComparison;
            bool extra = DDVT.Toolset.Core.Settings.ProcessingSettings.HdrPlotPixelPeak || legacy;
            if (!extra || preferred == "FFmpeg")
                return await ReadSelectedAsync(path, streamIndex, expectedFrames);

            // Start the independent FFmpeg pass immediately. Reuse it if the
            // preferred analyzer falls back to FFmpeg.
            var parallelFrames = HdrFrameMeasurements.ReadAsync(_runner, RequireTool("ffprobe.exe"),
                RequireTool("ffmpeg.exe"), Path.GetFullPath(path), token, streamIndex, legacy);
            var selectedTask = ReadSelectedAsync(path, streamIndex, expectedFrames, parallelFrames);
            await Task.WhenAll(selectedTask, parallelFrames);
            var selected = await selectedTask;
            if (selected.Backend == HdrAnalysisBackend.Ffmpeg) return selected;
            var peaks = await parallelFrames;
            if (peaks.Frames.Count != selected.Frames.Count)
                throw new InvalidDataException(T("HDR pixel peaks could not be aligned with the video frames."));
            return selected with { Frames = selected.Frames.Select((frame, i) => frame with
            { Peak = peaks.Frames[i].Peak, LegacyAverage = peaks.Frames[i].LegacyAverage }).ToArray() };
        }
        async Task<HdrFrameMeasurements> ReadAllAsync()
        {
            if (timeline is null) return await ReadLuminanceAsync(input);
            var frames = new List<HdrFrame>();
            var clips = new Dictionary<(string Path, int StreamIndex), HdrFrameMeasurements>();
            foreach (var part in timeline.Parts)
            {
                token.ThrowIfCancellationRequested();
                var key = (part.Path, part.StreamIndex);
                if (!clips.TryGetValue(key, out var clip))
                {
                    clip = await ReadLuminanceAsync(part.Path, part.StreamIndex, part.FrameCount);
                    clips.Add(key, clip);
                }
                if (clip.Frames.Count != part.FrameCount)
                    throw new InvalidDataException(T("The Blu-ray playlist metadata could not be aligned with the video frames."));
                frames.AddRange(clip.Frames.Skip(part.First).Take(part.End - part.First));
            }
            return new HdrFrameMeasurements(frames)
            {
                UsedFallback = usedFallback || clips.Values.Any(c => c.UsedFallback),
                Backend = useCm ? HdrAnalysisBackend.CmAnalyze :
                    clips.Values.Select(c => c.Backend).Distinct().Count() == 1
                        ? clips.Values.First().Backend : HdrAnalysisBackend.Mixed
            };
        }
        HdrFrameMeasurements measurements;
        try { measurements = await ReadAllAsync(); }
        catch (Exception ex) when (useCm && ex is not OperationCanceledException && !token.IsCancellationRequested)
        {
            _runner.Trace?.Invoke("HDR PLOT", "CM Analyze unavailable, using HDR Analyzer: " + ex.Message);
            useCm = false;
            usedFallback = true;
            measurements = await ReadAllAsync();
        }
        var details = new List<string>
        {
            PlotText.Format("Video: {0}", video?.Resolution is { Length: > 0 } resolution ? resolution : "HDR"),
            PlotText.Format("Frames: {0}", measurements.Frames.Count),
            PlotText.Format("Analysis tool: {0}", measurements.BackendLabel + (measurements.UsedFallback ? " (fallback)" : "")),
            PlotText.Format("Measurement: {0}", measurements.Backend == HdrAnalysisBackend.CmAnalyze
                ? "HDR10 BDA MaxFALL per frame" : "Linear luminance per frame"),
            DDVT.Toolset.Core.Settings.ProcessingSettings.HdrPlotLegacyComparison ? "MaxRGB average: FFmpeg, PQ decoded" :
                DDVT.Toolset.Core.Settings.ProcessingSettings.HdrPlotPixelPeak ? "Pixel peak: FFmpeg linear luminance" : "",
            PlotText.Format("Mastering display luminance: {0}", video?.MasteringLuminance ?? "N/A")
        };
        await HdrPlotRenderer.RenderAsync(measurements, intermediate, Path.GetFullPath(outputPath),
            Path.GetFileName(input), details, token);
        return Path.GetFullPath(outputPath);
    }
    private static Task AddPlotTitleAsync(string source, string destination, string title, CancellationToken token) =>
        PlotHeaderRenderer.RenderAsync(source, destination, title, null, null, token);
    private Task<ProcessResult> RunToolAsync(string executable, IEnumerable<string> args, CancellationToken token) =>
        _runner.RunAsync(RequireTool(executable), args, cancellationToken: token);

    private string RequireTool(string name, string? fallbackRelative = null)
    {
        string? found = _tools.Find(name);
        if (found is null && fallbackRelative is not null)
        {
            string candidate = Path.Combine(_tools.ToolsRoot, fallbackRelative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) found = candidate;
        }
        return found ?? throw new FileNotFoundException(T("Required tool '{0}' was not found in the tools folder.", name), _tools.ToolsRoot);
    }

    private static void WriteOutput(string path, string content) =>
        File.WriteAllText(path, content, new UTF8Encoding(false));

    private static void EnsureSuccess(ProcessResult result, string operation)
    {
        if (result.ExitCode != 0)
            throw new InvalidOperationException(T("{0} failed (exit code {1}): {2}", operation, result.ExitCode, result.StandardError.Trim()));
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }
}

using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using System.Text.Json;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Extracts RPU data from elementary HEVC files or container streams without a shell pipeline.</summary>
public sealed class RpuExtractor
{
    private readonly ToolLocator _tools;
    private readonly ProcessRunner _processes;

    public RpuExtractor(ToolLocator tools, ProcessRunner processes)
    {
        _tools = tools;
        _processes = processes;
    }

    /// <summary>Matches the legacy: dovi_tool [mode] extract-rpu [options] input -o output.</summary>
    public async Task<string> ExtractFromHevcAsync(string hevcPath, string outputRpuPath,
        int? conversionMode = null, bool crop = false, CancellationToken cancellationToken = default,
        bool captureTerminal = false, int? matroskaTrackNumber = null)
    {
        await SessionExtractionCache.CopyOrCreateAsync(hevcPath,
            $"rpu:{conversionMode ?? 0}:{crop}:{matroskaTrackNumber?.ToString() ?? "default"}", outputRpuPath,
            async (target, ct) => { await ExtractFromHevcCoreAsync(hevcPath, target, conversionMode, crop, ct, captureTerminal, matroskaTrackNumber); },
            cancellationToken);
        return ValidateOutput(outputRpuPath);
    }

    private async Task<string> ExtractFromHevcCoreAsync(string hevcPath, string outputRpuPath,
        int? conversionMode = null, bool crop = false, CancellationToken cancellationToken = default,
        bool captureTerminal = false, int? matroskaTrackNumber = null)
    {
        EnsureInput(hevcPath);
        if ((conversionMode is null or 0) && !crop && matroskaTrackNumber is null &&
            Path.GetExtension(hevcPath).ToLowerInvariant() is ".hevc" or ".h265" or ".265")
        {
            string? cached = await SessionRawRpuCache.FindAsync(hevcPath, cancellationToken);
            if (cached is not null)
            {
                PrepareOutput(outputRpuPath);
                File.Copy(cached, Path.GetFullPath(outputRpuPath), overwrite: true);
                return ValidateOutput(outputRpuPath);
            }
        }
        var dovi = RequireTool("dovi_tool.exe");
        PrepareOutput(outputRpuPath);
        var args = new List<string>();
        if (conversionMode.HasValue) { args.Add("-m"); args.Add(conversionMode.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        if (crop) args.Add("-c");
        args.Add("extract-rpu");
        if (matroskaTrackNumber is int track)
        {
            args.Add("-t");
            args.Add(track.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        args.Add(Path.GetFullPath(hevcPath));
        args.Add("-o");
        args.Add(Path.GetFullPath(outputRpuPath));

        var result = await _processes.RunAsync(dovi, args, Path.GetDirectoryName(Path.GetFullPath(hevcPath)),
            cancellationToken, captureTerminal);
        EnsureSuccess(result, "dovi_tool extract-rpu");
        return ValidateOutput(outputRpuPath);
    }

    /// <summary>
    /// Pipes the FFmpeg HEVC bitstream into dovi_tool extract-rpu -o output -.
    /// streamIndex is the absolute FFprobe stream index used by FFmpeg's -map 0:index.
    /// </summary>
    public async Task<string> ExtractFromContainerAsync(string mediaPath, int? streamIndex, string outputRpuPath,
        int? conversionMode = null, bool crop = false, bool firstSecondOnly = false,
        CancellationToken cancellationToken = default, bool showProgress = false, bool singleVideo = false,
        bool allowNativeFallback = true)
    {
        if (firstSecondOnly)
            return await ExtractFromContainerCoreAsync(mediaPath, streamIndex, outputRpuPath, conversionMode, crop,
                firstSecondOnly, cancellationToken, showProgress, singleVideo, allowNativeFallback);
        await SessionExtractionCache.CopyOrCreateAsync(mediaPath,
            $"container-rpu:{streamIndex?.ToString() ?? "auto"}:{conversionMode ?? 0}:{crop}:{singleVideo}", outputRpuPath,
            async (target, ct) => { await ExtractFromContainerCoreAsync(mediaPath, streamIndex, target, conversionMode,
                crop, firstSecondOnly, ct, showProgress, singleVideo, allowNativeFallback); }, cancellationToken);
        return ValidateOutput(outputRpuPath);
    }

    private async Task<string> ExtractFromContainerCoreAsync(string mediaPath, int? streamIndex, string outputRpuPath,
        int? conversionMode = null, bool crop = false, bool firstSecondOnly = false,
        CancellationToken cancellationToken = default, bool showProgress = false, bool singleVideo = false,
        bool allowNativeFallback = true)
    {
        EnsureInput(mediaPath);
        if (streamIndex < 0) throw new ArgumentOutOfRangeException(nameof(streamIndex));
        var candidates = await RpuStreamDetector.FindAsync(mediaPath, _tools, _processes, cancellationToken);
        if (candidates.Length == 1) streamIndex = candidates[0];
        else if (candidates.Length > 1 && (!streamIndex.HasValue || !candidates.Contains(streamIndex.Value)))
            throw new InvalidDataException(T("Select the video stream containing the RPU to read."));
        else if (candidates.Length == 0)
            throw new InvalidDataException(T("No Dolby Vision RPU detected."));
        string extension = Path.GetExtension(mediaPath).ToLowerInvariant();
        if (!firstSecondOnly && extension == ".mkv")
        {
            try
            {
                int? track = singleVideo || streamIndex is null ? null :
                    await ResolveMatroskaTrackNumberAsync(mediaPath, streamIndex.Value, cancellationToken);
                return await ExtractFromHevcCoreAsync(mediaPath, outputRpuPath, conversionMode, crop,
                    cancellationToken, captureTerminal: showProgress || _processes.CaptureFileToolProgress,
                    matroskaTrackNumber: track);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
        try
        {
        var ffmpeg = RequireTool("ffmpeg.exe");
        var dovi = RequireTool("dovi_tool.exe");
        PrepareOutput(outputRpuPath);

        var map = streamIndex.HasValue ? $"0:{streamIndex}" : "0:v:0";
        var ffmpegArgs = showProgress
            ? new List<string> { "-hide_banner", "-nostats", "-stats_period", "0.2", "-progress", "pipe:2", "-i", Path.GetFullPath(mediaPath), "-map", map, "-c:v", "copy" }
            : new List<string> { "-loglevel", "error", "-i", Path.GetFullPath(mediaPath), "-map", map, "-c:v", "copy" };
        if (firstSecondOnly) { ffmpegArgs.Add("-to"); ffmpegArgs.Add("1"); }
        ffmpegArgs.AddRange(new[] { "-bsf:v", "hevc_mp4toannexb", "-f", "hevc", "-" });

        var doviArgs = new List<string>();
        if (conversionMode.HasValue) { doviArgs.Add("-m"); doviArgs.Add(conversionMode.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        if (crop) doviArgs.Add("-c");
        doviArgs.AddRange(new[] { "extract-rpu", "-o", Path.GetFullPath(outputRpuPath), "-" });

        var result = await _processes.RunPipelineAsync(ffmpeg, ffmpegArgs, dovi, doviArgs,
            Path.GetDirectoryName(Path.GetFullPath(mediaPath)), cancellationToken);
        if (result.Producer.ExitCode != 0)
            throw new InvalidOperationException(T("FFmpeg stream extraction failed with exit code {0}: {1}", result.Producer.ExitCode, result.Producer.StandardError));
        EnsureSuccess(result.Consumer, "dovi_tool extract-rpu");
        return ValidateOutput(outputRpuPath);
        }
        catch (Exception ex) when (allowNativeFallback && !firstSecondOnly &&
            extension is (".mkv" or ".mp4" or ".m4v" or ".mov") &&
            ex is (IOException or InvalidDataException or InvalidOperationException))
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var operation = TempArtifactRegistry.BeginOperation();
            string stream = Path.Combine(operation.DirectoryPath, "rpu-source.hevc");
            await new ContainerStreamExtractor(_tools, _processes).ExtractVideoAsync(mediaPath, streamIndex, stream, cancellationToken);
            return await ExtractFromHevcAsync(stream, outputRpuPath, conversionMode, crop, cancellationToken,
                captureTerminal: showProgress || _processes.CaptureFileToolProgress);
        }
    }

    private async Task<int> ResolveMatroskaTrackNumberAsync(string input, int streamIndex, CancellationToken token)
    {
        var probe = await _processes.RunAsync(RequireTool("ffprobe.exe"),
            ["-v", "error", "-show_entries", "stream=index,codec_type:stream_disposition=attached_pic", "-of", "json", input], cancellationToken: token);
        var identify = await _processes.RunAsync(RequireTool("mkvmerge.exe"), ["-J", input], cancellationToken: token);
        if (probe.ExitCode != 0 || identify.ExitCode != 0) throw new InvalidDataException();
        try
        {
            using var streams = JsonDocument.Parse(probe.StandardOutput);
            using var tracks = JsonDocument.Parse(identify.StandardOutput);
            var videoStreams = streams.RootElement.GetProperty("streams").EnumerateArray()
                .Where(s => s.GetProperty("codec_type").GetString() == "video" &&
                    !(s.TryGetProperty("disposition", out var d) && d.TryGetProperty("attached_pic", out var a) && a.GetInt32() == 1))
                .OrderBy(s => s.GetProperty("index").GetInt32()).ToArray();
            var videoTracks = tracks.RootElement.GetProperty("tracks").EnumerateArray()
                .Where(t => t.GetProperty("type").GetString() == "video")
                .OrderBy(t => t.GetProperty("id").GetInt32()).ToArray();
            int ordinal = Array.FindIndex(videoStreams, s => s.GetProperty("index").GetInt32() == streamIndex);
            if (ordinal < 0 || videoStreams.Length != videoTracks.Length) throw new InvalidDataException();
            return videoTracks[ordinal].GetProperty("properties").GetProperty("number").GetInt32();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException(null, ex);
        }
    }

    private string RequireTool(string name) => _tools.Find(name)
        ?? throw new FileNotFoundException(T("Required external tool '{0}' was not found in the tools directory.", name));

    private static void EnsureInput(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException(T("An input path is required."), nameof(path));
        if (!File.Exists(path)) throw new FileNotFoundException(T("Input file not found."), path);
    }

    private static void PrepareOutput(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        if (File.Exists(fullPath)) File.Delete(fullPath);
    }

    private static string ValidateOutput(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath) || new FileInfo(fullPath).Length == 0)
            throw new InvalidDataException(T("dovi_tool did not produce a non-empty RPU output file."));
        return fullPath;
    }

    private static void EnsureSuccess(ProcessResult result, string operation)
    {
        if (result.ExitCode != 0)
            throw new InvalidDataException(T("The Dolby Vision RPU could not be extracted from this file."));
    }
}

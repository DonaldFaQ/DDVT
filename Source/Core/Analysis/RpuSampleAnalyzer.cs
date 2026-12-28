using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>
/// Extracts Dolby Vision metadata from one container video frame.
/// Raw HEVC streams are scanned completely for the actual RPU frame count.
/// </summary>
public sealed class RpuSampleAnalyzer
{
    private readonly ToolLocator _tools;
    private readonly ProcessRunner _runner;
    private readonly RpuAnalyzer _rpuAnalyzer;

    public RpuSampleAnalyzer(ToolLocator tools, ProcessRunner runner)
    {
        _tools = tools;
        _runner = runner;
        _rpuAnalyzer = new RpuAnalyzer(tools, runner);
    }

    public async Task<(RpuAnalysis? Analysis, string Status)> AnalyzeAsync(
        string videoPath, CancellationToken cancellationToken = default, int? videoStreamIndex = null,
        Action<string>? status = null, AnalysisDebugLog? debugLog = null, bool rpuExpected = false, bool singleVideo = false)
    {
        using var silentRpuAnalysis = _runner.SuppressLogging();
        var dovi = _tools.Find("dovi_tool.exe")
            ?? throw new FileNotFoundException(T("dovi_tool.exe is missing from the tools folder."));

        using var tempOperation = TempArtifactRegistry.BeginOperation();
        var temp = tempOperation.DirectoryPath;
        Directory.CreateDirectory(temp);
        try
        {
            var sampleRpu = Path.Combine(temp, "RPU.bin");

            string statusPrefix = "RPU_SAMPLE|";
            status?.Invoke(statusPrefix + "START");
            string pipelineFailure = string.Empty;
            string extension = Path.GetExtension(videoPath).ToLowerInvariant();
            if (extension is ".hevc" or ".h265" or ".265")
            {
                var cached = await SessionRawRpuCache.GetOrExtractAsync(videoPath, dovi, _runner, cancellationToken);
                if (cached.Path is not null) sampleRpu = cached.Path;
                else if (rpuExpected) pipelineFailure = CompactError(cached.Error);
            }
            else
            {
                var ffmpeg = _tools.Find("ffmpeg.exe")
                    ?? throw new FileNotFoundException(T("ffmpeg.exe is missing from the tools folder."));
                var attempt = await ExtractRpuPipelineAsync(ffmpeg, dovi, videoPath, sampleRpu, cancellationToken, videoStreamIndex);
                if (attempt.Producer.ExitCode != 0 || attempt.Consumer.ExitCode != 0) TryDelete(sampleRpu);
                if (!HasRpu(sampleRpu) && rpuExpected) pipelineFailure = DescribePipelineFailure(attempt);
            }
            status?.Invoke(statusPrefix + "EXTRACTED");

            if (!HasRpu(sampleRpu))
            {
                bool absent = !rpuExpected;
                string failure = absent
                    ? T("No Dolby Vision RPU detected.")
                    : T("Could not extract RPU. ") + pipelineFailure;
                status?.Invoke(statusPrefix + (absent ? "ABSENT" : "FAILED"));
                return (null, failure);
            }

            status?.Invoke(statusPrefix + "ANALYZING");
            var analysis = await _rpuAnalyzer.AnalyzeAsync(sampleRpu, cancellationToken, trackActivity: false);
            status?.Invoke(statusPrefix + "DONE");
            return (analysis, string.Empty);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch { }
        }
    }

    private async Task<(ProcessResult Producer, ProcessResult Consumer)> ExtractRpuPipelineAsync(
        string ffmpeg, string dovi, string input, string output,
        CancellationToken token, int? videoStreamIndex)
    {
        var ffmpegArgs = new List<string>
        {
            "-loglevel", "panic", "-i", Path.GetFullPath(input), "-c:v", "copy"
        };

        ffmpegArgs.AddRange(new[] { "-frames:v", "1" });
        if (videoStreamIndex.HasValue)
            ffmpegArgs.AddRange(new[] { "-map", $"0:{videoStreamIndex.Value}" });
        ffmpegArgs.AddRange(new[] { "-bsf:v", "hevc_mp4toannexb", "-f", "hevc", "-" });

        var doviArgs = new[] { "extract-rpu", "-o", Path.GetFullPath(output), "-" };
        return await _runner.RunPipelineAsync(ffmpeg, ffmpegArgs, dovi, doviArgs,
            Path.GetDirectoryName(Path.GetFullPath(input)), token);
    }

    private static bool HasRpu(string path) =>
        File.Exists(path) && new FileInfo(path).Length > 0;

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }

    private static string DescribePipelineFailure((ProcessResult Producer, ProcessResult Consumer) result)
    {
        var producer = CompactError(result.Producer.StandardError);
        var consumer = CompactError(result.Consumer.StandardError);
        return T("FFmpeg exit {0}{1}; dovi_tool exit {2}{3}", result.Producer.ExitCode, producer, result.Consumer.ExitCode, consumer);
    }

    private static string CompactError(string value)
    {
        var line = value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return string.IsNullOrWhiteSpace(line) ? string.Empty : " (" + line.Trim() + ")";
    }
}

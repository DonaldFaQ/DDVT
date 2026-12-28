using System.Collections.Concurrent;
using System.Globalization;
using DDVT.Toolset.Core.Media;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Confirms RPU payloads per HEVC stream rather than assuming the first video track.</summary>
internal static class RpuStreamDetector
{
    private static readonly ConcurrentDictionary<(string Path, long Length, long Modified), int[]> Cache = new();

    internal static async Task<int[]> FindAsync(string input, ToolLocator tools, ProcessRunner runner,
        CancellationToken token)
    {
        var file = new FileInfo(input);
        var key = (file.FullName.ToUpperInvariant(), file.Length, file.LastWriteTimeUtc.Ticks);
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var layout = await new StreamAnalyzer(tools, runner).AnalyzeAsync(input, token);
        if (layout.MediaInfoVideoTracksAvailable && !layout.MediaInfoReportsDolbyVision)
        {
            Cache[key] = [];
            return [];
        }
        string ffmpeg = tools.Find("ffmpeg.exe") ?? throw new FileNotFoundException(T("Required external tool '{0}' was not found in the tools directory.", "ffmpeg.exe"));
        string dovi = tools.Find("dovi_tool.exe") ?? throw new FileNotFoundException(T("dovi_tool.exe is missing from the tools folder."));
        using var temp = TempArtifactRegistry.BeginOperation();
        using var silent = runner.SuppressLogging();
        // The short probes are separate from the actual extraction. Their
        // probe output must not update the caller's progress badge.
        var probeRunner = new ProcessRunner(runner.DebugLog) { Trace = runner.Trace };
        using var silentProbe = probeRunner.SuppressLogging();
        var found = new List<int>();
        var preferred = layout.HevcStreams.Where(s => layout.RpuCandidateIndices.Contains(s.Index)).ToArray();
        var remaining = layout.HevcStreams.Except(preferred).ToArray();
        foreach (var group in new[] { preferred, remaining })
        {
            foreach (var stream in group)
            {
                token.ThrowIfCancellationRequested();
                // Keep the longer probe for streams without a first-frame RPU.
                foreach (int limit in new[] { 1, 24 })
                {
                    string output = Path.Combine(temp.DirectoryPath,
                        $"rpu-{stream.Index.ToString(CultureInfo.InvariantCulture)}-{limit}.bin");
                    var result = await probeRunner.RunPipelineAsync(ffmpeg,
                        ["-v", "error", "-i", file.FullName, "-map", "0:" + stream.Index.ToString(CultureInfo.InvariantCulture),
                         "-frames:v", limit.ToString(CultureInfo.InvariantCulture), "-c:v", "copy",
                         "-bsf:v", "hevc_mp4toannexb", "-f", "hevc", "-"],
                        dovi, ["extract-rpu", "-o", output, "-"], file.DirectoryName, token);
                    if (result.Producer.ExitCode != 0 || result.Consumer.ExitCode != 0 ||
                        !File.Exists(output) || new FileInfo(output).Length == 0) continue;
                    found.Add(stream.Index);
                    break;
                }
            }
            // MediaInfo identified these tracks and the payload check confirmed
            // them. Avoid probing unrelated video streams in that case.
            if (found.Count > 0) break;
        }
        var answer = found.ToArray();
        Cache[key] = answer;
        return answer;
    }
}

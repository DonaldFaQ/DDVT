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
        string ffmpeg = tools.Find("ffmpeg.exe") ?? throw new FileNotFoundException(T("Required external tool '{0}' was not found in the tools directory.", "ffmpeg.exe"));
        string dovi = tools.Find("dovi_tool.exe") ?? throw new FileNotFoundException(T("dovi_tool.exe is missing from the tools folder."));
        using var temp = TempArtifactRegistry.BeginOperation();
        using var silent = runner.SuppressLogging();
        var found = new List<int>();
        foreach (var stream in layout.HevcStreams)
        {
            token.ThrowIfCancellationRequested();
            string output = Path.Combine(temp.DirectoryPath, "rpu-" + stream.Index.ToString(CultureInfo.InvariantCulture) + ".bin");
            var result = await runner.RunPipelineAsync(ffmpeg,
                ["-v", "error", "-i", file.FullName, "-map", "0:" + stream.Index.ToString(CultureInfo.InvariantCulture),
                 "-frames:v", "24", "-c:v", "copy", "-bsf:v", "hevc_mp4toannexb", "-f", "hevc", "-"],
                dovi, ["extract-rpu", "-o", output, "-"], file.DirectoryName, token);
            if (result.Producer.ExitCode == 0 && result.Consumer.ExitCode == 0 &&
                File.Exists(output) && new FileInfo(output).Length > 0) found.Add(stream.Index);
        }
        var answer = found.ToArray();
        Cache[key] = answer;
        return answer;
    }
}

using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

internal static class FfmpegVideoTunnel
{
    public static async Task RunAsync(ToolLocator tools, ProcessRunner runner, string input, int? streamIndex,
        string consumer, IEnumerable<string> arguments, string? workingDirectory, CancellationToken token)
    {
        string Need(string name) => tools.Find(name)
            ?? throw new FileNotFoundException(T("Required tool '{0}' was not found in the tools folder.", name));
        string map = streamIndex.HasValue ? $"0:{streamIndex}" : "0:v:0";
        string[] ffmpeg = [.. runner.FfmpegProgressArguments, "-nostdin", "-v", "error", "-i", input,
            "-map", map, "-c:v", "copy", "-bsf:v", "hevc_mp4toannexb", "-f", "hevc", "-"];
        var result = await runner.RunPipelineAsync(Need("ffmpeg.exe"), ffmpeg, Need(consumer), arguments, workingDirectory, token);
        if (result.Producer.ExitCode != 0 || result.Consumer.ExitCode != 0)
            throw new IOException(T("{0} failed (exit {1}).\n{2}\n{3}", consumer, result.Consumer.ExitCode,
                result.Producer.StandardError, result.Consumer.StandardError));
    }
}

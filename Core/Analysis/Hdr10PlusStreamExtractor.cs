using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Extracts HDR10+ from the selected video track.</summary>
internal sealed class Hdr10PlusStreamExtractor(ToolLocator tools, ProcessRunner runner)
{
    public async Task ExtractAsync(string input, int? streamIndex, string output, CancellationToken token,
        bool preferFfmpegTunneling = false, Action? onContainerFallback = null)
    {
        string Need(string name) => tools.Find(name) ?? throw new FileNotFoundException(
            T("Required tool '{0}' is missing from the tools folder.", name));
        string hdr = Need("hdr10plus_tool.exe");
        string extension = Path.GetExtension(input).ToLowerInvariant();
        async Task Run(string path)
        {
            await runner.RunRequiredAsync(hdr, ["extract", "-o", output, path],
                _ => new InvalidDataException(T("The file could not be recognized as HDR10+ JSON.")), cancellationToken: token);
            if (!File.Exists(output) || new FileInfo(output).Length == 0)
                throw new InvalidDataException(T("The file could not be recognized as HDR10+ JSON."));
        }
        if (extension is ".hevc" or ".h265" or ".265") { await Run(input); return; }
        async Task Tunnel(string destination)
        {
            string map = streamIndex.HasValue ? $"0:{streamIndex}" : "0:v:0";
            var result = await runner.RunPipelineAsync(Need("ffmpeg.exe"),
                [.. runner.FfmpegProgressArguments, "-nostdin", "-v", "error", "-i", input, "-map", map,
                 "-c:v", "copy", "-bsf:v", "hevc_mp4toannexb", "-f", "hevc", "-"],
                hdr, ["extract", "-o", destination, "-"], Path.GetDirectoryName(Path.GetFullPath(input)), token);
            if (result.Producer.ExitCode != 0 || result.Consumer.ExitCode != 0 ||
                !File.Exists(destination) || new FileInfo(destination).Length == 0)
                throw new InvalidDataException(T("The file could not be recognized as HDR10+ JSON."));
        }
        if (preferFfmpegTunneling)
        {
            using var attempt = TempArtifactRegistry.BeginOperation();
            string temporaryJson = Path.Combine(attempt.DirectoryPath, "hdr-tunnel.json");
            try
            {
                await Tunnel(temporaryJson);
                File.Move(temporaryJson, output, overwrite: true);
                return;
            }
            catch (Exception ex) when (extension is (".mkv" or ".mp4" or ".m4v" or ".mov") &&
                ex is (IOException or InvalidOperationException))
            {
                token.ThrowIfCancellationRequested();
                // Fall back to the container's native extractor if tunneling fails.
            }
        }
        if (extension is ".mkv" or ".mp4" or ".m4v" or ".mov")
        {
            onContainerFallback?.Invoke();
            using var operation = TempArtifactRegistry.BeginOperation();
            string stream = Path.Combine(operation.DirectoryPath, "hdr-source.hevc");
            await new ContainerStreamExtractor(tools, runner).ExtractVideoAsync(input, streamIndex, stream, token);
            await Run(stream);
            return;
        }
        await Tunnel(output);
    }
}

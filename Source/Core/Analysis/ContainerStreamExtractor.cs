using System.Globalization;
using System.Text.Json;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Extracts complete container tracks using the container's native tool.</summary>
public sealed class ContainerStreamExtractor(ToolLocator tools, ProcessRunner runner)
{
    public Task ExtractVideoAsync(string input, int? streamIndex, string output, CancellationToken token) =>
        SessionExtractionCache.CopyOrCreateAsync(input, "video:" + (streamIndex?.ToString() ?? "first"), output,
            (target, ct) => ExtractVideoCoreAsync(input, streamIndex, target, ct), token, large: true);

    private async Task ExtractVideoCoreAsync(string input, int? streamIndex, string output, CancellationToken token)
    {
        string Need(string name) => tools.Find(name)
            ?? throw new FileNotFoundException(T("Required tool '{0}' is missing from the tools folder.", name));
        async Task<string> Run(string name, string[] args, string? workingDirectory = null)
        {
            var result = await runner.RunAsync(Need(name), args, workingDirectory, token);
            if (result.ExitCode != 0)
                throw new InvalidOperationException(T("{0} failed (exit {1}).\n{2}\n{3}", name, result.ExitCode, result.StandardError, result.StandardOutput));
            return result.StandardOutput;
        }

        input = Path.GetFullPath(input);
        output = Path.GetFullPath(output);
        string ext = Path.GetExtension(input).ToLowerInvariant();
        if (ext == ".m2ts" && BluRayPlaylists.IsBluRayInput(input))
        {
            string map = streamIndex.HasValue ? $"0:{streamIndex}" : "0:v:0";
            await Run("ffmpeg.exe", [.. runner.FfmpegProgressArguments, "-nostdin", "-v", "error", "-i", input, "-map", map,
                "-c:v", "copy", "-f", "hevc", output]);
            if (!File.Exists(output) || new FileInfo(output).Length == 0)
                throw new InvalidDataException(T("No HEVC/H.265 video stream found in the input container."));
            return;
        }
        using var probe = JsonDocument.Parse(await Run("ffprobe.exe",
            ["-v", "error", "-show_entries", "stream=index,id,codec_type", "-of", "json", input]));
        var videos = probe.RootElement.GetProperty("streams").EnumerateArray()
            .Where(s => s.TryGetProperty("codec_type", out var type) && type.GetString() == "video")
            .OrderBy(s => s.GetProperty("index").GetInt32()).ToArray();
        int ordinal = Array.FindIndex(videos, s => !streamIndex.HasValue || s.GetProperty("index").GetInt32() == streamIndex);
        if (ordinal < 0) throw new InvalidDataException(T("No HEVC/H.265 video stream found in the input container."));

        if (ext == ".mkv")
        {
            using var identify = JsonDocument.Parse(await Run("mkvmerge.exe", ["-J", input]));
            var tracks = identify.RootElement.GetProperty("tracks").EnumerateArray()
                .Where(t => t.GetProperty("type").GetString() == "video").ToArray();
            if (ordinal >= tracks.Length) throw new InvalidDataException(T("No HEVC/H.265 video stream found in the input container."));
            int trackId = tracks[ordinal].GetProperty("id").GetInt32();
            await Run("mkvextract.exe", [input, "tracks", $"{trackId}:{output}"]);
        }
        else if (ext is ".mp4" or ".m4v" or ".mov")
        {
            var track = videos[ordinal];
            string? idText = track.TryGetProperty("id", out var id) ? id.ToString() : null;
            bool parsed = idText is not null && (idText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? int.TryParse(idText[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)
                : int.TryParse(idText, out _));
            if (!parsed) throw new InvalidDataException(T("No HEVC/H.265 video stream found in the input container."));
            int trackId = idText!.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? int.Parse(idText[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : int.Parse(idText, CultureInfo.InvariantCulture);
            // GPAC interprets colons in the track specification. Use a relative
            // filename to avoid treating a Windows drive letter as an option.
            await Run("mp4box.exe", ["-raw", $"{trackId}:output={Path.GetFileName(output)}", input],
                Path.GetDirectoryName(output));
        }
        else throw new NotSupportedException(T("Please select a supported input ({0}).", "HEVC · MKV / MP4 / M2TS / HEVC / H265 / RPU BIN"));
        if (!File.Exists(output) || new FileInfo(output).Length == 0)
            throw new InvalidDataException(T("No HEVC/H.265 video stream found in the input container."));
    }
}

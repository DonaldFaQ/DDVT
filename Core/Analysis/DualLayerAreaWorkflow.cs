using System.Globalization;
using System.Text.Json;
using DDVT.Toolset.Core.Media;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Edits the enhancement layer while retaining the base layer and other tracks.</summary>
public sealed class DualLayerAreaWorkflow(ToolLocator tools, ProcessRunner runner)
{
    public async Task RunAsync(string input, string output, StreamAnalysisResult layout, ActiveArea? area,
        bool overwrite, CancellationToken token, int delay = 0)
    {
        string Need(string name) => tools.Find(name) ?? throw new FileNotFoundException(
            T("Required tool '{0}' is missing from the tools folder.", name));
        async Task<string> Run(string name, params string[] args)
        {
            var result = await runner.RunAsync(Need(name), args, cancellationToken: token);
            if (result.ExitCode != 0)
                throw new InvalidOperationException(T("{0} failed (exit {1}).\n{2}\n{3}",
                    name, result.ExitCode, result.StandardError, result.StandardOutput));
            return result.StandardOutput;
        }
        if (string.Equals(Path.GetFullPath(input), Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(T("Output must not overwrite the source video."));
        using var operation = TempArtifactRegistry.BeginOperation();
        string temp = operation.DirectoryPath;
        string el = Path.Combine(temp, "el.hevc"), rpu = Path.Combine(temp, "rpu.bin");
        string edited = Path.Combine(temp, "edited.bin"), video = Path.Combine(temp, "edited-el.hevc");
        string staged = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!,
            $".ddvt-{Guid.NewGuid():N}{Path.GetExtension(output)}");
        try
        {
            await new ContainerStreamExtractor(tools, runner).ExtractVideoAsync(input, layout.EnhancementLayerIndex, el, token);
            await new RpuExtractor(tools, runner).ExtractFromHevcAsync(el, rpu, cancellationToken: token);
            var editor = new RpuEditor(tools, runner);
            if (area is not null || delay != 0)
                await editor.ApplyChangesAsync(rpu, edited, area, delay, cancellationToken: token);
            else edited = rpu;
            await Run("dovi_tool.exe", "inject-rpu", el, "--rpu-in", edited, "-o", video);
            if (!File.Exists(video) || new FileInfo(video).Length == 0) throw new InvalidDataException(
                T("dovi_tool did not produce an RPU-injected stream."));

            using var probe = JsonDocument.Parse(await Run("ffprobe.exe", "-v", "error", "-show_entries",
                "stream=index,id,codec_type,avg_frame_rate", "-of", "json", input));
            var videos = probe.RootElement.GetProperty("streams").EnumerateArray()
                .Where(s => s.GetProperty("codec_type").GetString() == "video")
                .OrderBy(s => s.GetProperty("index").GetInt32()).ToArray();
            int ordinal = Array.FindIndex(videos, s => s.GetProperty("index").GetInt32() == layout.EnhancementLayerIndex);
            if (ordinal < 0) throw new InvalidDataException(T("No HEVC/H.265 video stream found in the input container."));
            if (Path.GetExtension(input).Equals(".mkv", StringComparison.OrdinalIgnoreCase))
            {
                using var identify = JsonDocument.Parse(await Run("mkvmerge.exe", "-J", input));
                var tracks = identify.RootElement.GetProperty("tracks").EnumerateArray().ToArray();
                var ids = tracks.Where(t => t.GetProperty("type").GetString() == "video")
                    .Select(t => t.GetProperty("id").GetInt32()).ToArray();
                if (ids.Length != videos.Length) throw new InvalidDataException(T("No HEVC/H.265 video stream found in the input container."));
                int elId = ids[ordinal];
                string times = Path.Combine(temp, "times.txt");
                await Run("mkvextract.exe", input, "timestamps_v2", $"{elId}:{times}");
                var args = new List<string> { "--ui-language", "en", "-o", staged,
                    "--video-tracks", string.Join(",", ids.Where(id => id != elId)), input,
                    "--timestamps", $"0:{times}", video };
                args.AddRange(["--track-order", string.Join(",", tracks.Select(t =>
                    t.GetProperty("id").GetInt32() == elId ? "1:0" : "0:" + t.GetProperty("id").GetInt32()))]);
                await Run("mkvmerge.exe", [.. args]);
            }
            else
            {
                string idText = videos[ordinal].GetProperty("id").ToString();
                int id = idText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? int.Parse(idText[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                    : int.Parse(idText, CultureInfo.InvariantCulture);
                string rate = videos[ordinal].GetProperty("avg_frame_rate").ToString();
                string reduced = Path.Combine(temp, "without-el.mp4");
                await Run("mp4box.exe", "-rem", id.ToString(CultureInfo.InvariantCulture), input, "-out", reduced);
                string fps = rate.Length > 0 && rate != "0/0" ? ":fps=" + rate : "";
                await Run("mp4box.exe", "-add", video + fps + ":name=", reduced, "-out", staged);
            }
            if (!File.Exists(staged) || new FileInfo(staged).Length == 0)
                throw new InvalidDataException(T("Muxing did not produce an output file."));
            token.ThrowIfCancellationRequested();
            File.Move(staged, output, overwrite);
        }
        finally { try { if (File.Exists(staged)) File.Delete(staged); } catch { } }
    }
}

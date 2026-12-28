using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

internal static class Profile7Mp4Workflow
{
    internal static async Task CreateAsync(RemoverSource source, Mp4OptionsData options, string output,
        string work, ToolLocator tools, ProcessRunner runner, Action<DemuxProgressUpdate> report, CancellationToken token)
    {
        string Need(string name) => tools.Find(name) ?? throw new DemuxException(DemuxError.Tool, name);
        async Task<ProcessResult> Run(string name, params string[] args)
        {
            report(new(null, Reset: true));
            var result = await runner.RunAsync(Need(name), args, work, token);
            if (result.ExitCode != 0) throw new DemuxException(DemuxError.Output, name);
            return result;
        }
        void Check(string path)
        {
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
                throw new DemuxException(DemuxError.Output, Path.GetFileName(path));
        }
        void OnOutput(object? sender, ProcessOutputEvent e)
        {
            string tool = Path.GetFileNameWithoutExtension(e.ExecutablePath).ToLowerInvariant();
            if (tool is not ("mp4muxer" or "dovi_tool" or "mp4box" or "mkvextract")) return;
            var percent = Regex.Match(e.Text, @"(?<!\d)(\d{1,3})\s*%");
            var ratio = Regex.Match(e.Text, @"\((\d{1,3})\s*/\s*100\)");
            if (int.TryParse((percent.Success ? percent : ratio).Groups[1].Value, out int n) && n <= 100)
                report(new(n));
        }
        runner.OutputReceived += OnOutput;
        try
        {
            string input = source.File.FullPath;
            int? baseIndex = source.Video.StreamLayout?.BaseLayerIndex;
            int? elIndex = source.Video.StreamLayout?.EnhancementLayerIndex;
            using var probe = JsonDocument.Parse((await Run("ffprobe.exe", "-v", "error", "-show_streams", "-of", "json", input)).StandardOutput);
            var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
            var videos = streams.Where(s => s.GetProperty("codec_type").GetString() == "video" &&
                (!s.TryGetProperty("disposition", out var disposition) || !disposition.TryGetProperty("attached_pic", out var attached) || attached.GetInt32() == 0)).ToArray();
            var baseStream = baseIndex.HasValue ? videos.FirstOrDefault(s => s.GetProperty("index").GetInt32() == baseIndex) : videos.FirstOrDefault();
            if (baseStream.ValueKind == JsonValueKind.Undefined || !baseStream.TryGetProperty("r_frame_rate", out var rateElement) ||
                !TryRate(rateElement.GetString(), out double rate) || rate <= 0)
                throw new DemuxException(DemuxError.Options);
            string fps = rateElement.GetString()!;
            if (baseStream.TryGetProperty("avg_frame_rate", out var avg) && TryRate(avg.GetString(), out double average) &&
                average > 0 && Math.Abs(average - rate) > 0.01)
                throw new DemuxException(DemuxError.Options);
            string bl = Path.Combine(work, "p7-bl.hevc"), el = Path.Combine(work, "p7-el.hevc");
            var extractor = new ContainerStreamExtractor(tools, runner);
            if (source.Dual)
            {
                if (!baseIndex.HasValue || !elIndex.HasValue) throw new DemuxException(DemuxError.Options);
                await extractor.ExtractVideoAsync(input, baseIndex, bl, token);
                await extractor.ExtractVideoAsync(input, elIndex, el, token);
            }
            else
            {
                string combined = Path.Combine(work, "p7-combined.hevc");
                await extractor.ExtractVideoAsync(input, baseIndex, combined, token);
                if (options.Profile7DualTrack)
                    await Run("dovi_tool.exe", "demux", "-b", bl, "-e", el, combined);
                else
                {
                    // The single-track muxer accepts the original interleaved bitstream.
                    bl = combined;
                }
            }
            Check(bl);
            if (source.Dual || options.Profile7DualTrack) Check(el);
            string rpu = Path.Combine(work, "p7-check.rpu.bin");
            await Run("dovi_tool.exe", "extract-rpu", "-i", source.Dual || options.Profile7DualTrack ? el : bl, "-o", rpu);
            Check(rpu);
            string video = Path.Combine(work, "p7-video.mp4");
            if (options.Profile7DualTrack)
                await Run("mp4muxer.exe", "-i", bl, "--input-video-frame-rate", fps, "-i", el,
                    "--input-video-frame-rate", fps, "--dv-profile", "7", "-o", video);
            else
            {
                if (source.Dual)
                {
                    string interleaved = Path.Combine(work, "p7-interleaved.hevc");
                    await Run("dovi_tool.exe", "mux", "--bl", bl, "--el", el, "-o", interleaved);
                    Check(interleaved);
                    bl = interleaved;
                }
                await Run("mp4muxer.exe", "-i", bl, "--input-video-frame-rate", fps, "--dv-profile", "7", "-o", video);
            }
            Check(video);

            var subtitles = source.Video.SubtitleTracks.Select((track, i) => (track, i)).Where(x =>
                x.track.Fields.GetValueOrDefault("Format") is "UTF-8" or "ASS" or "SSA" or "WebVTT" or "Timed Text").ToArray();
            bool otherTracks = source.Video.AudioTracks.Count > 0 || subtitles.Length > 0;
            if (otherTracks)
            {
                string tracks = Path.Combine(work, "p7-audio-subtitles.mp4");
                double start = baseStream.TryGetProperty("start_time", out var startElement) &&
                    double.TryParse(startElement.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : 0;
                var args = new List<string> { "-nostdin", "-v", "error", "-y", "-progress", "pipe:1", "-copyts",
                    "-itsoffset", (-start).ToString("0.#########", CultureInfo.InvariantCulture), "-i", input, "-map", "0:a?" };
                foreach (var (_, i) in subtitles) args.AddRange(["-map", $"0:s:{i}"]);
                args.AddRange(["-map_chapters", "-1", "-c:s", "mov_text", "-strict", "-2", "-c:a"]);
                args.AddRange(options.Audio switch
                {
                    1 => ["eac3", "-b:a", "640k"], 2 => ["ac3", "-b:a", "640k"],
                    3 => ["aac", "-q:a", "2"], _ => ["copy"]
                });
                args.Add(tracks);
                using (var progress = new DemuxProgress(runner, report))
                {
                    progress.Begin(new DemuxSource(source.File, source.Video, null, 0, source.Hdr), DemuxStep.Bl);
                    await Run("ffmpeg.exe", [.. args]);
                }
                Check(tracks);
                await Run("mp4box.exe", "-add", tracks, video, "-out", output);
            }
            else File.Move(video, output);
            Check(output);
            using var resultProbe = JsonDocument.Parse((await Run("ffprobe.exe", "-v", "error", "-show_streams", "-of", "json", output)).StandardOutput);
            var outputStreams = resultProbe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
            var outputVideos = outputStreams.Where(s => s.GetProperty("codec_type").GetString() == "video").ToArray();
            bool hasP7 = outputVideos.Any(s => s.TryGetProperty("side_data_list", out var side) && side.EnumerateArray().Any(d =>
                d.TryGetProperty("dv_profile", out var p) && p.GetInt32() == 7 &&
                d.TryGetProperty("rpu_present_flag", out var r) && r.GetInt32() == 1 &&
                d.TryGetProperty("el_present_flag", out var e) && e.GetInt32() == 1));
            if (outputVideos.Length != (options.Profile7DualTrack ? 2 : 1) || !hasP7 ||
                outputStreams.Count(s => s.GetProperty("codec_type").GetString() == "audio") != source.Video.AudioTracks.Count ||
                outputStreams.Count(s => s.GetProperty("codec_type").GetString() == "subtitle") != subtitles.Length)
                throw new DemuxException(DemuxError.Output, "mp4muxer");
            // Validate presentation timestamps before the temporary output is published.
            // Raw HEVC import can produce duplicate CTS values around random access points.
            using var timing = JsonDocument.Parse((await Run("ffprobe.exe", "-v", "error", "-select_streams", "v",
                "-show_packets", "-show_entries", "packet=stream_index,pts", "-of", "json", output)).StandardOutput);
            var timestamps = new Dictionary<int, HashSet<long>>();
            var decodeOrder = new Dictionary<int, List<long>>();
            foreach (var packet in timing.RootElement.GetProperty("packets").EnumerateArray())
            {
                int index = packet.GetProperty("stream_index").GetInt32();
                if (!packet.TryGetProperty("pts", out var pts) || !pts.TryGetInt64(out long value))
                    throw new DemuxException(DemuxError.Timestamps);
                if (!timestamps.TryGetValue(index, out var track)) timestamps[index] = track = new();
                if (!track.Add(value)) throw new DemuxException(DemuxError.Timestamps);
                if (!decodeOrder.TryGetValue(index, out var order)) decodeOrder[index] = order = new();
                order.Add(value);
            }
            if (timestamps.Count != outputVideos.Length || (options.Profile7DualTrack &&
                (outputVideos[0].GetProperty("time_base").GetString() != outputVideos[1].GetProperty("time_base").GetString() ||
                 !decodeOrder.Values.First().SequenceEqual(decodeOrder.Values.Last()))))
                throw new DemuxException(DemuxError.Timestamps);
        }
        finally { runner.OutputReceived -= OnOutput; }
    }

    private static bool TryRate(string? text, out double rate)
    {
        rate = 0;
        var parts = text?.Split('/');
        if (parts is null || parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || d <= 0) return false;
        rate = n / d;
        return double.IsFinite(rate) && rate > 0;
    }
}

using DDVT.Toolset.Core.Settings;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Exports from an already analyzed source. All tool output stays private until validation.</summary>
public sealed class DemuxWorkflow(ToolLocator tools, ProcessRunner runner)
{
    public async Task<IReadOnlyList<string>> RunAsync(DemuxSource source, DemuxOptions options, string destination,
        Action<DemuxStep>? report = null, CancellationToken token = default, Action<DemuxProgressUpdate>? onProgress = null, IReadOnlySet<string>? approvedOverwrites = null)
    {
        var names = options.Outputs(source);
        if (names.Count == 0) throw new DemuxException(DemuxError.Options);
        var input = source.File.FullPath;
        var folder = Path.GetFullPath(destination);
        var targets = names.Values.Select(name => Path.Combine(folder, name)).ToArray();
        foreach (var target in targets)
            if (Directory.Exists(target) || (File.Exists(target) && approvedOverwrites?.Contains(Path.GetFullPath(target)) != true))
                throw new DemuxException(DemuxError.Conflict, Path.GetFileName(target));

        using var guard = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (source.File != await new MediaFileIdentityProvider().CreateAsync(input, token))
            throw new DemuxException(DemuxError.Changed);

        var log = runner.DebugLog = new AnalysisDebugLog(input, "Demuxer", "Export");
        log.WriteOptions(options);
        using var progress = onProgress == null ? null : new DemuxProgress(runner, onProgress);
        void Begin(DemuxStep step)
        {
            token.ThrowIfCancellationRequested();
            var detail = step switch
            {
                DemuxStep.Bl => ("Save Base Layer", "Extract or save the Base Layer video stream."),
                DemuxStep.El => ("Save Enhancement Layer", "Extract or save the Enhancement Layer video stream."),
                DemuxStep.Layers => ("Separate video layers", "Separate the Base and Enhancement Layers."),
                DemuxStep.Rpu => ("Extract RPU", "Extract Dolby Vision metadata using the selected conversion and crop settings."),
                DemuxStep.Hdr10Plus => ("Extract HDR10+", "Extract HDR10+ metadata from the video stream."),
                DemuxStep.Generate => ("Generate RPU", "Generate Dolby Vision metadata from HDR10+."),
                DemuxStep.Xml => ("Export XML", "Convert RPU metadata to XML."),
                DemuxStep.Json => ("Export JSON", "Export RPU metadata as JSON."),
                DemuxStep.Save => ("Save outputs", "Validate and move the completed files to the destination."),
                _ => ("Process " + step, "Execute the selected operation.")
            };
            log.BeginStep(detail.Item1, detail.Item2);
            progress?.Begin(source, step);
            report?.Invoke(step);
        }
        using var tempOperation = TempArtifactRegistry.BeginOperation();
        string temp = tempOperation.DirectoryPath;
        Directory.CreateDirectory(temp);
        string FileInTemp(string key) => Path.Combine(temp, names[key]);
        string Need(string name) => tools.Find(name) ?? throw new DemuxException(DemuxError.Tool, name);
        async Task Run(string tool, params string[] args)
        {
            token.ThrowIfCancellationRequested();
            await runner.RunRequiredAsync(Need(tool), args, _ => new DemuxException(DemuxError.Output, tool), temp, token);
        }

        string[] Ffmpeg(int? index, string output) =>
            [.. runner.FfmpegProgressArguments, "-nostdin", "-v", "error", "-i", input, "-map", index.HasValue ? $"0:{index}" : "0:v:0",
             "-c:v", "copy", "-bsf:v", "hevc_mp4toannexb", "-f", "hevc", output];

        async Task ExtractCompleteVideo(int? index, string output)
        {
            token.ThrowIfCancellationRequested();
            if (source.Video!.IsRawElementaryStream)
            {
                await using var from = File.OpenRead(input);
                await using var to = File.Create(output);
                await from.CopyToAsync(to, token);
            }
            else if (!input.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase) && !input.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                progress?.BeginDirectPass();
                await Run("ffmpeg.exe", Ffmpeg(index, output));
            }
            else if (Path.GetExtension(input).Equals(".mkv", StringComparison.OrdinalIgnoreCase) ||
                     Path.GetExtension(input).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                progress?.BeginContainerPass();
                try
                {
                    await new ContainerStreamExtractor(tools, runner).ExtractVideoAsync(input, index, output, token);
                }
                finally { progress?.EndContainerPass(); }
            }
            else
                await Run("ffmpeg.exe", Ffmpeg(index, output));
        }

        var layout = source.Video?.StreamLayout;
        // dovi_tool 2.3.4 can read Matroska directly. Its layer commands
        // cannot select a track, so only use this path for a single video track.
        int consumers = (options.Bl || options.El ? 1 : 0) + (options.Rpu && !(options.Bl && options.El) ? 1 : 0)
            + (options.ExtractHdr ? 1 : 0);
        bool shareVideo = !BluRayPlaylists.IsBluRayInput(input) && ProcessingSettings.FastMode && !source.Dual &&
            source.Video?.IsRawElementaryStream != true && consumers > 1;
        bool directMkv = !shareVideo && Path.GetExtension(input).Equals(".mkv", StringComparison.OrdinalIgnoreCase)
            && source.Video?.VideoCount == "1" && !source.Dual
;
        int? rpuMkvTrack = null;
        if (source.Dual &&
            Path.GetExtension(input).Equals(".mkv", StringComparison.OrdinalIgnoreCase) && layout != null)
        {
            int ordinal = layout.AllVideoStreams.TakeWhile(v => v.Index != layout.EnhancementLayerIndex).Count();
            string? id = source.Video!.VideoTracks.ElementAtOrDefault(ordinal)?.Fields.GetValueOrDefault("ID");
            var match = Regex.Match(id ?? "", @"^\s*(\d+)");
            if (match.Success && int.TryParse(match.Groups[1].Value, out int track) && track > 0)
                rpuMkvTrack = track;
        }
        string? extractedBase = null;
        string? extractedEnhancement = null;
        async Task ProcessBl(string tool, List<string> args)
        {
            var slots = Enumerable.Range(1, args.Count - 1)
                .Where(i => args[i - 1] is "-o" or "-e" or "-b").ToArray();
            if (!ProcessingSettings.TempCacheEnabled || slots.Length == 0)
            {
                await ProcessBlCore(tool, args);
                return;
            }
            string variant = "layer:" + tool + ":" + string.Join("|", args.Where((_, i) => !slots.Contains(i)))
                + ":" + (layout?.BaseLayerIndex.ToString() ?? "default");
            async Task Produce(int slot, string target, CancellationToken ct)
            {
                var rewritten = new List<string>(args);
                var siblings = new Dictionary<int, string>();
                foreach (int index in slots)
                {
                    if (index == slot) rewritten[index] = target;
                    else
                    {
                        string sibling = Path.Combine(Path.GetDirectoryName(target)!, "layer-" + Guid.NewGuid().ToString("N") + Path.GetExtension(args[index]));
                        rewritten[index] = sibling;
                        siblings[index] = sibling;
                    }
                }
                try
                {
                    ct.ThrowIfCancellationRequested();
                    await ProcessBlCore(tool, rewritten);
                    foreach (var sibling in siblings)
                        await SessionExtractionCache.CopyOrCreateAsync(input, variant + ":" + sibling.Key, args[sibling.Key],
                            (cached, _) => { File.Move(sibling.Value, cached, true); return Task.CompletedTask; }, ct);
                }
                finally { foreach (string sibling in siblings.Values) TempArtifactRegistry.DeleteFile(sibling); }
            }
            foreach (int slot in slots)
                await SessionExtractionCache.CopyOrCreateAsync(input, variant + ":" + slot, args[slot],
                    (target, ct) => Produce(slot, target, ct), token, large: tool == "dovi_tool.exe" || args.Contains("remove"));
        }

        async Task ProcessBlCore(string tool, List<string> args)
        {
            token.ThrowIfCancellationRequested();
            if (directMkv && extractedBase == null && tool == "dovi_tool.exe")
            {
                progress?.BeginDirectPass();
                var pass = await runner.RunAsync(Need(tool), [.. args, input], temp, token,
                    captureTerminal: progress != null);
                var outputs = Enumerable.Range(1, args.Count - 1).Where(i => args[i - 1] is "-o" or "-e" or "-b").Select(i => args[i]).ToArray();
                if (pass.ExitCode == 0 && outputs.Length > 0 &&
                    outputs.All(p => new FileInfo(p) is { Exists: true, Length: > 0 })) return;
                token.ThrowIfCancellationRequested();
                foreach (string output in outputs) TempArtifactRegistry.DeleteFile(output);
            }
            if (source.Video!.IsRawElementaryStream || extractedBase != null)
            {
                progress?.BeginDirectPass();
                var pass = await runner.RunAsync(Need(tool), [.. args, extractedBase ?? input], temp, token,
                    captureTerminal: progress != null);
                if (pass.ExitCode != 0) throw new DemuxException(DemuxError.Output, tool);
                return;
            }
            string extension = Path.GetExtension(input).ToLowerInvariant();
            if (extension is ".mkv" or ".mp4")
            {
                // In slow mode each pass owns its temporary stream and releases it immediately.
                string path = Path.Combine(temp, "pass-base-" + Guid.NewGuid().ToString("N") + ".hevc");
                try
                {
                    await ExtractCompleteVideo(layout?.BaseLayerIndex, path);
                    progress?.BeginDirectPass();
                    var pass = await runner.RunAsync(Need(tool), [.. args, path], temp, token,
                        captureTerminal: progress != null);
                    if (pass.ExitCode != 0) throw new DemuxException(DemuxError.Output, tool);
                }
                finally { TempArtifactRegistry.DeleteFile(path); }
                return;
            }
            var result = await runner.RunPipelineAsync(Need("ffmpeg.exe"), Ffmpeg(layout?.BaseLayerIndex, "-"),
                Need(tool), [.. args, "-"], temp, token);
            if (result.Producer.ExitCode != 0 || result.Consumer.ExitCode != 0)
                throw new DemuxException(DemuxError.Output, tool);
        }

        try
        {
            const string dovi = "dovi_tool.exe";
            const string hdr = "hdr10plus_tool.exe";
            if (source.Bin != null)
            {
                Begin(DemuxStep.Xml);
                await Run("dovi_meta.exe", "convert", input, FileInTemp("xml"));
                Begin(DemuxStep.Json);
                await Run(dovi, "export", "-i", input, "-d", "all=frames.json");
                await PrettyPrintFramesAsync(Path.Combine(temp, "frames.json"), FileInTemp("json"), token,
                    count => progress?.Report(count, source.Bin.FrameCount ?? 0));
            }
            else
            {
                // Share the complete demuxed video between RPU extraction and BL processing.
                // Separate-layer files carry the RPU on the enhancement stream.
                if (shareVideo || (!BluRayPlaylists.IsBluRayInput(input) && ProcessingSettings.FastMode && source.Dual && options.Bl && (options.Rpu || options.ExtractHdr) && !source.Video!.IsRawElementaryStream))
                {
                    Begin(options.Bl ? DemuxStep.Bl : options.Rpu ? DemuxStep.Rpu : DemuxStep.Hdr10Plus);
                    extractedBase = Path.Combine(temp, "shared-base.hevc");
                    await ExtractCompleteVideo(layout?.BaseLayerIndex, extractedBase);
                    if (source.Dual && (options.El || options.Rpu))
                    {
                        Begin(DemuxStep.El);
                        extractedEnhancement = Path.Combine(temp, "shared-enhancement.hevc");
                        await ExtractCompleteVideo(layout!.EnhancementLayerIndex, extractedEnhancement);
                    }
                }
                if (options.Rpu && !(options.Bl && options.El) && !(directMkv && options.Bl))
                {
                    Begin(DemuxStep.Rpu);
                    Need(dovi);
                    var extractor = new RpuExtractor(tools, runner);
                    var mode = options.Mode(source.Profile);
                    string? rpuInput = source.Dual ? extractedEnhancement : extractedBase;
                    if (directMkv || rpuMkvTrack.HasValue || source.Video!.IsRawElementaryStream || rpuInput != null)
                    {
                        progress?.BeginDirectPass();
                        await extractor.ExtractFromHevcAsync(rpuInput ?? input, FileInTemp("rpu"), mode, options.Crop, token,
                            captureTerminal: progress != null, matroskaTrackNumber: rpuInput == null ? rpuMkvTrack : null);
                    }
                    else
                    {
                        Need("ffmpeg.exe");
                        await extractor.ExtractFromContainerAsync(input, layout?.EnhancementLayerIndex,
                            FileInTemp("rpu"), mode, options.Crop, cancellationToken: token);
                    }
                }
                if (options.ExtractHdr)
                {
                    Begin(DemuxStep.Hdr10Plus);
                    var json = options.SaveHdr ? FileInTemp("hdr") : Path.Combine(temp, "metadata.json");
                    var args = new List<string>();
                    if (options.SkipValidation) args.Add("--skip-validation");
                    args.AddRange(["extract", "-o", json]);
                    await ProcessBl(hdr, args);
                    if (options.Generate)
                    {
                        Begin(DemuxStep.Generate);
                        var config = Path.Combine(temp, "generate.json");
                        await File.WriteAllTextAsync(config, GenerationConfig(source.Video!, options.Cm29), token);
                        await Run(dovi, "generate", "-j", config, "--hdr10plus-json", json, "-o", FileInTemp("generated"));
                    }
                }
                if (options.Bl || options.El)
                {
                    if (source.Dual)
                    {
                        if (options.Bl)
                        {
                            Begin(DemuxStep.Bl);
                            if (options.RemoveHdr) await ProcessBl(hdr, ["remove", "-o", FileInTemp("bl")]);
                            else if (extractedBase != null) File.Move(extractedBase, FileInTemp("bl"));
                            else await ExtractCompleteVideo(layout!.BaseLayerIndex, FileInTemp("bl"));
                        }
                        if (options.El)
                        {
                            Begin(DemuxStep.El);
                            if (extractedEnhancement != null) File.Move(extractedEnhancement, FileInTemp("el"));
                            else await ExtractCompleteVideo(layout!.EnhancementLayerIndex, FileInTemp("el"));
                        }
                    }
                    else if (source.Profile == 0)
                    {
                        Begin(DemuxStep.Bl);
                        if (options.RemoveHdr) await ProcessBl(hdr, ["remove", "-o", FileInTemp("bl")]);
                        else if (extractedBase != null) File.Move(extractedBase, FileInTemp("bl"));
                        else await ExtractCompleteVideo(null, FileInTemp("bl"));
                    }
                    else
                    {
                        Begin(options.Bl && options.El ? DemuxStep.Layers : options.El ? DemuxStep.El : DemuxStep.Bl);
                        var args = new List<string>();
                        if (options.RemoveHdr) args.Add("--drop-hdr10plus");
                        if (!options.El) args.AddRange(["remove", "-o", FileInTemp("bl")]);
                        else
                        {
                            args.AddRange(["demux", "-e", FileInTemp("el")]);
                            if (options.Bl) args.AddRange(["-b", FileInTemp("bl")]);
                            else args.Add("--el-only");
                        }
                        await ProcessBl(dovi, args);
                    }
                }
                // Keep the source RPU available until the direct layer export is complete.
                if (directMkv && options.Bl && !options.El && options.Rpu)
                {
                    Begin(DemuxStep.Rpu);
                    progress?.BeginDirectPass();
                    await new RpuExtractor(tools, runner).ExtractFromHevcAsync(input, FileInTemp("rpu"),
                        options.Mode(source.Profile), options.Crop, token, captureTerminal: progress != null);
                }
                if (options.Bl && options.El && options.Rpu)
                {
                    Begin(DemuxStep.Rpu);
                    progress?.BeginDirectPass();
                    var extractor = new RpuExtractor(tools, runner);
                    await extractor.ExtractFromHevcAsync(FileInTemp("el"), FileInTemp("rpu"),
                        options.Mode(source.Profile), options.Crop, token, captureTerminal: progress != null);
                }
            }

            Begin(DemuxStep.Save);
            foreach (var key in names.Keys)
                if (new FileInfo(FileInTemp(key)) is not { Exists: true, Length: > 0 })
                    throw new DemuxException(DemuxError.Output, names[key]);
            token.ThrowIfCancellationRequested();
            foreach (var name in names.Values)
                File.Move(Path.Combine(temp, name), Path.Combine(folder, name), overwrite: approvedOverwrites?.Contains(Path.GetFullPath(Path.Combine(folder, name))) == true);
            log.Write("Export", "OK");
            return targets;
        }
        catch (Exception ex)
        {
            log.Write("Export", ex.ToString());
            token.ThrowIfCancellationRequested();
            throw;
        }
        finally
        {
            try { Directory.Delete(temp, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Write("Cleanup", ex.Message);
            }
        }
    }

    private static async Task PrettyPrintFramesAsync(string raw, string output, CancellationToken token, Action<int> report)
    {
        await using var input = File.OpenRead(raw);
        await using var file = File.Create(output);
        await using var writer = new Utf8JsonWriter(file, new JsonWriterOptions { Indented = true });
        writer.WriteStartArray();
        int count = 0;
        await foreach (var frame in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(input, cancellationToken: token))
        {
            frame.WriteTo(writer);
            if (++count % 128 == 0)
            {
                await writer.FlushAsync(token);
                report(count);
            }
        }
        if (count == 0) throw new DemuxException(DemuxError.InvalidRpu);
        writer.WriteEndArray();
    }

    internal static string GenerationConfig(VideoAnalysisResult video, bool cm29)
    {
        var fields = video.VideoTracks.FirstOrDefault(t => t.DetectedFormat.Contains("HDR10+"))?.Fields
            ?? video.VideoTracks.FirstOrDefault()?.Fields;
        string Read(string key, string fallback) => fields?.GetValueOrDefault(key) ?? fallback;
        static int Light(string text) => int.TryParse(Regex.Match(text.Replace(" ", ""), @"\d+").Value, out var n) ? n : 0;
        var luminance = Read("MasteringDisplay_Luminance", video.MasteringLuminance);
        int Mastering(string field, int fallback, int scale)
        {
            var match = Regex.Match(luminance, field + @":\s*(\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase);
            return decimal.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Number,
                CultureInfo.InvariantCulture, out var value) ? (int)Math.Round(value * scale) : fallback;
        }
        return JsonSerializer.Serialize(new
        {
            cm_version = cm29 ? "V29" : "V40",
            level6 = new
            {
                max_display_mastering_luminance = Mastering("max", 1000, 1),
                min_display_mastering_luminance = Mastering("min", 1, 10000),
                max_content_light_level = Light(Read("MaxCLL", video.MaxCll)),
                max_frame_average_light_level = Light(Read("MaxFALL", video.MaxFall))
            }
        });
    }
}

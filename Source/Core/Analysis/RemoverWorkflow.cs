using DDVT.Toolset.Core.Settings;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using System.Globalization;
using System.Text.Json;

namespace DDVT.Toolset.Core.Analysis;

public readonly record struct Removal(bool Hdr, bool Dv)
{
    public bool Any => Hdr || Dv;
    public string Suffix => (Hdr, Dv) switch
    {
        (true, true) => "_[No HDR10+ and DV]",
        (true, false) => "_[No HDR10+]",
        (false, true) => "_[No DV]",
        _ => ""
    };
}

public sealed record Mp4OptionsData(int Audio, bool FakeProfile, bool Profile7DualTrack = false);

public sealed record RemoverSource(MediaFileIdentity File, VideoAnalysisResult Video)
{
    public static bool Supports(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".mkv" or ".mp4" or ".hevc" or ".h265";

    public bool IsProfile7 => Video.RpuProfile == "7" || Video.DolbyVisionProfile.StartsWith("Profile 7", StringComparison.OrdinalIgnoreCase);
    public bool CanConvertMp4 => Path.GetExtension(File.FullPath).Equals(".mkv", StringComparison.OrdinalIgnoreCase)
        && !Video.IsRawElementaryStream && !Video.IsEnhancementLayer &&
        (Video.VideoCount == "1" && !Dual || IsProfile7 && Dual && Video.VideoTracks.Count == 2);
    public bool CanFakeProfile => CanConvertMp4 && (string.IsNullOrWhiteSpace(Video.RpuProfile)
        ? System.Text.RegularExpressions.Regex.IsMatch(Video.DolbyVisionProfile, @"^Profile 8(?:\.|\s|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
        : System.Text.RegularExpressions.Regex.IsMatch(Video.RpuProfile, @"^8(?:\.|$)"));
    public bool Dual => Video.StreamLayout?.IsDualLayer == true;
    public int BaseOrdinal => Dual && Video.StreamLayout!.BaseLayerIndex > Video.StreamLayout.EnhancementLayerIndex ? 1 : 0;
    public bool Hdr => Video.DetectedFormat.Contains("HDR10+") || Video.VideoTracks.Any(t => t.DetectedFormat.Contains("HDR10+"));
    public bool Dv => Video.HasDolbyVision;
    public bool IsDolbyVisionProfile5 => Video.RpuProfile == "5" || Video.DolbyVisionProfile.StartsWith("Profile 5", StringComparison.OrdinalIgnoreCase);
    public string Profile => Video.DolbyVisionProfile.StartsWith("Profile ")
        ? Video.DolbyVisionProfile.Replace("Profile", T("Profile")).Replace("Dual Layer", "DL")
        : int.TryParse(Video.RpuProfile, out _) ? T("Profile") + " " + Video.RpuProfile : "";

    public string? Rejection()
    {
        if (!Supports(File.FullPath) || !Video.Codec.Contains("HEVC", StringComparison.OrdinalIgnoreCase))
            return T("Please select a supported input ({0}).", "HEVC · MKV / MP4 / HEVC / H265");
        if (IsDolbyVisionProfile5)
            return T("Dolby Vision profile 5 has no compatible base layer. Its RPU cannot be removed.");
        if (Video.IsEnhancementLayer)
            return T("This file contains only the enhancement layer. Select the complete video.");
        if (Video.VideoCount != "1" && (!Dual || Video.RpuProfile != "7" || Video.VideoTracks.Count != 2))
            return T("Could not identify a unique profile 7 base and enhancement layer pair.");
        if (Dv && Video.RpuProfile is not ("4" or "7" or "8") && Video.DolbyVisionProfile != "Profile 4")
            return T("The Dolby Vision profile is unsupported or the RPU could not be read.");
        return Hdr || Dv ? null : T("No HDR10+ or Dolby Vision metadata found.");
    }

    public Removal Effective(Removal requested) => new(Hdr && requested.Hdr, Dv && requested.Dv);

    public string OutputName(Removal action) => Path.GetFileNameWithoutExtension(File.FullPath) + action.Suffix +
        (Video.IsRawElementaryStream ? ".hevc" : Path.GetExtension(File.FullPath).ToLowerInvariant());

    public string Format(Removal action)
    {
        var parts = new List<string>();
        if (Hdr && !action.Hdr) parts.Add("HDR10+");
        else if (Video.DetectedFormat.Contains("HLG")) parts.Add("HLG");
        else if (Hdr || Video.DetectedFormat.Contains("HDR10")) parts.Add("HDR10");
        else if (Video.HasPqSignal) parts.Add("PQ");
        if (Dv && !action.Dv) parts.Add(("Dolby Vision " + Profile).Trim());
        return parts.Count == 0 ? T("Base layer") : string.Join(" + ", parts);
    }
}

public enum RemoverStep { Demux, Filter, Prepare, Mux, Check }

public sealed class RemoverWorkflow(ToolLocator tools, ProcessRunner runner)
{
    public async Task<string> RunAsync(RemoverSource source, Removal requested, string target, bool overwrite,
        Action<RemoverStep> stage, Action<DemuxProgressUpdate> report, CancellationToken token, Mp4OptionsData? mp4 = null, bool allowMp4Input = false)
    {
        var action = source.Effective(requested);
        bool sameContainerMp4 = allowMp4Input && Path.GetExtension(source.File.FullPath).Equals(".mp4", StringComparison.OrdinalIgnoreCase)
            && !source.Video.IsRawElementaryStream && !source.Video.IsEnhancementLayer && !source.Dual && source.Video.VideoCount == "1";
        if (mp4 == null ? !action.Any || source.Rejection() != null : (!source.CanConvertMp4 && !sameContainerMp4) || !target.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            throw new DemuxException(DemuxError.Options);
        var input = source.File.FullPath;

        if ((!overwrite && File.Exists(target)) || Directory.Exists(target))
            throw new DemuxException(DemuxError.Conflict, Path.GetFileName(target));
        using var guard = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (await new MediaFileIdentityProvider().CreateAsync(input, token) != source.File)
            throw new DemuxException(DemuxError.Changed);

        var log = runner.DebugLog = new AnalysisDebugLog(input, mp4 == null ? "Remover" : "MKVtoMP4", mp4 == null ? "Filter" : "MP4");
        log.Write("Options", $"{action}\n{target}");
        var video = source.Video;
        runner.RawOutput = video.IsRawElementaryStream;
        using var operation = TempArtifactRegistry.BeginOperation();
        var temp = operation.DirectoryPath;
        var stream = Path.Combine(temp, "filtered.hevc");
        var output = Path.Combine(Path.GetDirectoryName(target)!, $".ddvt-{Guid.NewGuid():N}{Path.GetExtension(target)}");
        if (video.IsRawElementaryStream) stream = output;
        string Need(string tool) => tools.Find(tool) ?? throw new DemuxException(DemuxError.Tool, tool);
        static void Validate(string path)
        {
            if (new FileInfo(path) is not { Exists: true, Length: > 0 })
                throw new DemuxException(DemuxError.Output, Path.GetFileName(path));
        }
        async Task<ProcessResult> Run(string name, params string[] args)
        {
            token.ThrowIfCancellationRequested();
            var result = await runner.RunAsync(Need(name), args, temp, token,
                captureTerminal: args.FirstOrDefault() == "remove");
            if (result.ExitCode != 0) throw new DemuxException(DemuxError.Output, name);
            return result;
        }

        Directory.CreateDirectory(temp);
        try
        {
            if (mp4 != null)
            {
                log.Write("MP4", mp4.ToString());
                stage(RemoverStep.Mux);
                if (source.IsProfile7 && !sameContainerMp4)
                {
                    await Profile7Mp4Workflow.CreateAsync(source, mp4, output, temp, tools, runner, report, token);
                    Validate(output);
                }
                else
                {
                using var monitor = new DemuxProgress(runner, report);
                monitor.Begin(new DemuxSource(source.File, video, null, 0, source.Hdr), DemuxStep.Bl);
                var args = new List<string> { "-nostdin", "-hide_banner", "-nostats", "-progress", "pipe:1" };
                if (mp4.Audio != 0) args.AddRange(["-drc_scale", "0"]);
                args.AddRange(["-i", input]);
                if (mp4.FakeProfile)
                {
                    bool canFakeExistingMp4 = sameContainerMp4 && source.Video.RpuProfile.StartsWith("8", StringComparison.Ordinal);
                    if (!source.CanFakeProfile && !canFakeExistingMp4) throw new DemuxException(DemuxError.Options);
                    await new ContainerStreamExtractor(tools, runner).ExtractVideoAsync(input, video.StreamLayout?.BaseLayerIndex, stream, token);
                    Validate(stream);
                    string wrapped = Path.Combine(temp, "profile5.mp4");
                    await Run("mp4muxer.exe", "--dv-profile", "5", "--input-file", stream, "--output-file", wrapped);
                    Validate(wrapped);
                    args.AddRange(["-i", wrapped]);
                }
                args.AddRange(["-map", mp4.FakeProfile ? "1:v:0" : "0:v:0", "-map", "0:a?"]);
                for (int i = 0; i < video.SubtitleTracks.Count; i++)
                    if (video.SubtitleTracks[i].Fields.GetValueOrDefault("Format") is "UTF-8" or "ASS" or "SSA" or "WebVTT" or "Timed Text")
                        args.AddRange(["-map", $"0:s:{i}"]);
                args.AddRange(["-map_chapters", "-1", "-movflags", "+faststart", "-c:v", "copy", "-c:s", "mov_text", "-strict", "-2", "-c:a"]);
                args.AddRange(mp4.Audio switch
                {
                    1 => new[] { "eac3", "-b:a", "640k" },
                    2 => ["ac3", "-b:a", "640k"],
                    3 => ["aac", "-q:a", "2"],
                    _ => ["copy"]
                });
                for (int i = 0; i < video.AudioTracks.Count; i++)
                    AddLanguage(args, "a", i, video.AudioTracks[i]);
                int subtitleOutput = 0;
                foreach (var track in video.SubtitleTracks)
                    if (track.Fields.GetValueOrDefault("Format") is "UTF-8" or "ASS" or "SSA" or "WebVTT" or "Timed Text")
                        AddLanguage(args, "s", subtitleOutput++, track);
                args.Add(output);
                await Run("ffmpeg.exe", [.. args]);
                Validate(output);
                string fps = FrameRate(video.FrameRate);
                if (mp4.FakeProfile && fps.Length > 0)
                    Mp4FrameRateEditor.SetFrameRate(output, fps);
                }
            }
            else if (source.Dual && action.Dv && !action.Hdr && video.RpuProfile == "7" &&
                     Path.GetExtension(input).Equals(".mkv", StringComparison.OrdinalIgnoreCase) &&
                     Path.GetExtension(target).Equals(".mkv", StringComparison.OrdinalIgnoreCase))
            {
                // Separate profile 7 tracks: retain the base track directly from the container.
                var info = await Run("mkvmerge.exe", "-J", input);
                using var json = JsonDocument.Parse(info.StandardOutput);
                var ids = json.RootElement.GetProperty("tracks").EnumerateArray()
                    .Where(t => t.GetProperty("type").GetString() == "video")
                    .Select(t => t.GetProperty("id").GetInt32()).ToArray();
                if (ids.Length != 2 || video.VideoTracks.Count != 2) throw new DemuxException(DemuxError.Layout);
                stage(RemoverStep.Mux);
                using var muxProgress = new DemuxProgress(runner, report);
                muxProgress.BeginContainerPass();
                await Run("mkvmerge.exe", "--ui-language", "en", "-o", output,
                    "--video-tracks", ids[source.BaseOrdinal].ToString(CultureInfo.InvariantCulture), input);
                Validate(output);
            }
            else
            {
            stage(RemoverStep.Demux);
            using (var progress = new DemuxProgress(runner, report))
            {
                progress.Begin(new DemuxSource(source.File, video, null, 0, source.Hdr), DemuxStep.Bl);
                // The separate EL is selected at mux time. Only combined streams carry DV in the BL track.
                bool stripDv = action.Dv && !source.Dual;
                string tool = stripDv ? "dovi_tool.exe" : "hdr10plus_tool.exe";
                var args = new List<string>();
                if (stripDv && action.Hdr) args.Add("--drop-hdr10plus");
                args.AddRange(["remove", "-o", stream]);
                bool filtered = false;
                // remove cannot select a Matroska track. Preserve explicit mapping for multiple tracks.
                if (video.IsRawElementaryStream || (stripDv && video.VideoCount == "1" &&
                    input.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase)))
                {
                    stage(RemoverStep.Filter);
                    progress.BeginDirectPass();
                    var pass = await runner.RunAsync(Need(tool), [.. args, input], temp, token, captureTerminal: true);
                    filtered = pass.ExitCode == 0 && new FileInfo(stream) is { Exists: true, Length: > 0 };
                    if (!filtered)
                    {
                        if (video.IsRawElementaryStream) throw new DemuxException(DemuxError.Output, tool);
                        token.ThrowIfCancellationRequested();
                        File.Delete(stream);
                        progress.Begin(new DemuxSource(source.File, video, null, 0, source.Hdr), DemuxStep.Bl);
                    }
                }
                if (!filtered)
                {
                    int? index = video.StreamLayout?.BaseLayerIndex;
                    string extension = Path.GetExtension(input).ToLowerInvariant();
                    if (extension is ".mkv" or ".mp4")
                    {
                        if (!stripDv && !action.Hdr)
                        {
                            progress.BeginContainerPass();
                            await new ContainerStreamExtractor(tools, runner).ExtractVideoAsync(input, index, stream, token);
                            stage(RemoverStep.Filter);
                        }
                        else
                        {
                            string native = Path.Combine(temp, "filter-source.hevc");
                            try
                            {
                                progress.BeginContainerPass();
                                await new ContainerStreamExtractor(tools, runner).ExtractVideoAsync(input, index, native, token);
                                stage(RemoverStep.Filter);
                                progress.BeginDirectPass();
                                await Run(tool, [.. args, native]);
                            }
                            finally { TempArtifactRegistry.DeleteFile(native); }
                        }
                    }
                    else
                    {
                        string map = index.HasValue ? $"0:{index}" : "0:V:0";
                        string[] ffmpeg = [.. runner.FfmpegProgressArguments, "-nostdin", "-v", "error", "-i", input,
                            "-map", map, "-c:v", "copy", "-bsf:v", "hevc_mp4toannexb", "-f", "hevc"];
                        stage(RemoverStep.Filter);
                        progress.BeginDirectPass();
                        var pass = await runner.RunPipelineAsync(Need("ffmpeg.exe"), [.. ffmpeg, "-"],
                            Need(tool), [.. args, "-"], temp, token);
                        if (pass.Producer.ExitCode != 0 || pass.Consumer.ExitCode != 0)
                            throw new DemuxException(DemuxError.Output, tool);
                    }
                }
            }
            Validate(stream);
            if (!video.IsRawElementaryStream)
            {
                stage(Path.GetExtension(target).Equals(".mp4", StringComparison.OrdinalIgnoreCase) ? RemoverStep.Prepare : RemoverStep.Mux);
                var fields = video.VideoTracks[source.BaseOrdinal].Fields;
                string rate = FrameRate(fields.GetValueOrDefault("FrameRate_String") ?? video.FrameRate);
                if (Path.GetExtension(target).Equals(".mkv", StringComparison.OrdinalIgnoreCase))
                {
                    // Matroska track IDs can differ from both MediaInfo IDs and ffprobe stream indices.
                    var info = await Run("mkvmerge.exe", "-J", input);
                    using var json = JsonDocument.Parse(info.StandardOutput);
                    var ids = json.RootElement.GetProperty("tracks").EnumerateArray()
                        .Where(t => t.GetProperty("type").GetString() == "video")
                        .Select(t => t.GetProperty("id").GetInt32()).ToArray();
                    if (ids.Length != video.VideoTracks.Count) throw new DemuxException(DemuxError.Layout);
                    int bl = ids[source.BaseOrdinal];
                    await Run("mkvextract.exe", input, "timestamps_v2", $"{bl}:times.txt");
                    Validate(Path.Combine(temp, "times.txt"));
                    var mux = new List<string> { "--ui-language", "en", "-o", output };
                    if (source.Dual && !action.Dv) mux.AddRange(["--video-tracks", ids[1 - source.BaseOrdinal].ToString()]);
                    else mux.Add("--no-video");
                    mux.AddRange([input, "--compression", "0:none", "--timestamps", "0:times.txt"]);
                    if (rate.Length > 0) mux.AddRange(["--default-duration", $"0:{rate}p"]);
                    mux.AddRange([stream, "--track-order", "1:0"]);
                    using var muxProgress = new DemuxProgress(runner, report);
                    muxProgress.BeginContainerPass();
                    await Run("mkvmerge.exe", [.. mux]);
                }
                else
                {
                    var mux = new List<string>();
                    for (int i = 0; i < video.VideoTracks.Count; i++)
                    {
                        if (i != source.BaseOrdinal && !action.Dv) continue;
                        if (!int.TryParse(video.VideoTracks[i].Fields.GetValueOrDefault("ID"), out int id) || id < 1)
                            throw new DemuxException(DemuxError.Layout);
                        mux.AddRange(["-rem", id.ToString()]);
                    }
                    var fps = rate.Length == 0 ? "" : ":fps=" + rate;
                    mux.AddRange(["-add", "filtered.hevc" + fps + ":name=", input, "-out", output]);
                    using var muxProgress = new DemuxProgress(runner, report);
                    muxProgress.BeginContainerPass(trackMp4MuxPasses: true);
                    await Run("mp4box.exe", [.. mux]);
                }
            }
            }
            if (video.IsRawElementaryStream) runner.NotifyOutputSaving();
            stage(RemoverStep.Check);
            Validate(output);
            token.ThrowIfCancellationRequested();
            File.Move(output, target, overwrite);
            log.Write("Saved", target);
            return target;
        }
        catch (Exception ex)
        {
            log.Write("Removal", ex.ToString());
            token.ThrowIfCancellationRequested();
            throw;
        }
        finally
        {
            TempArtifactRegistry.DeleteFile(output);
            if (File.Exists(output)) log.Write("Cleanup", output);
            // Dispose the operation only after external processes have released their files.
            // The registry retries temporary file locks during directory cleanup.
        }
    }

    private static string FrameRate(string text)
    {
        var first = text.Split(' ')[0].Replace(',', '.');
        if (!decimal.TryParse(first, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var fps) || fps <= 0)
            return "";
        return fps switch
        {
            23.976m => "24000/1001", 29.970m => "30000/1001", 59.940m => "60000/1001",
            _ => first
        };
    }

    private static void AddLanguage(List<string> args, string type, int outputIndex, MediaTrackInfo track)
    {
        string? raw = track.Fields.GetValueOrDefault("Language");
        if (string.IsNullOrWhiteSpace(raw)) return;
        string code = ChapterLanguages.Normalize(raw).Split('-')[0];
        if (code.Length == 2)
        {
            try { code = CultureInfo.GetCultureInfo(code).ThreeLetterISOLanguageName.ToLowerInvariant(); }
            catch (CultureNotFoundException) { return; }
        }
        if (code.Length != 3 || !code.All(c => c is >= 'a' and <= 'z')) return;
        args.AddRange([$"-metadata:s:{type}:{outputIndex}", $"language={code}"]);
    }
}

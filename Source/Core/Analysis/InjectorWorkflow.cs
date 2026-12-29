using DDVT.Toolset.Core.Settings;
using System.Globalization;
using System.Text.Json;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using DDVT.Toolset.Core.Media;

namespace DDVT.Toolset.Core.Analysis;

public enum ElInjectionMethod { Standard, MakeMkv, DisableAud }

public sealed record InjectorRequest(
    string InputVideo,
    string OutputVideo,
    string? RpuBin,
    string? Hdr10PlusJson,
    ActiveArea? ActiveArea,
    int DelayFrames,
    string? EnhancementLayer = null,
    string? XmlMetadata = null,
    bool RemoveHdr10Plus = false,
    int? DvProfile = null,
    bool InstallFullEnhancementLayer = false,
    ElInjectionMethod ElMethod = ElInjectionMethod.Standard,
    string? TargetFps = null, int L6Mode = 0, bool FixSceneCuts = true,
    string? CustomJson = null, bool CustomLast = false, bool MuxContainer = true, string? HdrToDvConfig = null, VideoAnalysisResult? VideoAnalysis = null,
    bool RemoveDv = false, bool PreserveSource = false, int? RpuDelay = null, string? GenerationJson = null, bool ExtractSourceRpu = false);

public sealed record InjectorResult(string OutputPath, TimeSpan Duration, IReadOnlyList<string> Steps);

/// <summary>Native C# implementation of the DDVT Injector's BL/RPU/HDR10+ workflow.</summary>
public sealed class InjectorWorkflow
{
    private readonly ToolLocator _tools;
    private readonly ProcessRunner _runner;
    public InjectorWorkflow(ToolLocator tools, ProcessRunner runner) { _tools = tools; _runner = runner; }

    public async Task<InjectorResult> RunAsync(InjectorRequest request, CancellationToken cancellationToken = default, Action? muxing = null, bool overwriteApproved = false, Action? metadataStarted = null, Action<double>? copyProgress = null, Action<string>? stepCompleted = null)
    {
        _runner.RawOutput = !request.MuxContainer;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        string input = Path.GetFullPath(request.InputVideo);
        string output = Path.GetFullPath(request.OutputVideo);
        if (!File.Exists(input)) throw new FileNotFoundException(T("Input video not found."), input);
        if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(T("Output must not overwrite the source video."));
        if (string.IsNullOrWhiteSpace(request.RpuBin) && string.IsNullOrWhiteSpace(request.EnhancementLayer) && string.IsNullOrWhiteSpace(request.XmlMetadata) && string.IsNullOrWhiteSpace(request.Hdr10PlusJson) && string.IsNullOrWhiteSpace(request.CustomJson) && request.L6Mode == 0 && !request.RemoveHdr10Plus && !request.RemoveDv && !request.PreserveSource)
            throw new InvalidOperationException(T("Select an RPU BIN file and/or an HDR10+ JSON file."));
        if (!string.IsNullOrWhiteSpace(request.RpuBin) && !File.Exists(request.RpuBin)) throw new FileNotFoundException(T("RPU BIN file not found."), request.RpuBin);
        if (request.EnhancementLayer is { } elPath && !File.Exists(elPath)) throw new FileNotFoundException(T("Enhancement Layer file was not found."), elPath);
        if (request.XmlMetadata is { } xmlPath && !File.Exists(xmlPath)) throw new FileNotFoundException(T("Dolby Vision XML file was not found."), xmlPath);
        if (!string.IsNullOrWhiteSpace(request.Hdr10PlusJson) && !File.Exists(request.Hdr10PlusJson)) throw new FileNotFoundException(T("HDR10+ JSON file not found."), request.Hdr10PlusJson);
        var ext = Path.GetExtension(input).ToLowerInvariant();
        bool raw = ext is ".hevc" or ".h265" or ".265";
        if (!raw && ext is not ".mkv" and not ".mp4") throw new InvalidDataException(T("Injector container input currently supports MKV and MP4. Use a container file so audio/subtitle tracks can be preserved."));
        string outputExt = Path.GetExtension(output).ToLowerInvariant();
        if (request.MuxContainer && (raw ? outputExt is not ".mkv" and not ".mp4" : outputExt != ext))
            throw new InvalidOperationException(T("The output container must match the input container (MKV to MKV or MP4 to MP4). This preserves the source tracks with the correct muxer."));
        if (!request.MuxContainer && !Path.GetExtension(output).Equals(".hevc", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(T("An elementary stream output must use the .hevc extension."));
        if (request.CustomJson is { } custom && (!FileInputRules.IsJson(custom) || !File.Exists(custom))) throw new FileNotFoundException(T("RPU editor JSON file was not found."), custom);
        if (request.Hdr10PlusJson is { } hdrJson && !(await Hdr10PlusJsonValidator.AnalyzeAsync(hdrJson, cancellationToken)).IsValid)
            throw new InvalidDataException(T("The file could not be recognized as HDR10+ JSON."));
        if (File.Exists(output) && !overwriteApproved) throw new IOException(T("The output file already exists."));
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using var tempOperation = TempArtifactRegistry.BeginOperation();
        var temp = tempOperation.DirectoryPath;
        string stagedOutput = Path.Combine(temp, "output" + (request.MuxContainer ? outputExt : ".hevc"));
        Directory.CreateDirectory(temp);
        _runner.DebugLog?.WriteOptions(new
        {
            request.InputVideo, request.OutputVideo, request.RpuBin, request.Hdr10PlusJson,
            request.ActiveArea, request.DelayFrames, request.EnhancementLayer, request.XmlMetadata,
            request.RemoveHdr10Plus, request.DvProfile, request.InstallFullEnhancementLayer,
            request.ElMethod, request.TargetFps, request.L6Mode, request.FixSceneCuts,
            request.CustomJson, request.CustomLast, request.MuxContainer, GenerateHdrToDv = request.HdrToDvConfig is not null
        });
        var steps = new List<string>();
        void RecordStep(string text) { steps.Add(T(text)); stepCompleted?.Invoke(text); }
        void Release(string? path)
        {
            if (path is not null && Path.GetFullPath(path).StartsWith(temp + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                TempArtifactRegistry.DeleteFile(path);
        }
        try
        {
            var ffprobe = Need("ffprobe.exe"); var dovi = Need("dovi_tool.exe");
            var stream = await ProbeHevcAsync(ffprobe, input, cancellationToken);
            string video = Path.Combine(temp, "video.hevc");
            bool tunneledHdrRemoval = false;
            bool tunneledDvRemoval = false;
            if (raw)
            {
                await using var source = File.OpenRead(input);
                await using var destination = File.Create(video);
                await source.CopyToAsync(destination, cancellationToken);
            }
            else
            {
                if (request.RemoveDv && ext == ".mkv" && stream.SingleVideo)
                {
                    var direct = await _runner.RunAsync(dovi, ["remove", "-i", input, "-o", video],
                        cancellationToken: cancellationToken, captureTerminal: _runner.CaptureFileToolProgress);
                    tunneledDvRemoval = direct.ExitCode == 0 && File.Exists(video) && new FileInfo(video).Length > 0;
                    if (!tunneledDvRemoval && File.Exists(video)) File.Delete(video);
                }
                if (!tunneledDvRemoval)
                    await new ContainerStreamExtractor(_tools, _runner).ExtractVideoAsync(input, stream.Index, video, cancellationToken);
            }
            EnsureNonEmpty(video, T("FFmpeg did not extract a HEVC video stream.")); RecordStep(tunneledDvRemoval ? "Dolby Vision removed" : "HEVC video stream extracted");
            if (request.RemoveHdr10Plus && !tunneledHdrRemoval)
            {
                string cleaned = Path.Combine(temp, "video-without-hdr10plus.hevc");
                await RunChecked(Need("hdr10plus_tool.exe"), new[] { "remove", "-i", video, "-o", cleaned }, cancellationToken);
                EnsureNonEmpty(cleaned, T("hdr10plus_tool did not produce an HDR10+-injected stream."));
                Release(video); video = cleaned;
            }
            if (request.RemoveDv && !tunneledDvRemoval)
            {
                string baseLayer = Path.Combine(temp, "video-without-dv.hevc");
                await RunChecked(dovi, new[] { "remove", "-i", video, "-o", baseLayer }, cancellationToken);
                EnsureNonEmpty(baseLayer, T("Dolby Vision removal failed."));
                Release(video);
                video = baseLayer;
                RecordStep("Dolby Vision removed");
            }
            metadataStarted?.Invoke();

            string? rpu = request.RpuBin is null ? null : Path.GetFullPath(request.RpuBin);
            if (request.XmlMetadata is { } xml)
            {
                rpu = Path.Combine(temp, "rpu-from-xml.bin");
                var xmlArgs = new List<string> { "generate", "--xml", Path.GetFullPath(xml) };
                if (stream.Width > 0) xmlArgs.AddRange(["--canvas-width", stream.Width.ToString(CultureInfo.InvariantCulture)]);
                if (stream.Height > 0) xmlArgs.AddRange(["--canvas-height", stream.Height.ToString(CultureInfo.InvariantCulture)]);
                xmlArgs.AddRange(["--rpu-out", rpu]);
                await RunChecked(dovi, xmlArgs, cancellationToken);
                EnsureNonEmpty(rpu, T("dovi_tool did not generate an RPU from the XML.")); RecordStep("RPU generated from Dolby Vision XML");
            }
            if (request.HdrToDvConfig is { } config && (request.GenerationJson ?? request.Hdr10PlusJson) is { } hdrInput)
            {
                if (rpu is not null || request.EnhancementLayer is not null || request.XmlMetadata is not null)
                    throw new InvalidOperationException(T("Dolby Vision generation requires HDR10+ input without a separate Dolby Vision file."));
                string configPath = Path.Combine(temp, "hdr-to-dv.json");
                await File.WriteAllTextAsync(configPath, config, cancellationToken);
                rpu = Path.Combine(temp, "hdr-to-dv-rpu.bin");
                var hdrInfo = await Hdr10PlusJsonValidator.AnalyzeAsync(hdrInput, cancellationToken);
                var generateArgs = new List<string> { "generate", "-j", configPath, "--hdr10plus-json", Path.GetFullPath(hdrInput) };
                if (hdrInfo.Profile == "A") generateArgs.AddRange(["--hdr10plus-peak-source", "max-scl"]);
                generateArgs.AddRange(["-o", rpu]);
                await RunChecked(dovi, generateArgs, cancellationToken);
                EnsureNonEmpty(rpu, T("Dolby Vision generation from HDR10+ failed."));
                RecordStep("Dolby Vision RPU generated from HDR10+");
            }
            if (request.TargetFps is { } targetRate)
            {
                string changed = Path.Combine(temp, "video-fps.hevc");
                await ChangeFpsAsync(Need("ffmpeg.exe"), video, changed, targetRate, cancellationToken);
                TempArtifactRegistry.DeleteFile(video); Release(video); video = changed;
                RecordStep("Video frame rate changed");
            }
            bool fullEl = request.EnhancementLayer is not null && request.DvProfile == 7 && request.InstallFullEnhancementLayer;
            bool converted = false;
            if (request.EnhancementLayer is { } inputEl && !fullEl)
            {
                rpu = Path.Combine(temp, "rpu-from-el-p8.bin");
                await new RpuExtractor(_tools, _runner).ExtractFromHevcAsync(inputEl, rpu,
                    request.DvProfile == 5 ? 3 : 2, cancellationToken: cancellationToken);
                converted = true;
                RecordStep("RPU extracted from the Enhancement Layer and converted to Profile 8");
            }
            if (fullEl && request.EnhancementLayer is { } layer && request.TargetFps is { } elFps)
            {
                string changed = Path.Combine(temp, "el-fps.hevc");
                await ChangeFpsAsync(Need("ffmpeg.exe"), layer, changed, elFps, cancellationToken);
                request = request with { EnhancementLayer = changed };
            }
            if (fullEl && request.EnhancementLayer is { } elSource && rpu is null &&
                (request.CustomJson is not null || request.L6Mode != 0 || request.FixSceneCuts))
            {
                rpu = Path.Combine(temp, "rpu-el.bin");
                await new RpuExtractor(_tools, _runner).ExtractFromHevcAsync(elSource, rpu, cancellationToken: cancellationToken);
            }
            if (rpu is null && request.EnhancementLayer is null && (request.ExtractSourceRpu || request.ActiveArea is not null || request.CustomJson is not null || request.L6Mode != 0 ||
                (request.VideoAnalysis?.HasDolbyVision == true && (request.FixSceneCuts || (request.RpuDelay ?? request.DelayFrames) != 0 || request.TargetFps is not null))))
            {
                rpu = Path.Combine(temp, "rpu-source.bin");
                await new RpuExtractor(_tools, _runner).ExtractFromHevcAsync(video, rpu, cancellationToken: cancellationToken);
            }
            int rpuDelay = request.RpuDelay ?? request.DelayFrames;
            if (rpu is not null)
            {
                var editor = new RpuEditor(_tools, _runner);
                if (request.CustomJson is { } firstJson && !request.CustomLast)
                {
                    string edited = Path.Combine(temp, "rpu-custom-first.bin");
                    await editor.EditCustomJsonAsync(rpu, firstJson, edited, cancellationToken: cancellationToken);
                    Release(rpu); rpu = edited; RecordStep("Custom RPU edit applied");
                }
                (double Max, double Min, double Cll, double Fall)? level6 = null;
                if (request.L6Mode == 1)
                {
                    var l6 = await ReadVideoL6Async(input, request.VideoAnalysis, cancellationToken);
                    level6 = (l6.Max, l6.Min, l6.Cll, l6.Fall);
                }
                bool fixScenes = request.FixSceneCuts || rpuDelay != 0 || request.TargetFps is not null;
                bool customLast = request.CustomJson is not null && request.CustomLast;
                // Positive delay duplicates encoded RPUs after scene-cut edits.
                // Its duplicated leading frames need a separate flag correction.
                bool combineScenes = fixScenes && !customLast && rpuDelay <= 0;
                if (request.ActiveArea is not null || rpuDelay != 0 || level6.HasValue || combineScenes)
                {
                    string edited = Path.Combine(temp, "rpu-combined.bin");
                    await editor.ApplyChangesAsync(rpu, edited, request.ActiveArea, rpuDelay, level6,
                        combineScenes, cancellationToken);
                    Release(rpu); rpu = edited;
                    if (request.ActiveArea is not null) RecordStep("RPU Active Area applied");
                    if (rpuDelay != 0) RecordStep("RPU frame delay applied");
                    if (level6.HasValue) RecordStep("Video HDR metadata copied to RPU Level 6");
                    if (combineScenes) RecordStep("RPU scene-cut flags corrected");
                }
                if (request.CustomJson is { } lastJson && customLast)
                {
                    string edited = Path.Combine(temp, "rpu-custom-last.bin");
                    await editor.EditCustomJsonAsync(rpu, lastJson, edited, cancellationToken: cancellationToken);
                    Release(rpu); rpu = edited; RecordStep("Custom RPU edit applied");
                }
                if (fixScenes && !combineScenes)
                {
                    string edited = Path.Combine(temp, "rpu-scene-fixed.bin");
                    await editor.FixSceneCutsAsync(rpu, edited, rpuDelay > 0 ? rpuDelay : null, cancellationToken);
                    Release(rpu); rpu = edited; RecordStep("RPU scene-cut flags corrected");
                }
            }
            if (rpu is not null && request.L6Mode == 2)
            {
                var l6 = await ReadRpuL6Async(rpu, cancellationToken);
                string edited = Path.Combine(temp, "video-hdr.hevc");
                await EditVideoHdrAsync(video, edited, l6, temp, cancellationToken);
                TempArtifactRegistry.DeleteFile(video); video = edited;
                RecordStep("RPU Level 6 metadata copied to video HDR");
            }
            if (fullEl && request.EnhancementLayer is { } enhancement)
            {
                string el = Path.GetFullPath(enhancement);
                if (rpu is not null)
                {
                    string injectedEl = Path.Combine(temp, "enhancement-rpu.hevc");
                    await RunChecked(dovi, new[] { "inject-rpu", el, "--rpu-in", rpu, "-o", injectedEl }, cancellationToken);
                    EnsureNonEmpty(injectedEl, T("dovi_tool did not inject the RPU into the Enhancement Layer.")); el = injectedEl; RecordStep("Dolby Vision RPU injected into Enhancement Layer");
                }
                string muxedLayers = Path.Combine(temp, "video-with-enhancement-layer.hevc");
                var muxArgs = new List<string>();
                if (request.RemoveHdr10Plus) muxArgs.Add("--drop-hdr10plus");
                muxArgs.Add("mux");
                if (request.ElMethod == ElInjectionMethod.MakeMkv) muxArgs.Add("--eos-before-el");
                else if (request.ElMethod == ElInjectionMethod.DisableAud) muxArgs.Add("--no-add-aud");
                muxArgs.AddRange(["--bl", video, "--el", el]);
                muxArgs.AddRange(["-o", muxedLayers]);
                await RunChecked(dovi, muxArgs, cancellationToken);
                EnsureNonEmpty(muxedLayers, T("dovi_tool did not mux the Enhancement Layer.")); Release(video); video = muxedLayers; RecordStep("Dolby Vision Enhancement Layer muxed"); rpu = null;
            }
            if (rpu is not null)
            {
                string injected = Path.Combine(temp, "video-rpu.hevc");
                var injectArgs = new List<string>();
                if (request.RemoveHdr10Plus) injectArgs.Add("--drop-hdr10plus");
                injectArgs.AddRange(["inject-rpu", video, "--rpu-in", rpu, "-o", injected]);
                await RunChecked(dovi, injectArgs, cancellationToken);
                EnsureNonEmpty(injected, T("dovi_tool did not produce an RPU-injected stream.")); Release(video); video = injected; RecordStep("Dolby Vision RPU injected");
                if (!converted && request.DvProfile is int profile && profile != 8)
                {
                    string convertedVideo = Path.Combine(temp, "video-p8.hevc");
                    await RunChecked(dovi, new[] { "-m", profile == 5 ? "3" : "2", "convert", "-i", video, "-o", convertedVideo }, cancellationToken);
                    EnsureNonEmpty(convertedVideo, T("dovi_tool did not produce the converted Profile 8 stream."));
                    Release(video); video = convertedVideo;
                    RecordStep("Dolby Vision converted to Profile 8");
                }
            }

            if (!string.IsNullOrWhiteSpace(request.Hdr10PlusJson))
            {
                string json = Path.GetFullPath(request.Hdr10PlusJson);
                if (request.DelayFrames != 0)
                {
                    var editJson = Path.Combine(temp, "hdr10plus-edit.json");
                    object edit = request.DelayFrames < 0
                        ? new { remove = new[] { "0-" + (-(long)request.DelayFrames - 1).ToString(CultureInfo.InvariantCulture) } }
                        : new { duplicate = new[] { new { source = 0, offset = 0, length = request.DelayFrames } } };
                    await File.WriteAllTextAsync(editJson, JsonSerializer.Serialize(edit), cancellationToken);
                    _runner.DebugLog?.WriteJsonFile(editJson);
                    string adjusted = Path.Combine(temp, "hdr10plus-delayed.json");
                    await RunChecked(Need("hdr10plus_tool.exe"), new[] { "editor", "-i", json, "-j", editJson, "-o", adjusted }, cancellationToken);
                    EnsureNonEmpty(adjusted, T("hdr10plus_tool could not apply the JSON frame delay.")); json = adjusted; RecordStep("HDR10+ frame delay applied");
                }
                string injected = Path.Combine(temp, "video-hdr10plus.hevc");
                await RunChecked(Need("hdr10plus_tool.exe"), new[] { "inject", "-i", video, "-j", json, "-o", injected }, cancellationToken);
                EnsureNonEmpty(injected, T("hdr10plus_tool did not produce an HDR10+-injected stream.")); Release(video); video = injected; RecordStep("HDR10+ SEI injected");
            }

            muxing?.Invoke();
            if (!request.MuxContainer)
            {
                _runner.NotifyOutputSaving();
                await using var from = File.OpenRead(video);
                await using var to = File.Create(stagedOutput);
                byte[] buffer = new byte[1024 * 1024];
                long copied = 0, length = from.Length;
                int count;
                while ((count = await from.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await to.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    copied += count;
                    if (length > 0) copyProgress?.Invoke(copied * 100.0 / length);
                }
            }
            else if (raw)
            {
                if (stream.FrameRate <= 0 && request.TargetFps is null) throw new InvalidDataException(T("The video frame rate could not be determined."));
                string fps = MuxFrameRate(request.TargetFps, stream.FrameRate);
                if (outputExt == ".mkv")
                    await RunChecked(Need("mkvmerge.exe"), new[] { "--output", stagedOutput, "--default-duration", "0:" + fps + "fps", video }, cancellationToken);
                else
                    await RunChecked(Need("mp4box.exe"), new[] { "-add", video + ":fps=" + fps, "-new", stagedOutput }, cancellationToken);
            }
            else if (outputExt == ".mkv")
            {
                await RunChecked(Need("mkvmerge.exe"), new[] { "--gui-mode", "--ui-language", "en", "--priority", "higher", "--output", stagedOutput, "--stop-after-video-ends", "--no-video", "(", input, ")", "--language", "0:und", "--compression", "0:none", "(", video, ")", "--track-order", "1:0" }, cancellationToken);
            }
            else
            {
                string tempMp4 = Path.Combine(temp, "source-no-video.mp4");
                await RunChecked(Need("mp4box.exe"), new[] { "-rem", "1", input, "-out", tempMp4 }, cancellationToken);
                EnsureNonEmpty(tempMp4, T("MP4Box could not prepare the source container."));
                var fps = MuxFrameRate(request.TargetFps, stream.FrameRate > 0 ? stream.FrameRate : 25);
                await RunChecked(Need("mp4box.exe"), new[] { "-add", $"{video}:fps={fps}:name=", tempMp4, "-out", stagedOutput }, cancellationToken);
            }
            EnsureNonEmpty(stagedOutput, T("Muxing did not produce an output file."));
            stepCompleted?.Invoke("Moving output file to destination");
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Run(() => File.Move(stagedOutput, output, overwriteApproved));
            RecordStep("Output container muxed");
            watch.Stop(); return new InjectorResult(output, watch.Elapsed, steps);
        }
        finally { try { if (File.Exists(stagedOutput)) File.Delete(stagedOutput); } catch { } try { Directory.Delete(temp, true); } catch { } }
    }

    private static string MuxFrameRate(string? target, double fallback)
    {
        double rate = target switch { "24000/1001" => 24000.0 / 1001, "24" => 24, "25" => 25, _ => fallback };
        return rate.ToString("0.########", CultureInfo.InvariantCulture);
    }

    private async Task ChangeFpsAsync(string ffmpeg, string input, string output, string fps, CancellationToken token)
    {
        if (fps is not ("24000/1001" or "24" or "25")) throw new ArgumentOutOfRangeException(nameof(fps));
        await RunChecked(ffmpeg, [.. _runner.FfmpegProgressArguments, "-v", "error", "-i", input, "-an", "-sn", "-dn", "-c:v", "copy",
            "-bsf:v", $"hevc_metadata=tick_rate={fps}:num_ticks_poc_diff_one=1", "-f", "hevc", output], token);
        EnsureNonEmpty(output, T("Frame-rate conversion did not produce a video stream."));
    }

    private sealed record L6Values(double Max, double Min, double Cll, double Fall);
    private async Task<L6Values> ReadVideoL6Async(string input, VideoAnalysisResult? analysis, CancellationToken token)
    {
        string lum, cll, fall;
        if (analysis is not null)
        {
            var track = analysis.VideoTracks.FirstOrDefault();
            string Field(string key, string fallback) => track?.Fields.GetValueOrDefault(key) is { Length: > 0 } value ? value : fallback;
            lum = Field("MasteringDisplay_Luminance", analysis.MasteringLuminance);
            cll = Field("MaxCLL", analysis.MaxCll);
            fall = Field("MaxFALL", analysis.MaxFall);
        }
        else
        {
            using var mediaInfo = await MediaInfoSession.OpenAsync(input, token);
            async Task<string> Read(string field)
            {
                var result = await mediaInfo.QueryAsync( new[] { $"--output=Video;%{field}%", input }, cancellationToken: token);
                return result.ExitCode == 0 ? result.StandardOutput.Trim().Split('\n')[0].Trim() : string.Empty;
            }
            lum = await Read("MasteringDisplay_Luminance");
            cll = await Read("MaxCLL"); fall = await Read("MaxFALL");
        }
        static double? Number(string value)
        {
            var match = System.Text.RegularExpressions.Regex.Match(value, @"\d+(?:[.,]\d+)?");
            return double.TryParse(match.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
        }
        double? Mastering(string field)
        {
            var match = System.Text.RegularExpressions.Regex.Match(lum, field + @"\s*:\s*(\d+(?:[.,]\d+)?)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return match.Success ? Number(match.Groups[1].Value) : null;
        }
        var min = Mastering("min"); var max = Mastering("max");
        if (min is null || max is null || max <= 0 || min < 0 || min > max || max > 65535 || min * 10000 > 65535)
            throw new InvalidDataException(T("The source video does not contain valid HDR mastering luminance metadata."));
        // Content light levels are optional in HDR; zero represents an unspecified L6 value.
        return new L6Values(Math.Round(max.Value), Math.Round(min.Value * 10000),
            Math.Clamp(Math.Round(Number(cll) ?? 0), 0, 65535), Math.Clamp(Math.Round(Number(fall) ?? 0), 0, 65535));
    }

    private async Task<L6Values> ReadRpuL6Async(string rpu, CancellationToken token)
    {
        var result = await _runner.RunAsync(Need("dovi_tool.exe"), new[] { "info", "-i", rpu, "-f", "0" }, cancellationToken: token);
        if (result.ExitCode != 0) throw new InvalidDataException(T("Could not read RPU Level 6 metadata."));
        string json = result.StandardOutput;
        double Get(string key)
        {
            var match = System.Text.RegularExpressions.Regex.Match(json, key + @"\x22\s*:\s*(\d+(?:\.\d+)?)");
            if (!match.Success || !double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException(T("The RPU does not contain complete Level 6 metadata."));
            return value;
        }
        return new L6Values(Get("max_display_mastering_luminance"), Get("min_display_mastering_luminance"),
            Get("max_content_light_level"), Get("max_frame_average_light_level"));
    }

    private static Task EditVideoHdrAsync(string input, string output, L6Values l6, string temp, CancellationToken token)
        => HevcHdrEditor.EditAsync(input, output, l6.Min / 10000, l6.Max, l6.Cll, l6.Fall, token);

    private string Need(string name) => _tools.Find(name) ?? throw new FileNotFoundException(T("Required tool '{0}' is missing from the tools folder.", name));
    private async Task RunChecked(string exe, IEnumerable<string> args, CancellationToken token)
    {
        await _runner.RunRequiredAsync(exe, args, result => new InvalidOperationException(T("{0} failed (exit {1}).\n{2}\n{3}", Path.GetFileName(exe), result.ExitCode, result.StandardError, result.StandardOutput).Trim()), cancellationToken: token);
    }
    private static void EnsureNonEmpty(string path, string message) { if (!File.Exists(path) || new FileInfo(path).Length == 0) throw new InvalidDataException(message); }
    private sealed record StreamInfo(int Index, double FrameRate, int Width, int Height, bool SingleVideo);
    private async Task<StreamInfo> ProbeHevcAsync(string ffprobe, string input, CancellationToken token)
    {
        var result = await _runner.RunAsync(ffprobe, new[] { "-v", "error", "-show_streams", "-show_entries", "stream=index,codec_type,codec_name,width,height,avg_frame_rate,r_frame_rate", "-of", "json", input }, cancellationToken: token);
        if (result.ExitCode != 0) throw new InvalidOperationException(T("ffprobe failed: ") + result.StandardError);
        using var doc = JsonDocument.Parse(result.StandardOutput);
        var candidates = doc.RootElement.GetProperty("streams").EnumerateArray().Where(s => s.TryGetProperty("codec_type", out var t) && t.GetString() == "video" && s.TryGetProperty("codec_name", out var c) && c.GetString() == "hevc").ToArray();
        if (candidates.Length == 0) throw new InvalidDataException(T("No HEVC/H.265 video stream found in the input container."));
        var selected = candidates.OrderByDescending(s => (s.TryGetProperty("width", out var w) ? w.GetInt32() : 0) * (s.TryGetProperty("height", out var h) ? h.GetInt32() : 0)).First();
        int index = selected.GetProperty("index").GetInt32();
        double rate = ParseRate(selected, "avg_frame_rate"); if (rate <= 0) rate = ParseRate(selected, "r_frame_rate");
        return new StreamInfo(index, rate, selected.TryGetProperty("width", out var width) ? width.GetInt32() : 0, selected.TryGetProperty("height", out var height) ? height.GetInt32() : 0, doc.RootElement.GetProperty("streams").EnumerateArray().Count(s => s.TryGetProperty("codec_type", out var type) && type.GetString() == "video") == 1);
    }
    private static double ParseRate(JsonElement stream, string key)
    {
        if (!stream.TryGetProperty(key, out var value)) return 0;
        var parts = (value.GetString() ?? "").Split('/');
        return parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d != 0 ? n / d : 0;
    }
}


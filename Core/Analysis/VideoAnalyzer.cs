using System.Globalization;
using System.Text.Json;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using DDVT.Toolset.Core.Media;

namespace DDVT.Toolset.Core.Analysis;

public sealed class AnalysisDeclinedException : Exception
{
    public AnalysisDeclinedException() : base(T("Analysis was declined by the user.")) { }
}

public sealed class UnsupportedVideoInputException : Exception { }

public enum RpuInspection { NotDetected, Read, Failed }
public sealed record RpuTrackResult(int VideoOrdinal, int StreamIndex, string Frames, RpuAnalysis? Analysis, string Status);

public sealed record ChapterInfo(double StartSeconds, string Title, string Language)
{
    public IReadOnlyList<ChapterTitle> Titles { get; init; } = Array.Empty<ChapterTitle>();
}

public sealed record MediaTrackInfo(IReadOnlyDictionary<string, string> Fields, string DetectedFormat = "", string DolbyVisionProfile = "");

public sealed record VideoAnalysisResult(
    string FileName, string Container, string VideoCount, string HdrFormat, string DolbyVisionProfile,
    string Resolution, string Codec, string FrameRate, string FrameCount, string MaxCll, string MaxFall,
    string MasteringPrimaries, string MasteringLuminance, string RpuProfile, string RpuDmVersion,
    string RpuSampleFrames, string RpuShotCount, string RpuMasteringDisplay, string RpuL1ContentLightLevel,
    string RpuL5Offsets, string RpuL6Metadata, string RpuL2Trims, string RpuActiveArea, string DetectedActiveArea, string RpuSampleStatus,
    string DetectedFormat, ActiveArea? DetectedAreaValues, ActiveArea? RpuActiveAreaValues, bool HasMultipleActiveAreas, bool AllSamplesDifferFromRpu,
    IReadOnlyList<MediaTrackInfo> VideoTracks, IReadOnlyList<MediaTrackInfo> AudioTracks, IReadOnlyList<MediaTrackInfo> SubtitleTracks, bool ChaptersPresent,
    double DurationSeconds, bool IsRawElementaryStream, string RawStreamDuration, bool IsEnhancementLayer,
    StreamAnalysisResult? StreamLayout = null)
{
    public string NativeMediaInfoReport { get; init; } = "";
    public RpuInspection RpuInspection { get; init; } = RpuInspection.NotDetected;
    public IReadOnlyList<RpuTrackResult> RpuTracks { get; init; } = Array.Empty<RpuTrackResult>();
    public int? SelectedVideoStreamIndex { get; init; }
    public IReadOnlyDictionary<string, string> SourceDetails { get; init; } = new Dictionary<string, string>();
    public string? RpuElType { get; init; }
    public string RpuL9MasteringDcp { get; init; } = "N/A";
    public IReadOnlyList<ChapterInfo> Chapters { get; init; } = Array.Empty<ChapterInfo>();
    // Container samples describe metadata only. Frame totals refer to the video
    // carrying the RPU, including the separate EL in a dual-layer container.
    public string RpuFrames
    {
        get
        {
            bool profile7 = System.Text.RegularExpressions.Regex.IsMatch(RpuProfile, @"^7(?:\.|$)") ||
                DolbyVisionProfile.StartsWith("Profile 7", StringComparison.OrdinalIgnoreCase);
            if (RpuTracks.Count > 0) return RpuTracks[0].Frames;
            if (profile7 && StreamLayout?.IsDualLayer == true)
            {
                int ordinal = StreamLayout.AllVideoStreams.ToList()
                    .FindIndex(stream => stream.Index == StreamLayout.EnhancementLayerIndex);
                if (VideoTracks.Count == 1) return ValidFrames(VideoTracks[0].Fields.GetValueOrDefault("FrameCount"));
                if (ordinal >= 0 && ordinal < VideoTracks.Count)
                    return ValidFrames(VideoTracks[ordinal].Fields.GetValueOrDefault("FrameCount"));
                return "N/A";
            }

            if (IsRawElementaryStream) return ValidFrames(RpuSampleFrames);
            if (VideoTracks.Count > 1)
            {
                if (profile7)
                {
                    // Some containers expose a cropped 4K base layer, so the
                    // strict dual-layer classifier may not identify the EL.
                    int elOrdinal = StreamLayout?.AllVideoStreams.ToList()
                        .FindIndex(stream => stream.Width == 1920 && stream.Height == 1080) ?? -1;
                    if (elOrdinal >= 0 && elOrdinal < VideoTracks.Count)
                        return ValidFrames(VideoTracks[elOrdinal].Fields.GetValueOrDefault("FrameCount"));
                    var elTrack = VideoTracks.FirstOrDefault(t =>
                        t.Fields.GetValueOrDefault("Width") == "1920" &&
                        t.Fields.GetValueOrDefault("Height") == "1080");
                    return elTrack is null ? "N/A" : ValidFrames(elTrack.Fields.GetValueOrDefault("FrameCount"));
                }
                var track = VideoTracks.FirstOrDefault(t =>
                    t.DetectedFormat.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase) ||
                    t.DolbyVisionProfile.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase));
                if (track is not null) return ValidFrames(track.Fields.GetValueOrDefault("FrameCount"));
                return "N/A";
            }
            if (VideoTracks.Count == 1)
            {
                string count = ValidFrames(VideoTracks[0].Fields.GetValueOrDefault("FrameCount"));
                if (count != "N/A") return count;
            }
            return ValidFrames(FrameCount);
        }
    }

    private static string ValidFrames(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long count) && count > 0
            ? count.ToString(CultureInfo.InvariantCulture) : "N/A";
    // PQ/BT.2020 can be signalled without static HDR10 metadata.
    public bool HasPqSignal => DetectedFormat == "PQ" ||
        VideoTracks.Any(t => VideoAnalyzer.IsPqBt2020(t.Fields));

    public bool HasHdr10Base => !IsEnhancementLayer &&
        !DolbyVisionProfile.StartsWith("Profile 5", StringComparison.OrdinalIgnoreCase) && RpuProfile != "5" &&
        (DetectedFormat.Contains("HDR10", StringComparison.OrdinalIgnoreCase) || HasPqSignal);
    public bool HasHdr10Plus
    {
        get
        {
            static bool IsHdr10Plus(string? value) => value is not null &&
                (value.Contains("HDR10+", StringComparison.OrdinalIgnoreCase) ||
                 value.Contains("HDR10Plus", StringComparison.OrdinalIgnoreCase) ||
                 System.Text.RegularExpressions.Regex.IsMatch(value,
                     @"(?i)ST\s*2094\s*(?:-\s*40|App(?:lication)?\s*4\b)"));
            if (IsHdr10Plus(DetectedFormat) || IsHdr10Plus(HdrFormat)) return true;
            return VideoTracks.Any(track => IsHdr10Plus(track.DetectedFormat) ||
                track.Fields.Where(entry => entry.Key.StartsWith("HDR_Format", StringComparison.OrdinalIgnoreCase))
                    .Any(entry => IsHdr10Plus(entry.Value)));
        }
    }
    public bool HasDolbyVision => DetectedFormat.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase)
        || int.TryParse(RpuProfile, out _)
        || DolbyVisionProfile.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)
        || VideoTracks.Any(t => t.DetectedFormat.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Native C# video metadata analysis and stream classification.</summary>
public sealed class VideoAnalyzer
{
    public const string UnrecognizedFormat = "N/A";
    public static bool HasVideoStream(IReadOnlyList<MediaTrackInfo> tracks) =>
        tracks.Any(track =>
            (track.Fields.TryGetValue("Format", out string? format) && !string.IsNullOrWhiteSpace(format) &&
             !format.Equals("N/A", StringComparison.OrdinalIgnoreCase)) ||
            (int.TryParse(track.Fields.GetValueOrDefault("Width"), out int width) && width > 0 &&
             int.TryParse(track.Fields.GetValueOrDefault("Height"), out int height) && height > 0));
    public static string GetVideoCodecName(string? codec)
    {
        if (string.IsNullOrWhiteSpace(codec)) return "N/A";
        string name = System.Text.RegularExpressions.Regex.Split(codec.Trim(),
            @"-(?=\d+\s*bits?\b|YUV\b|RGB\b|Gray\b)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)[0].Trim();
        if (name.Equals("VC1", StringComparison.OrdinalIgnoreCase) || name.Equals("WVC1", StringComparison.OrdinalIgnoreCase))
            return "VC-1";
        return string.IsNullOrWhiteSpace(name) || name.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? "N/A" : name;
    }

    public static bool IsUnknownVideoCodec(MediaTrackInfo? track, string? fallback = null)
    {
        string format = GetVideoCodecName(track?.Fields.GetValueOrDefault("Format"));
        return format.Equals("N/A", StringComparison.OrdinalIgnoreCase) &&
            GetVideoCodecName(fallback).Equals("N/A", StringComparison.OrdinalIgnoreCase);
    }
    private readonly ToolLocator _tools;
    private readonly ProcessRunner _runner;
    private readonly string _moduleName;
    private readonly bool _skipUnsupportedInputs;
    public VideoAnalyzer(ToolLocator tools, ProcessRunner runner, string moduleName = "MediaInfo", bool skipUnsupportedInputs = false) { _tools = tools; _runner = runner; _moduleName = moduleName; _skipUnsupportedInputs = skipUnsupportedInputs; }

    public async Task<VideoAnalysisResult> AnalyzeAsync(string path, CancellationToken token = default,
        Action<string>? ffprobeStatus = null, Action<string>? analysisStatus = null, bool analyzeActiveArea = true)
    {
        path = Path.GetFullPath(path);
        using var videoActivity = AnalysisActivity.Start(path, AnalysisKind.Video);
        var debugLog = new AnalysisDebugLog(path, _moduleName, "Video and RPU analysis");
        _runner.DebugLog = debugLog;
        using var silentAnalysis = debugLog.SuppressAnalysisWrites();
        if (!File.Exists(path)) throw new FileNotFoundException(T("Input video not found."), path);
        using var mediaInfo = await MediaInfoSession.OpenAsync(path, token);
        // Three source queries and ten video fields, including duration on either input path.
        int fieldsRead = 0;
        void QueryCompleted() => videoActivity.ReportProgress(++fieldsRead * 100d / 13);
        async Task<string> Read(string field, bool writeToDebugLog = true)
        {
            var r = await mediaInfo.QueryAsync( new[] { $"--output=Video;{field}", path }, cancellationToken: token);
            QueryCompleted();
            var line = r.ExitCode == 0 ? r.StandardOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() : null;
            string value = string.IsNullOrWhiteSpace(line) ? "N/A" : line;
            if (writeToDebugLog)
                debugLog.Write("MediaInfo " + field, $"Exit code: {r.ExitCode}\nValue: {value}\nSTDERR: {r.StandardError}");
            return value;
        }
        var general = await mediaInfo.QueryAsync( new[] { "--output=General;%VideoCount%", path }, cancellationToken: token);
        QueryCompleted();
        string videoCount = general.ExitCode == 0 ? general.StandardOutput.Trim().Split(new[] {'\r','\n'}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "N/A" : "N/A";
        debugLog.Write("MediaInfo VideoCount", $"Exit code: {general.ExitCode}\nValue: {videoCount}\nSTDERR: {general.StandardError}");
        var mediaDetails = await ReadMediaInfoTracksAsync(mediaInfo, path, token, debugLog);
        QueryCompleted();
        var sourceDetails = await ReadSourceDetailsAsync(mediaInfo, path, token);
        QueryCompleted();
        if (!HasVideoStream(mediaDetails.VideoTracks))
        {
            if (_skipUnsupportedInputs) videoActivity.Skip();
            throw new UnsupportedVideoInputException();
        }
        var chapters = mediaDetails.ChaptersPresent && !IsRawElementaryStreamPath(path)
            ? await ReadChaptersAsync(path, token) : Array.Empty<ChapterInfo>();
        string hdr = await Read("%HDR_Format_String%");
        string dvProfileText = await Read("%HDR_Format_Profile%");
        string width = await Read("%Width%"); string height = await Read("%Height%");
        // Video-level Duration is concatenated by MediaInfo for multiple video tracks.
        // General duration is a single container value, including for dual-layer files.
        string durationText;
        if (!IsRawElementaryStreamPath(path))
        {
            var generalDuration = await mediaInfo.QueryAsync(
                new[] { "--output=General;%Duration%", path }, cancellationToken: token);
            QueryCompleted();
            durationText = generalDuration.ExitCode == 0 ? generalDuration.StandardOutput.Trim() : string.Empty;
        }
        else durationText = await Read("%Duration%", writeToDebugLog: false);
        double durationSeconds = double.TryParse(durationText, NumberStyles.Float, CultureInfo.InvariantCulture, out var durationMs)
            && double.IsFinite(durationMs) && durationMs > 0 ? durationMs / 1000.0 : 0;
        var bluRaySelection = BluRayPlaylists.GetSelection(path);
        if (bluRaySelection is not null)
        {
            durationSeconds = bluRaySelection.Playlist.Duration.TotalSeconds;
            var playlistDetails = new Dictionary<string, string>(sourceDetails)
            {
                ["Duration"] = TimeSpan.FromSeconds(durationSeconds).ToString("c", CultureInfo.InvariantCulture)
            };
            sourceDetails = playlistDetails;
        }
        string codec = await Read("%Format%-%BitDepth%Bit-%ColorSpace%-%ChromaSubsampling%");
        string fps = await Read("%FrameRate_String%"); string frames = await Read("%FrameCount%");
        // Use MediaInfo's display-ready JSON strings (including cd/m2), not raw numeric tags.
        var firstVideoFields = mediaDetails.VideoTracks.FirstOrDefault()?.Fields;
        string maxCll = firstVideoFields is not null && firstVideoFields.TryGetValue("MaxCLL_String", out var maxCllString)
            ? maxCllString : "N/A";
        string maxFall = firstVideoFields is not null && firstVideoFields.TryGetValue("MaxFALL_String", out var maxFallString)
            ? maxFallString : "N/A";
        debugLog.Write("MediaInfo HDR light levels", $"MaxCLL_String: {maxCll}\\nMaxFALL_String: {maxFall}");
        string primaries = await Read("%MasteringDisplay_ColorPrimaries%");
        string luminance = await Read("%MasteringDisplay_Luminance%");
        string extension = Path.GetExtension(path).ToLowerInvariant();
        bool isRawElementaryStream = extension is ".hevc" or ".h265" or ".265" or ".h264" or ".264" or ".avc";
        string sampleStatus = string.Empty;
        // Counting a RAW elementary stream can take a long time. It is deferred to
        // the explicit Active Area action; auto Video/RPU analysis stays lightweight.
        if (isRawElementaryStream) frames = string.Empty;
        string profile = ParseDvProfile(dvProfileText, hdr);
        string detected = DetectFormat(hdr, dvProfileText, firstVideoFields);
        string rpuL9 = "N/A";
        string? rpuElType = null;
        string rpuProfile = "N/A", dmVersion = "N/A", rpuFrames = "N/A", rpuShotCount = "N/A", rpuMastering = "N/A", rpuL1 = "N/A", rpuL5 = "N/A", rpuL6 = "N/A", rpuL2 = "N/A", activeArea = "N/A", detectedArea = "N/A";
        ActiveArea? detectedAreaValues = null;
        ActiveArea? rpuActiveAreaValues = null;
        bool hasMultipleActiveAreas = false;
        bool allSamplesDifferFromRpu = false;

        // Profile 7 dual-layer files expose BL and EL as separate HEVC video streams.
        // MediaInfo can concatenate their dimensions, so inspect individual streams with ffprobe.
        StreamAnalysisResult? streamLayout = null;
        if ((int.TryParse(videoCount, out int videoStreamCount) && videoStreamCount > 1) || extension is ".m2ts" or ".mts")
            streamLayout = await new StreamAnalyzer(_tools, _runner).AnalyzeAsync(path, token,
                knownVideoCount: int.TryParse(videoCount, out int count) ? count : null, mediaTracks: mediaDetails.VideoTracks);
        if (streamLayout is not null)
        {
            foreach (var (stream, ordinal) in streamLayout.AllVideoStreams.Select((stream, ordinal) => (stream, ordinal)))
            {
                string role = streamLayout.IsDualLayer
                    ? stream.Index == streamLayout.EnhancementLayerIndex ? "EL / RPU" : "BL"
                    : "Video";
                string id = stream.TransportId is int pid ? $"{pid} (0x{pid:X})" : "N/A";
                string trackFrames = ordinal < mediaDetails.VideoTracks.Count
                    ? mediaDetails.VideoTracks[ordinal].Fields.GetValueOrDefault("FrameCount", "N/A") : "N/A";
                debugLog.Write($"Video #{ordinal + 1}",
                    $"FFprobe index: {stream.Index}\nStream ID: {id}\nRole: {role}\nCodec: {stream.CodecName}\nResolution: {stream.Width} × {stream.Height}\nFrames: {trackFrames}");
            }
        }
        bool isDualLayer = streamLayout?.IsDualLayer == true;
        IReadOnlyList<MediaTrackInfo> analysisTracks = mediaDetails.VideoTracks;
        if (streamLayout is not null && streamLayout.AllVideoStreams.Count > 1 && analysisTracks.Count < streamLayout.AllVideoStreams.Count)
        {
            analysisTracks = await ReadSeparateVideoTracksAsync(path, streamLayout, analysisTracks, token, debugLog);
            videoCount = analysisTracks.Count.ToString(CultureInfo.InvariantCulture);
        }
        var rpuTrackResults = new List<RpuTrackResult>();
        int[] dvOrdinals = Enumerable.Range(0, analysisTracks.Count).Where(i =>
            analysisTracks[i].Fields.GetValueOrDefault("HDR_Format_String", "").Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase) ||
            analysisTracks[i].Fields.GetValueOrDefault("HDR_Format", "").Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase)).ToArray();
        int StreamIndex(int ordinal) => streamLayout is not null && ordinal < streamLayout.AllVideoStreams.Count
            ? streamLayout.AllVideoStreams[ordinal].Index : ordinal;
        int primaryOrdinal = isDualLayer && streamLayout is not null
            ? streamLayout.AllVideoStreams.ToList().FindIndex(v => v.Index == streamLayout.EnhancementLayerIndex)
            : dvOrdinals.FirstOrDefault();
        if (primaryOrdinal < 0) primaryOrdinal = 0;
        int? rpuStreamIndex = streamLayout is not null ? StreamIndex(primaryOrdinal) : null;
        static string TrackFrames(MediaTrackInfo track) =>
            long.TryParse(track.Fields.GetValueOrDefault("FrameCount"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) && n > 0
                ? n.ToString(CultureInfo.InvariantCulture) : "N/A";
        if (isDualLayer && profile.StartsWith("Profile 7", StringComparison.Ordinal))
            profile = "Profile 7 (Dual Layer)"; // Replaced with the actual MEL/FEL type after RPU inspection.

        // Container RPU inspection is only useful when MediaInfo reports Dolby Vision.
        // Raw HEVC can carry RPU metadata without a container-level HDR format tag.
        bool dolbyVisionReported = hdr.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase) ||
            analysisTracks.Any(track => track.Fields.GetValueOrDefault("HDR_Format_String", string.Empty)
                .Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase));
        if (dolbyVisionReported && streamLayout is { HevcStreams.Count: > 1 })
        {
            var confirmed = await RpuStreamDetector.FindAsync(path, _tools, _runner, token);
            if (confirmed.Length > 0)
            {
                rpuStreamIndex = confirmed.Contains(rpuStreamIndex ?? -1) ? rpuStreamIndex : confirmed[0];
                int ordinal = streamLayout.AllVideoStreams.ToList().FindIndex(s => s.Index == rpuStreamIndex);
                if (ordinal >= 0) primaryOrdinal = ordinal;
            }
        }
        RpuInspection rpuInspection = RpuInspection.NotDetected;
        bool shouldCheckRpu = dolbyVisionReported || extension is ".hevc" or ".h265" or ".265";
        if (shouldCheckRpu)
        {
            bool rpuExpected = dolbyVisionReported;
            bool rpuFound = false;
            try
            {
                var sampleAnalyzer = new RpuSampleAnalyzer(_tools, _runner);
                using var rpuActivity = AnalysisActivity.Start(path, AnalysisKind.Rpu);
                (RpuAnalysis? analysis, string status) result;
                try
                {
                    result = await sampleAnalyzer.AnalyzeAsync(path, token, rpuStreamIndex,
                        message =>
                        {
                            if (message.EndsWith("|ANALYZING", StringComparison.Ordinal)) rpuFound = true;
                            analysisStatus?.Invoke(message);
                        }, debugLog, rpuExpected, singleVideo: videoCount == "1");
                }
                catch when (!rpuExpected && !rpuFound) { rpuActivity.Skip(); throw; }
                var (analysis, status) = result;
                if (!isRawElementaryStream && primaryOrdinal < analysisTracks.Count && (isDualLayer || dvOrdinals.Length > 0))
                    rpuTrackResults.Add(new RpuTrackResult(primaryOrdinal, StreamIndex(primaryOrdinal),
                        TrackFrames(analysisTracks[primaryOrdinal]), analysis, status));
                if (analysis is not null) { rpuInspection = RpuInspection.Read; rpuActivity.Complete(); }
                else if (status == T("No Dolby Vision RPU detected.")) { rpuInspection = RpuInspection.NotDetected; rpuActivity.Skip(); }
                else rpuInspection = RpuInspection.Failed;
                sampleStatus = status;
                if (analysis is not null)
                {
                    rpuProfile = analysis.Profile ?? "N/A";
                    rpuElType = analysis.ElType;
                    if (System.Text.RegularExpressions.Regex.IsMatch(analysis.Profile ?? string.Empty, @"^\s*7(?:\.|$)"))
                        profile = analysis.ElType is "MEL" or "FEL"
                            ? isDualLayer
                                ? $"Profile 7 {analysis.ElType} (Dual Layer)"
                                : $"Profile 7 {analysis.ElType}"
                            : isDualLayer ? "Profile 7 (Dual Layer)" : "Profile 7";
                    dmVersion = analysis.DmVersion ?? "N/A";
                    rpuShotCount = analysis.ShotCount?.ToString(CultureInfo.InvariantCulture) ?? "N/A";
                    rpuMastering = analysis.MasteringDisplay ?? "N/A";
                    rpuL1 = analysis.L1ContentLightLevel ?? "N/A";
                    rpuL5 = analysis.L5Offsets ?? "N/A";
                    rpuL6 = analysis.L6Metadata ?? "N/A";
                    rpuL9 = analysis.L9MasteringDcp ?? "N/A";
                    rpuL2 = analysis.L2Trims ?? "N/A";
                    // For raw HEVC this is the full RPU count. The visible Video/Frames
                    // field is populated by MediaInfo or, with explicit consent, FFprobe.
                    rpuFrames = analysis.FrameCount?.ToString(CultureInfo.InvariantCulture) ?? "N/A";
                    if (analysis.ActiveArea is { } area)
                    {
                        rpuActiveAreaValues = area;
                        activeArea = $"Top: {area.Top} px, Bottom: {area.Bottom} px, Left: {area.Left} px, Right: {area.Right} px";
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or System.Text.Json.JsonException)
            {
                rpuInspection = rpuExpected || rpuFound ? RpuInspection.Failed : RpuInspection.NotDetected;
                sampleStatus = T("RPU analysis failed: ") + ex.Message;
                analysisStatus?.Invoke((isRawElementaryStream ? "RPU_FULL|" : "RPU_SAMPLE|") +
                    (rpuInspection == RpuInspection.Failed ? "FAILED" : "ABSENT"));
            }
        }
        // MediaInfo 26.12 can identify the EL directly from the RPU. Keep this
        // information even if the separate dovi_tool sample is unavailable.
        if (primaryOrdinal < analysisTracks.Count)
        {
            var fields = analysisTracks[primaryOrdinal].Fields;
            string settings = fields.GetValueOrDefault("HDR_Format_Settings", "") + " " +
                fields.GetValueOrDefault("DolbyVision_EnhancementLayer", "") + " " +
                fields.GetValueOrDefault("HDR_Format_String", "");
            var layers = System.Text.RegularExpressions.Regex.Matches(settings, @"\b(MEL|FEL)\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase).Select(m => m.Value.ToUpperInvariant()).Distinct().ToArray();
            if (rpuElType is not ("MEL" or "FEL") && layers.Length == 1 && profile.StartsWith("Profile 7", StringComparison.Ordinal))
            {
                rpuElType = layers[0];
                profile = isDualLayer ? $"Profile 7 {rpuElType} (Dual Layer)" : $"Profile 7 {rpuElType}";
            }
        }
        if (!isDualLayer && !isRawElementaryStream && streamLayout is not null)
        {
            foreach (int ordinal in dvOrdinals.Where(i => i != primaryOrdinal))
            {
                token.ThrowIfCancellationRequested();
                if (ordinal >= streamLayout.AllVideoStreams.Count) continue;
                try
                {
                    var (analysis, status) = await new RpuSampleAnalyzer(_tools, _runner).AnalyzeAsync(
                        path, token, StreamIndex(ordinal), analysisStatus, debugLog, rpuExpected: true);
                    rpuTrackResults.Add(new RpuTrackResult(ordinal, StreamIndex(ordinal),
                        TrackFrames(analysisTracks[ordinal]), analysis, status));
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or JsonException)
                {
                    rpuTrackResults.Add(new RpuTrackResult(ordinal, StreamIndex(ordinal),
                        TrackFrames(analysisTracks[ordinal]), null, T("RPU analysis failed: ") + ex.Message));
                }
            }
        }
        // MediaInfo often exposes the HDR10+ base-layer format for RAW HEVC,
        // while Dolby Vision is only discoverable by inspecting the RPU.
        if (isRawElementaryStream && rpuProfile != "N/A" &&
            !detected.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase))
        {
            string hdrBase = DetectHdrBaseFormat(hdr, dvProfileText);
            if (hdrBase != "N/A") detected = hdrBase + " & Dolby Vision";
        }
        // Active Area can be deferred until the user explicitly requests crop analysis.
        if (analyzeActiveArea)
        {
            // FFmpeg cropdetect is the sole active-area detector; legacy detector removed.
            try
            {
                var cropResult = await AnalyzeActiveAreaAsync(path, durationSeconds, rpuActiveAreaValues, token,
                    analysisStatus, debugLog);
                detectedAreaValues = cropResult.Area;
                hasMultipleActiveAreas = cropResult.HasMultipleAreas;
                allSamplesDifferFromRpu = cropResult.AllSamplesDifferFromRpu;
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or
                                       FileNotFoundException or NotSupportedException or FormatException or OverflowException)
            {
                debugLog.Write("FFmpeg cropdetect exception", ex.ToString());
                detectedArea = "FFmpeg cropdetect: " + ex.Message;
            }
            catch (Exception ex)
            {
                debugLog.Write("Unexpected cropdetect exception", ex.ToString());
                throw;
            }
        }

        string resolution = isDualLayer
            ? "BL: 3840 × 2160    EL: 1920 × 1080"
            : width + " × " + height;
        bool singleVideoStream = isRawElementaryStream ||
            (int.TryParse(videoCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out int streamCount) && streamCount == 1);
        var heightMatch = System.Text.RegularExpressions.Regex.Match(height, @"\d+");
        bool isEnhancementLayer = singleVideoStream &&
            heightMatch.Success && int.TryParse(heightMatch.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int videoHeight) && videoHeight == 1080 &&
            System.Text.RegularExpressions.Regex.IsMatch(profile, @"(?i)^Profile\s*7\s+(?:MEL|FEL)\b");
        // MediaInfo concatenates per-stream values for multi-video files. When the
        // value consists of N equal-sized blocks, split it into N separately shown
        // values, where N is the reported video stream count.
        fps = FormatMultiStreamValue(fps, videoCount);
        frames = FormatMultiStreamValue(frames, videoCount);
        primaries = FormatMultiStreamValue(primaries, videoCount);
        luminance = FormatMultiStreamValue(luminance, videoCount);
        var displayVideoTracks = analysisTracks.Select((track, index) =>
        {
            string trackHdr = track.Fields.GetValueOrDefault("HDR_Format_String", string.Empty);
            string trackHdrProfile = track.Fields.GetValueOrDefault("HDR_Format_Profile", string.Empty);
            string trackDetected = DetectFormat(trackHdr, trackHdrProfile, track.Fields);
            string trackDvProfile = ParseDvProfile(trackHdrProfile, trackHdr);
            if (isDualLayer && streamLayout is not null && index < streamLayout.AllVideoStreams.Count && streamLayout.AllVideoStreams[index].Index == streamLayout.BaseLayerIndex)
            {
                trackDetected = DetectHdrBaseFormat(trackHdr, trackHdrProfile);
                if (trackDetected == "N/A") trackDetected = DetectHdrBaseFormat(hdr, dvProfileText);
                trackDvProfile = string.Empty;
            }
            else if (isDualLayer && streamLayout is not null && index < streamLayout.AllVideoStreams.Count && streamLayout.AllVideoStreams[index].Index == streamLayout.EnhancementLayerIndex)
            {
                trackDetected = "Dolby Vision";
                trackDvProfile = profile;
            }
            return track with { DetectedFormat = trackDetected, DolbyVisionProfile = trackDvProfile };
        }).ToArray();

        // Matroska does not require a stored frame count. Resolve missing HEVC
        // counts per video stream using the index, preserving each track's identity.
        if (extension == ".mkv" && streamLayout is not null)
        {
            using var indexSlots = new SemaphoreSlim(2);
            await Task.WhenAll(displayVideoTracks.Select(async (track, ordinal) =>
            {
                if (ordinal >= streamLayout.AllVideoStreams.Count) return;
                var stream = streamLayout.AllVideoStreams[ordinal];
                if (!AviSynthRawTiming.IsHevc(stream.CodecName)) return;
                if (long.TryParse(track.Fields.GetValueOrDefault("FrameCount"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out long existing) && existing > 0) return;
                await indexSlots.WaitAsync(token);
                try
                {
                    var timing = await AviSynthRawTiming.TryReadAsync(path, _runner, token, stream.Index);
                    long count = timing?.Frames ?? 0;
                    if (count <= 0 && _tools.Find("ffprobe.exe") is string probePath)
                    {
                        var probe = await _runner.RunAsync(probePath,
                            ["-v", "error", "-select_streams", stream.Index.ToString(CultureInfo.InvariantCulture),
                             "-count_frames", "-show_entries", "stream=nb_read_frames", "-of", "default=nw=1:nk=1", path],
                            cancellationToken: token);
                        if (probe.ExitCode == 0) long.TryParse(probe.StandardOutput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count);
                    }
                    var fields = new Dictionary<string, string>(track.Fields, StringComparer.OrdinalIgnoreCase)
                    { ["FrameCount"] = count > 0 ? count.ToString(CultureInfo.InvariantCulture) : "N/A" };
                    displayVideoTracks[ordinal] = track with { Fields = fields };
                }
                finally { indexSlots.Release(); }
            }));
        }

        debugLog.Write("Analysis result", $"Video resolution: {resolution}\nCodec: {codec}\nFrame rate: {fps}\nVideo frames: {frames}");
        debugLog.Write("Video track fields", string.Join(Environment.NewLine, displayVideoTracks.SelectMany((track, i) => new[] { $"Video #{i + 1}" }.Concat(track.Fields.Select(kv => $"  {kv.Key} = {kv.Value}")))));
        debugLog.Write("Audio track fields", string.Join(Environment.NewLine, mediaDetails.AudioTracks.SelectMany((track, i) => new[] { $"Audio #{i + 1}" }.Concat(track.Fields.Select(kv => $"  {kv.Key} = {kv.Value}")))));
        debugLog.Write("Subtitle track fields", string.Join(Environment.NewLine, mediaDetails.SubtitleTracks.SelectMany((track, i) => new[] { $"Subtitle #{i + 1}" }.Concat(track.Fields.Select(kv => $"  {kv.Key} = {kv.Value}")))));
        debugLog.Write("Analysis finished", "Diagnostic log: " + debugLog.FilePath);
        debugLog.SetInputSummary(path, new Dictionary<string, string>
        {
            ["Format"] = detected,
            ["Codec"] = codec,
            ["Resolution"] = resolution,
            ["Frame rate"] = fps,
            ["Video frames"] = frames,
            ["Video streams"] = videoCount,
            ["HDR"] = hdr
        });
        videoActivity.Complete();
        return new VideoAnalysisResult(Path.GetFileName(path), Path.GetExtension(path).TrimStart('.').ToUpperInvariant(), videoCount,
            hdr, profile, resolution, codec, fps, frames, maxCll, maxFall, primaries, luminance,
            rpuProfile, dmVersion, rpuFrames, rpuShotCount, rpuMastering, rpuL1, rpuL5, rpuL6, rpuL2,
            activeArea, detectedArea, sampleStatus, detected, detectedAreaValues, rpuActiveAreaValues,
            hasMultipleActiveAreas, allSamplesDifferFromRpu, displayVideoTracks, mediaDetails.AudioTracks, mediaDetails.SubtitleTracks, mediaDetails.ChaptersPresent,
            durationSeconds, isRawElementaryStream, string.Empty, isEnhancementLayer, streamLayout)
        {
            RpuTracks = rpuTrackResults, RpuInspection = rpuInspection, RpuL9MasteringDcp = rpuL9,
            RpuElType = rpuElType, Chapters = chapters, SourceDetails = sourceDetails,
            NativeMediaInfoReport = mediaInfo.ReadNativeTextReport(token)
        };
    }

    public static bool IsRawElementaryStreamPath(string path) => Path.GetExtension(path).ToLowerInvariant() is
        ".hevc" or ".h265" or ".265" or ".h264" or ".264" or ".avc";

    public async Task<(string FrameCount, double DurationSeconds, string DurationText)> AnalyzeRawStreamTimingAsync(
        string path, string? frameRateFallback = null, CancellationToken token = default,
        Action<string>? status = null, AnalysisDebugLog? debugLog = null)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) throw new FileNotFoundException(T("Input video not found."), path);
        string extension = Path.GetExtension(path).ToLowerInvariant();
        string demuxer = extension is ".hevc" or ".h265" or ".265" ? "hevc" : "h264";
        debugLog ??= new AnalysisDebugLog(path, _moduleName, "RAW stream timing");
        using var silentTimingAnalysis = debugLog.SuppressAnalysisWrites();
        using var silentTimingProcesses = _runner.SuppressLogging();
        _runner.DebugLog = debugLog;
        status?.Invoke("RAW_TIMING|START");
        var indexed = await AviSynthRawTiming.TryReadAsync(path, _runner, token);
        if (indexed is { } timing)
        {
            double seconds = timing.Frames / timing.Rate;
            status?.Invoke("RAW_TIMING|DONE");
            debugLog.Write("RAW timing result", $"AviSynth/L-SMASH: {timing.Frames} frames; {timing.Rate:R} FPS");
            return (timing.Frames.ToString(CultureInfo.InvariantCulture), seconds, FormatDuration(seconds));
        }

        var result = await _runner.RunAsync(Need("ffprobe.exe"),
            new[]
            {
                "-v", "error", "-f", demuxer, "-select_streams", "v:0", "-count_frames",
                "-show_entries", "stream=nb_read_frames,nb_frames,duration,duration_ts,time_base,avg_frame_rate,r_frame_rate",
                "-of", "json", "-i", path
            }, cancellationToken: token);
        if (result.ExitCode != 0)
            throw new InvalidDataException(T("The video frame count could not be determined. Check that the file is a supported video."));

        using var json = JsonDocument.Parse(result.StandardOutput);
        if (!json.RootElement.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException(T("FFprobe returned no video stream information for the RAW stream."));
        var stream = streams.EnumerateArray().FirstOrDefault();
        if (stream.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(T("FFprobe returned no video stream information for the RAW stream."));

        string frameText = stream.TryGetProperty("nb_read_frames", out var readCount) ? readCount.ToString() : string.Empty;
        if (!long.TryParse(frameText, NumberStyles.Integer, CultureInfo.InvariantCulture, out long frameCount) || frameCount <= 0)
        {
            frameText = stream.TryGetProperty("nb_frames", out var declaredCount) ? declaredCount.ToString() : string.Empty;
            if (!long.TryParse(frameText, NumberStyles.Integer, CultureInfo.InvariantCulture, out frameCount) || frameCount <= 0)
                throw new InvalidDataException(T("FFprobe could not determine the RAW stream frame count."));
        }

        double durationSeconds = 0;
        if (stream.TryGetProperty("duration", out var durationElement))
            double.TryParse(durationElement.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out durationSeconds);
        if (durationSeconds <= 0 && stream.TryGetProperty("duration_ts", out var ticksElement) &&
            double.TryParse(ticksElement.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ticks) &&
            stream.TryGetProperty("time_base", out var timeBaseElement) && TryParseRational(timeBaseElement.ToString(), out var timeBase))
            durationSeconds = ticks * timeBase;

        string fpsText = stream.TryGetProperty("avg_frame_rate", out var averageRate) ? averageRate.ToString() : string.Empty;
        if (!TryParseRational(fpsText, out var frameRate) || frameRate <= 0)
        {
            fpsText = stream.TryGetProperty("r_frame_rate", out var nominalRate) ? nominalRate.ToString() : string.Empty;
            TryParseRational(fpsText, out frameRate);
        }
        if (frameRate <= 0 && !string.IsNullOrWhiteSpace(frameRateFallback))
        {
            var rateMatch = System.Text.RegularExpressions.Regex.Match(frameRateFallback, @"\d+(?:\.\d+)?(?:/\d+(?:\.\d+)?)?");
            if (rateMatch.Success && TryParseRational(rateMatch.Value, out frameRate))
                fpsText = frameRateFallback;
        }
        if (durationSeconds <= 0 && frameRate > 0) durationSeconds = frameCount / frameRate;
        if (durationSeconds <= 0 || double.IsNaN(durationSeconds) || double.IsInfinity(durationSeconds))
            throw new InvalidDataException(T("FFprobe found the frame count but could not read or calculate a usable duration. A valid frame rate is required."));

        string durationText = FormatDuration(durationSeconds);
        status?.Invoke("RAW_TIMING|DONE");
        debugLog.Write("RAW timing result", $"Frames: {frameCount}\nDuration seconds: {durationSeconds.ToString("R", CultureInfo.InvariantCulture)}\nDuration: {durationText}\nFrame rate: {fpsText}");
        return (frameCount.ToString(CultureInfo.InvariantCulture), durationSeconds, durationText);
    }

    private static bool TryParseRational(string value, out double result)
    {
        result = 0;
        var parts = value.Split('/', 2);
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double numerator)) return false;
        double denominator = 1;
        if (parts.Length == 2 && !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out denominator)) return false;
        if (denominator == 0) return false;
        result = numerator / denominator;
        return result > 0 && !double.IsNaN(result) && !double.IsInfinity(result);
    }

    private static string FormatDuration(double durationSeconds)
    {
        long totalSeconds = Math.Max(0, (long)Math.Floor(durationSeconds));
        long hours = totalSeconds / 3600;
        long minutes = totalSeconds % 3600 / 60;
        long seconds = totalSeconds % 60;
        var parts = new List<string>();
        if (hours > 0) parts.Add($"{hours} h");
        if (minutes > 0 || hours > 0) parts.Add($"{minutes} min");
        if (seconds > 0 || parts.Count == 0) parts.Add($"{seconds} s");
        return string.Join(" ", parts);
    }

    public async Task<ActiveAreaDetection> AnalyzeActiveAreaAsync(string path, double durationSeconds, ActiveArea? rpuActiveArea,
        CancellationToken token = default, Action<string>? status = null, AnalysisDebugLog? debugLog = null, long? rawFrameCount = null, int? quality = null, IReadOnlyList<CropSample>? plannedSamples = null, int? videoStreamIndex = null)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) throw new FileNotFoundException(T("Input video not found."), path);
        debugLog ??= new AnalysisDebugLog(path, _moduleName, "Active Area analysis");
        using var silentCropAnalysis = debugLog.SuppressAnalysisWrites();
        using var silentCropProcesses = _runner.SuppressLogging();
        _runner.DebugLog = debugLog;
        bool rawElementaryStream = Path.GetExtension(path).ToLowerInvariant() is
            ".hevc" or ".h265" or ".265" or ".h264" or ".264" or ".avc";
        debugLog.Write("Letterbox analysis started", $"Duration seconds: {durationSeconds}\nRAW elementary stream: {rawElementaryStream}");
        var cropDetector = new FfmpegCropDetector(_tools, _runner);
        using var activity = AnalysisActivity.Start(path, AnalysisKind.Letterbox);
        var result = await cropDetector.DetectAsync(path, rawElementaryStream, durationSeconds, rpuActiveArea, token, s =>
        {
            activity.Report(s);
            status?.Invoke(s);
        }, debugLog, rawFrameCount, quality, plannedSamples, videoStreamIndex);
        activity.Complete();
        return result;
    }

    private async Task<IReadOnlyList<ChapterInfo>> ReadChaptersAsync(string path, CancellationToken token)
    {
        var matroska = await ChapterLanguages.ReadMatroskaAsync(path, _tools, _runner, token);
        if (matroska.Count > 0) return matroska;
        string? ffprobe = _tools.Find("ffprobe.exe");
        if (ffprobe is null) return Array.Empty<ChapterInfo>();
        var result = await _runner.RunAsync(ffprobe,
            new[] { "-v", "error", "-show_chapters", "-of", "json", "-i", path }, cancellationToken: token);
        if (result.ExitCode != 0) return Array.Empty<ChapterInfo>();
        try
        {
            using var json = JsonDocument.Parse(result.StandardOutput);
            if (!json.RootElement.TryGetProperty("chapters", out var chapters) || chapters.ValueKind != JsonValueKind.Array)
                return Array.Empty<ChapterInfo>();
            var entries = new List<ChapterInfo>();
            foreach (var chapter in chapters.EnumerateArray())
            {
                if (!chapter.TryGetProperty("start_time", out var start) ||
                    !double.TryParse(start.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) ||
                    !double.IsFinite(seconds) || seconds < 0 || seconds > TimeSpan.MaxValue.TotalSeconds) continue;
                string title = "", language = "";
                if (chapter.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object)
                {
                    if (TryGetPropertyIgnoreCase(tags, "title", out var titleValue)) title = titleValue.ToString().Trim();
                    if (TryGetPropertyIgnoreCase(tags, "language", out var languageValue)) language = languageValue.ToString().Trim();
                }
                entries.Add(new ChapterInfo(seconds, title, language));
            }
            return entries.OrderBy(chapter => chapter.StartSeconds).ToArray();
        }
        catch (JsonException) { return Array.Empty<ChapterInfo>(); }
    }
    private async Task<IReadOnlyDictionary<string, string>> ReadSourceDetailsAsync(
        MediaInfoSession mediaInfo, string path, CancellationToken token)
    {
        (string Key, string Field)[] fields =
        [
            ("File size", "FileSize/String"), ("Duration", "Duration/String"),
            ("Overall bit rate mode", "OverallBitRate_Mode/String"), ("Overall bit rate", "OverallBitRate/String"),
            ("Frame rate", "FrameRate/String"), ("Encoded date", "Encoded_Date"),
            ("Writing application", "Encoded_Application"), ("Writing library", "Encoded_Library/String")
        ];
        const char separator = '\u001F';
        string template = "--output=General;" + string.Join(separator, fields.Select(f => "%" + f.Field + "%"));
        var result = await mediaInfo.QueryAsync( new[] { template, path }, cancellationToken: token);
        var values = result.StandardOutput.TrimEnd('\r', '\n').Split(separator);
        var details = new Dictionary<string, string>();
        if (result.ExitCode == 0 && values.Length == fields.Length)
            for (int i = 0; i < fields.Length; i++)
                if (!string.IsNullOrWhiteSpace(values[i]) && values[i].Trim() != "N/A")
                    details[fields[i].Key] = values[i].Trim();
        return details;
    }
    // MediaInfo may expose multiple video streams as one combined track.
    // Inspect a short, separately mapped sample of each layer for its own metadata.
    private async Task<IReadOnlyList<MediaTrackInfo>> ReadSeparateVideoTracksAsync(string path, StreamAnalysisResult layout,
        IReadOnlyList<MediaTrackInfo> combined, CancellationToken token, AnalysisDebugLog log)
    {
        using var temp = TempArtifactRegistry.BeginOperation();
        string? ffmpeg = _tools.Find("ffmpeg.exe");
        var result = new List<MediaTrackInfo>();
        var common = layout.IsDualLayer ? combined.FirstOrDefault()?.Fields : null;
        // Read declared frame counts only. Never scan an entire video during
        // automatic metadata analysis when the container has no frame count.
        var frameCounts = new Dictionary<int, string>();
        if (_tools.Find("ffprobe.exe") is string ffprobe)
        {
            var probe = await _runner.RunAsync(ffprobe, new[] { "-v", "error", "-select_streams", "v",
                "-show_entries", "stream=index,nb_frames", "-of", "json", path }, cancellationToken: token);
            if (probe.ExitCode == 0)
            {
                try
                {
                    using var json = JsonDocument.Parse(probe.StandardOutput);
                    if (json.RootElement.TryGetProperty("streams", out var streams))
                        foreach (var item in streams.EnumerateArray())
                        {
                            if (!item.TryGetProperty("index", out var ix) || !ix.TryGetInt32(out int index)) continue;
                            string count = item.TryGetProperty("nb_frames", out var declared) ? declared.ToString() : "";
                            if (long.TryParse(count, out long n) && n > 0) frameCounts[index] = n.ToString(CultureInfo.InvariantCulture);
                        }
                }
                catch (JsonException ex) { log.Write("Layer frame count", ex.Message); }
            }
        }
        // Confirmed Profile 7 layers share the container presentation timeline.
        // MediaInfo sometimes reports that timeline only on its combined track.
        string? pairedFrames = layout.IsDualLayer ? common?.GetValueOrDefault("FrameCount") : null;
        foreach (var stream in layout.AllVideoStreams)
        {
            token.ThrowIfCancellationRequested();
            IReadOnlyDictionary<string, string>? sampleFields = null;
            if (ffmpeg is not null)
            {
                bool hevc = stream.CodecName.Equals("hevc", StringComparison.OrdinalIgnoreCase);
                string sample = Path.Combine(temp.DirectoryPath, $"layer-{stream.Index}.{(hevc ? "hevc" : "mkv")}");
                try
                {
                    var args = new List<string> { "-v", "error", "-nostdin", "-i", path,
                        "-map", $"0:{stream.Index}", "-c:v", "copy", "-frames:v", "24" };
                    if (hevc) args.AddRange(new[] { "-bsf:v", "hevc_mp4toannexb", "-f", "hevc" });
                    else args.AddRange(new[] { "-f", "matroska" });
                    args.AddRange(new[] { "-y", sample });
                    var copy = await _runner.RunAsync(ffmpeg, args, cancellationToken: token);
                    if (copy.ExitCode == 0 && File.Exists(sample) && new FileInfo(sample).Length > 0)
                    {
                        using var session = await MediaInfoSession.OpenAsync(sample, token);
                        var tracks = await ReadMediaInfoTracksAsync(session, sample, token);
                        sampleFields = tracks.VideoTracks.FirstOrDefault()?.Fields;
                    }
                    else log.Write("Layer metadata sample", $"Stream {stream.Index}: {copy.StandardError}");
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException)
                {
                    log.Write("Layer metadata sample", $"Stream {stream.Index}: {ex.Message}");
                }
            }
            var fields = sampleFields is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(sampleFields, StringComparer.OrdinalIgnoreCase);
            // Sample-derived sizes, rates and counts do not describe the complete layer.
            foreach (string key in new[] { "FrameCount", "Duration_String2", "BitRate_String", "BitRate_Maximum_String",
                "BitRate_Mode/String", "StreamSize", "StreamSize_String", "ID" }) fields.Remove(key);
            if (frameCounts.TryGetValue(stream.Index, out string? frames)) fields["FrameCount"] = frames;
            else if (!string.IsNullOrWhiteSpace(pairedFrames)) fields["FrameCount"] = pairedFrames;
            if (common is not null)
                foreach (string key in new[] { "Duration_String2", "FrameRate_String", "FrameRate_Mode_String" })
                    if (common.TryGetValue(key, out string? value)) fields[key] = value;
            if (stream.TransportId is int id) fields["ID"] = id.ToString(CultureInfo.InvariantCulture);
            if (stream.Width is int width) fields["Width"] = width.ToString(CultureInfo.InvariantCulture);
            if (stream.Height is int height) fields["Height"] = height.ToString(CultureInfo.InvariantCulture);
            if (!fields.ContainsKey("Format")) fields["Format"] = stream.CodecName.Equals("hevc", StringComparison.OrdinalIgnoreCase) ? "HEVC" : stream.CodecName;
            if (stream.Index == layout.BaseLayerIndex && common is not null)
                foreach (string key in new[] { "MasteringDisplay_ColorPrimaries", "MasteringDisplay_Luminance",
                    "MaxCLL", "MaxCLL_String", "MaxFALL", "MaxFALL_String" })
                    if (!fields.ContainsKey(key) && common.TryGetValue(key, out string? value)) fields[key] = value;
            result.Add(new MediaTrackInfo(fields));
        }
        return result;
    }
    private async Task<(IReadOnlyList<MediaTrackInfo> VideoTracks, IReadOnlyList<MediaTrackInfo> AudioTracks, IReadOnlyList<MediaTrackInfo> SubtitleTracks, bool ChaptersPresent)> ReadMediaInfoTracksAsync(
        MediaInfoSession mediaInfo, string path, CancellationToken token, AnalysisDebugLog? debugLog = null)
    {
        // Request the complete MediaInfo JSON document. Track details are parsed
        // independently from the compact per-field calls used for the Video block.
        var result = await mediaInfo.QueryAsync( new[] { "--Full", "--Output=JSON", path }, cancellationToken: token);
        // Keep the diagnostic log compact: never write the complete MediaInfo JSON payload.
        debugLog?.Write("MediaInfo --Full JSON", $"Exit code: {result.ExitCode}\nSTDERR:\n{result.StandardError}");
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
            return (Array.Empty<MediaTrackInfo>(), Array.Empty<MediaTrackInfo>(), Array.Empty<MediaTrackInfo>(), false);

        try
        {
            string json = result.StandardOutput.TrimStart('\uFEFF', '\u200B', '\r', '\n', ' ', '\t');
            // Some MediaInfo builds may prepend a diagnostic line. If so, isolate
            // the JSON object rather than silently dropping every track.
            int jsonStart = json.IndexOf('{');
            int jsonEnd = json.LastIndexOf('}');
            if (jsonStart < 0 || jsonEnd < jsonStart)
                return (Array.Empty<MediaTrackInfo>(), Array.Empty<MediaTrackInfo>(), Array.Empty<MediaTrackInfo>(), false);
            json = json.Substring(jsonStart, jsonEnd - jsonStart + 1);

            using var document = JsonDocument.Parse(json);
            JsonElement media = TryGetPropertyIgnoreCase(document.RootElement, "media", out var mediaElement)
                ? mediaElement
                : document.RootElement;
            if (!TryGetPropertyIgnoreCase(media, "track", out var tracks))
                return (Array.Empty<MediaTrackInfo>(), Array.Empty<MediaTrackInfo>(), Array.Empty<MediaTrackInfo>(), false);

            // Standard MediaInfo JSON uses an array. Accept a single track object
            // too, as some wrappers/older builds collapse one-item collections.
            IEnumerable<JsonElement> trackItems = tracks.ValueKind == JsonValueKind.Array
                ? tracks.EnumerateArray().ToArray()
                : tracks.ValueKind == JsonValueKind.Object
                    ? new[] { tracks }
                    : Array.Empty<JsonElement>();

            var video = new List<MediaTrackInfo>();
            var audio = new List<MediaTrackInfo>();
            var subtitles = new List<MediaTrackInfo>();
            bool chapters = false;
            foreach (var track in trackItems)
            {
                if (!TryGetPropertyIgnoreCase(track, "@type", out var typeElement)) continue;
                string type = typeElement.ValueKind == JsonValueKind.String ? typeElement.GetString() ?? string.Empty : typeElement.ToString();
                if (type.Equals("Video", StringComparison.OrdinalIgnoreCase))
                    video.Add(new MediaTrackInfo(ReadTrackFields(track)));
                else if (type.Equals("Audio", StringComparison.OrdinalIgnoreCase))
                    audio.Add(new MediaTrackInfo(ReadTrackFields(track)));
                else if (type.Equals("Text", StringComparison.OrdinalIgnoreCase) || type.Equals("Subtitle", StringComparison.OrdinalIgnoreCase))
                    subtitles.Add(new MediaTrackInfo(ReadTrackFields(track)));
                else if (type.Equals("Menu", StringComparison.OrdinalIgnoreCase))
                    chapters = true;
                else if (type.Equals("General", StringComparison.OrdinalIgnoreCase) &&
                         TryGetPropertyIgnoreCase(track, "MenuCount", out var menuCount) &&
                         int.TryParse(menuCount.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) && count > 0)
                    chapters = true;
            }
            return (video, audio, subtitles, chapters);
        }
        catch (JsonException)
        {
            // A malformed/unsupported JSON response must not interrupt core analysis.
            return (Array.Empty<MediaTrackInfo>(), Array.Empty<MediaTrackInfo>(), Array.Empty<MediaTrackInfo>(), false);
        }
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static IReadOnlyDictionary<string, string> ReadTrackFields(JsonElement track)
    {
        // Use the display-ready MediaInfo string fields only. MediaInfo releases
        // differ in whether JSON property names use underscores or slashes.
        (string DisplayKey, string[] JsonNames)[] wanted =
        {
            ("ID", new[] { "ID", "ID_String" }),
            ("Width", new[] { "Width" }),
            ("Height", new[] { "Height" }),
            ("FrameCount", new[] { "FrameCount", "Frame_Count" }),
            ("HDR_Format_String", new[] { "HDR_Format_String", "HDR_Format/String", "HDR_Format" }),
            ("HDR_Format_Profile", new[] { "HDR_Format_Profile", "HDR_Format_Profile_String", "HDR_Format_Profile/String" }),
            ("HDR_Format_Settings", new[] { "HDR_Format_Settings", "HDR_Format_Settings/String" }),
            ("DolbyVision_EnhancementLayer", new[] { "DolbyVision_EnhancementLayer", "DolbyVision EnhancementLayer", "DolbyVision EnhancementLayer/String" }),
            ("Format", new[] { "Format" }),
            ("Format/Info", new[] { "Format/Info", "Format_Info" }),
            ("Format_Profile", new[] { "Format_Profile", "Format profile" }),
            ("Duration_String2", new[] { "Duration_String2", "Duration/String2" }),
            ("BitRate_Mode/String", new[] { "BitRate_Mode/String", "BitRate_Mode_String" }),
            ("BitRate_String", new[] { "BitRate_String", "BitRate/String" }),
            ("BitRate_Maximum_String", new[] { "BitRate_Maximum_String", "BitRate_Maximum/String" }),
            ("DisplayAspectRatio", new[] { "DisplayAspectRatio" }),
            ("PixelAspectRatio", new[] { "PixelAspectRatio" }),
            ("DisplayAspectRatio_String", new[] { "DisplayAspectRatio_String", "DisplayAspectRatio/String" }),
            ("FrameRate_Mode_String", new[] { "FrameRate_Mode_String", "FrameRate_Mode/String" }),
            ("FrameRate_String", new[] { "FrameRate_String", "FrameRate/String" }),
            ("ColorSpace", new[] { "ColorSpace" }),
            ("ChromaSubsampling", new[] { "ChromaSubsampling", "ChromaSubsampling_String", "ChromaSubsampling/String" }),
            ("ChromaSubsampling_String", new[] { "ChromaSubsampling_String", "ChromaSubsampling/String" }),
            ("BitDepth_String", new[] { "BitDepth_String", "BitDepth/String" }),
            ("ScanType_String", new[] { "ScanType_String", "ScanType/String" }),
            ("BitsPixel_Frame", new[] { "BitsPixel_Frame", "Bits/(Pixel*Frame)" }),
            ("Default/String", new[] { "Default/String", "Default_String" }),
            ("Forced/String", new[] { "Forced/String", "Forced_String" }),
            ("ColorRange", new[] { "ColorRange", "colour_range", "ColourRange" }),
            ("colour_primaries", new[] { "colour_primaries", "ColorPrimaries" }),
            ("transfer_characteristics", new[] { "transfer_characteristics", "TransferCharacteristics" }),
            ("matrix_coefficients", new[] { "matrix_coefficients", "MatrixCoefficients" }),
            ("MasteringDisplay_ColorPrimaries", new[] { "MasteringDisplay_ColorPrimaries", "MasteringDisplay/ColorPrimaries" }),
            ("MasteringDisplay_Luminance", new[] { "MasteringDisplay_Luminance", "MasteringDisplay/Luminance" }),
            ("MaxCLL", new[] { "MaxCLL" }),
            ("MaxCLL_String", new[] { "MaxCLL_String", "MaxCLL/String" }),
            ("MaxFALL", new[] { "MaxFALL" }),
            ("MaxFALL_String", new[] { "MaxFALL_String", "MaxFALL/String" }),
            ("CodecID", new[] { "CodecID", "Codec_ID" }),
            ("Title", new[] { "Title" }),
            ("Language", new[] { "Language" }),
            ("Language/String", new[] { "Language_String", "Language/String", "Language" }),
            ("Channels_String", new[] { "Channels_String", "Channels/String" }),
            ("ChannelLayout", new[] { "ChannelLayout", "Channel_Layout", "ChannelLayout/String", "ChannelLayout_String" }),
            ("SamplingRate_String", new[] { "SamplingRate_String", "SamplingRate/String" }),
            ("Compression_Mode/String", new[] { "Compression_Mode/String", "Compression_Mode_String" }),
            ("ElementCount", new[] { "ElementCount", "Element_Count" }),
            ("ServiceKind_String", new[] { "ServiceKind_String", "ServiceKind/String" }),
            ("StreamSize", new[] { "StreamSize" }),
            ("BitRate", new[] { "BitRate" }),
            ("StreamSize_String", new[] { "StreamSize_String", "StreamSize/String" })
        };

        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (displayKey, jsonNames) in wanted)
        {
            foreach (string jsonName in jsonNames)
            {
                if (!TryGetPropertyIgnoreCase(track, jsonName, out JsonElement value)) continue;
                if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                    continue;

                string text = value.ValueKind == JsonValueKind.String
                    ? value.GetString() ?? string.Empty
                    : value.ToString();
                text = text.Trim();
                if (string.IsNullOrWhiteSpace(text) ||
                    text.Equals("N/A", StringComparison.OrdinalIgnoreCase) ||
                    text.Equals("null", StringComparison.OrdinalIgnoreCase))
                    continue;

                fields[displayKey] = text;
                break;
            }
        }
        return fields;
    }

    private static string FormatMultiStreamValue(string value, string videoCountText)
    {
        string trimmed = value.Trim();
        if (!int.TryParse(videoCountText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int videoCount) ||
            videoCount < 2 || trimmed.Length == 0 || trimmed.Length % videoCount != 0)
            return trimmed;

        int blockLength = trimmed.Length / videoCount;
        var blocks = Enumerable.Range(0, videoCount)
            .Select(i => trimmed.Substring(i * blockLength, blockLength).Trim())
            .ToArray();
        if (blocks.Any(string.IsNullOrWhiteSpace)) return trimmed;
        return string.Join("    ", blocks.Select((block, index) =>
            $"{(index == 0 ? "BL" : index == 1 ? "EL" : $"Stream {index + 1}")}: {block}"));
    }


    private string Need(string name) => _tools.Find(name) ?? throw new FileNotFoundException(T("Required tool '{0}' was not found. Checked tools directory: '{1}'. Place the executable in that folder or any subfolder.", name, _tools.ToolsRoot));
    private static string ParseDvProfile(string profile, string hdr)
    {
        // MediaInfo's HDR_Format_Profile commonly returns values such as dvhe.08.06.
        var m = System.Text.RegularExpressions.Regex.Match(profile,
            @"(?i)Profile\s*(\d+)|(?:dvhe|dvh1)\.(\d{2})|\.(\d{2})(?:\.|$)");
        if (!m.Success)
            return hdr.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase)
                ? T("Dolby Vision (Unknown profile)") : "N/A";
        var rawValue = m.Groups[1].Success ? m.Groups[1].Value :
            m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
        var value = rawValue.TrimStart('0');
        if (value.Length == 0) value = "0";
        return "Profile " + value;
    }

    public static bool IsSdrTransfer(string? transfer) =>
        System.Text.RegularExpressions.Regex.IsMatch(transfer ?? string.Empty,
            @"(?i)BT\.?709|BT\.?601|SMPTE\s*170M|SMPTE\s*240M|sRGB|IEC\s*61966|BT\.?1886|gamma\s*(2\.2|2\.4)");

    private static bool IsSdrColorimetry(IReadOnlyDictionary<string, string> fields)
    {
        string transfer = fields.GetValueOrDefault("transfer_characteristics", "").Trim();
        if (IsSdrTransfer(transfer)) return true;
        // Some Blu-rays omit the transfer tag but explicitly signal BT.709
        // primaries and matrix. Never infer SDR over an explicit transfer tag.
        if (transfer.Length != 0 && !transfer.Equals("N/A", StringComparison.OrdinalIgnoreCase)) return false;
        return System.Text.RegularExpressions.Regex.IsMatch(fields.GetValueOrDefault("colour_primaries", ""), @"(?i)BT\.?709") &&
            System.Text.RegularExpressions.Regex.IsMatch(fields.GetValueOrDefault("matrix_coefficients", ""), @"(?i)BT\.?709");
    }
    // PQ with BT.2020 is a usable HDR source even when static HDR10
    // mastering metadata is not present in the container.
    internal static bool IsPqBt2020(IReadOnlyDictionary<string, string> fields)
    {
        string transfer = fields.GetValueOrDefault("transfer_characteristics", "").Trim();
        string primaries = fields.GetValueOrDefault("colour_primaries", "").Trim();
        return System.Text.RegularExpressions.Regex.IsMatch(transfer, @"(?i)\bPQ\b|2084|smpte\s*2084") &&
            System.Text.RegularExpressions.Regex.IsMatch(primaries, @"(?i)BT\.?\s*2020|BT2020");
    }
    private static string DetectFormat(string hdr, string profile, IReadOnlyDictionary<string, string>? fields = null)
    {
        bool isDvProfile5 = System.Text.RegularExpressions.Regex.IsMatch(profile, @"(?i)(dvhe|dvh1)\.05(?:\.|$)") ||
            System.Text.RegularExpressions.Regex.IsMatch(profile, @"(?i)\bProfile\s*5\b");
        bool isDolbyVision = hdr.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase) ||
            profile.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(profile, @"(?i)(dvhe|dvh1)\.\d{2}");

        string hdrBase = DetectHdrBaseFormat(hdr, profile);
        if (isDolbyVision)
        {
            // Profile 5 carries no HDR10/HLG base layer. Other Dolby Vision profiles
            // may be reported together with the HDR base-layer format by MediaInfo.
            if (!isDvProfile5 && hdrBase != "N/A") return hdrBase + " & Dolby Vision";
            return "Dolby Vision";
        }
        if (hdrBase == "N/A" && fields is not null && IsSdrColorimetry(fields))
            return "SDR";
        if (hdrBase == "N/A" && fields is not null && IsPqBt2020(fields)) return "PQ";
        return hdrBase == "N/A" ? UnrecognizedFormat : hdrBase;
    }

    private static string DetectHdrBaseFormat(string hdr, string profile)
    {
        bool hasHdr10Plus = hdr.Contains("HDR10+", StringComparison.OrdinalIgnoreCase) ||
            profile.Contains("HDR10+", StringComparison.OrdinalIgnoreCase) ||
            hdr.Contains("ST 2094", StringComparison.OrdinalIgnoreCase) ||
            profile.Contains("ST 2094", StringComparison.OrdinalIgnoreCase);
        if (hasHdr10Plus)
        {
            var profileMatch = System.Text.RegularExpressions.Regex.Match(profile + " " + hdr,
                @"(?i)\bProfile\s*([AB])\b|\b([AB])\s*(?:\(|,|$)|(?:SMPTE\s*)?ST\s*2094\s*App(?:lication)?\s*4.*?\b([AB])\b");
            string? hdr10PlusProfile = profileMatch.Groups.Cast<System.Text.RegularExpressions.Group>()
                .Skip(1).FirstOrDefault(g => g.Success && !string.IsNullOrWhiteSpace(g.Value))?.Value;
            return string.IsNullOrWhiteSpace(hdr10PlusProfile)
                ? "HDR10+"
                : $"HDR10+ Profile {hdr10PlusProfile.ToUpperInvariant()}";
        }
        if (hdr.Contains("HLG", StringComparison.OrdinalIgnoreCase) || profile.Contains("HLG", StringComparison.OrdinalIgnoreCase)) return "HLG";
        if (hdr.Contains("HDR10", StringComparison.OrdinalIgnoreCase) || profile.Contains("HDR10", StringComparison.OrdinalIgnoreCase)) return "HDR10";
        return "N/A";
    }
    private static string FindJsonValue(JsonElement element, string key)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in element.EnumerateObject())
            {
                if (p.NameEquals(key)) return p.Value.ToString();
                var nested = FindJsonValue(p.Value, key); if (nested != "N/A") return nested;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) { var nested = FindJsonValue(item, key); if (nested != "N/A") return nested; }
        return "N/A";
    }
}

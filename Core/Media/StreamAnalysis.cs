using System.Text.Json;
using System.Globalization;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Media;

/// <summary>Stream roles derived from the legacy DDVT :ANALYSESTREAMS routine.</summary>
public sealed record VideoStreamInfo(int Index, string CodecName, string CodecLongName, int? Width, int? Height, int? TransportId = null);

public sealed record StreamAnalysisResult(
    int VideoStreamCount,
    bool IsDualLayer,
    int BaseLayerIndex,
    int EnhancementLayerIndex,
    IReadOnlyList<VideoStreamInfo> HevcStreams,
    IReadOnlyList<VideoStreamInfo> AllVideoStreams)
{
    public IReadOnlyList<int> RpuCandidateIndices { get; init; } = [];
    public bool MediaInfoVideoTracksAvailable { get; init; }
    public bool MediaInfoReportsDolbyVision { get; init; }
}

/// <summary>
/// Implements the common stream-identification operation shared byte-for-byte by
/// DDVT_DEMUXER and DDVT_MEDIAINFO.
/// </summary>
public sealed class StreamAnalyzer
{
    private readonly ToolLocator _tools;
    private readonly ProcessRunner _processes;
    private readonly DDVT.Toolset.Core.Analysis.SharedAnalysisService? _sharedAnalysis;

    public StreamAnalyzer(ToolLocator tools, ProcessRunner processes,
        DDVT.Toolset.Core.Analysis.SharedAnalysisService? sharedAnalysis = null)
    {
        _tools = tools;
        _processes = processes;
        _sharedAnalysis = sharedAnalysis;
    }

    public Task<(StreamAnalysisResult Value, DDVT.Toolset.Core.Analysis.AnalysisCacheState State)> AnalyzeCachedAsync(
        string mediaPath, CancellationToken cancellationToken = default)
    {
        if (_sharedAnalysis is null)
            throw new InvalidOperationException(T("Shared analysis cache was not configured for this StreamAnalyzer."));
        return _sharedAnalysis.GetOrAnalyzeAsync(mediaPath, "Media.Streams", 4,
            token => AnalyzeAsync(mediaPath, token), cancellationToken);
    }

    public async Task<StreamAnalysisResult> AnalyzeAsync(string mediaPath, CancellationToken cancellationToken = default,
        int? knownVideoCount = null, IReadOnlyList<MediaTrackInfo>? mediaTracks = null)
    {
        var input = Path.GetFullPath(mediaPath);
        if (!File.Exists(input)) throw new FileNotFoundException(T("Input media file not found."), input);
        var ffprobe = _tools.Find("ffprobe.exe")
            ?? throw new FileNotFoundException(T("Required tool '{0}' was not found in the tools folder.", "ffprobe.exe"), _tools.ToolsRoot);
        int videoCount;
        if (knownVideoCount.HasValue) videoCount = knownVideoCount.Value;
        else
        {
            using var mediaInfo = await MediaInfoSession.OpenAsync(input, cancellationToken);
            var count = await mediaInfo.QueryAsync(
                new[] { "--output=General;%VideoCount%", input }, cancellationToken);
            if (count.ExitCode != 0 || !int.TryParse(count.StandardOutput.Trim(), out videoCount))
                throw new InvalidDataException(T("MediaInfo returned an invalid VideoCount."));
        }
        var process = await _processes.RunAsync(ffprobe,
            new[] { "-v", "error", "-show_entries",
                "stream=index,id,codec_type,codec_name,codec_long_name,width,height:stream_disposition=attached_pic", "-of", "json", input },
            Path.GetDirectoryName(input), cancellationToken);
        if (process.ExitCode != 0)
            throw new InvalidOperationException(T("ffprobe failed with exit code {0}: {1}", process.ExitCode, process.StandardError.Trim()));
        using var document = JsonDocument.Parse(process.StandardOutput);
        var streams = new List<VideoStreamInfo>();
        if (document.RootElement.TryGetProperty("streams", out var streamArray))
        {
            foreach (var stream in streamArray.EnumerateArray())
            {
                if (!GetString(stream, "codec_type").Equals("video", StringComparison.OrdinalIgnoreCase)) continue;
                if (stream.TryGetProperty("disposition", out var disposition) &&
                    GetInt(disposition, "attached_pic") == 1) continue;
                streams.Add(new VideoStreamInfo(
                    GetInt(stream, "index") ?? 0,
                    GetString(stream, "codec_name"),
                    GetString(stream, "codec_long_name"),
                    GetInt(stream, "width"),
                    GetInt(stream, "height"), ParseId(GetString(stream, "id"))));
            }
        }

        var hevc = streams.Where(s => s.CodecName.Equals("hevc", StringComparison.OrdinalIgnoreCase) ||
            s.CodecLongName.Contains("H.265", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (hevc.Length > 0)
            mediaTracks ??= await ReadMediaInfoVideoTracksAsync(input, cancellationToken);
        static bool HasDolbyVision(MediaTrackInfo track) =>
            track.Fields.GetValueOrDefault("HDR_Format_String", "").Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase) ||
            track.Fields.GetValueOrDefault("HDR_Format", "").Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase);
        var rpuCandidates = new HashSet<int>();
        if (mediaTracks is not null)
        {
            for (int i = 0; i < mediaTracks.Count; i++)
            {
                var track = mediaTracks[i];
                if (!HasDolbyVision(track)) continue;
                int? id = ParseId(track.Fields.GetValueOrDefault("ID", "").Split('/').Last().Trim());
                var matching = id.HasValue ? hevc.Where(s => s.TransportId == id).ToArray() : [];
                if (matching.Length > 0)
                    foreach (var stream in matching) rpuCandidates.Add(stream.Index);
                else if (mediaTracks.Count == streams.Count && hevc.Contains(streams[i]))
                    rpuCandidates.Add(streams[i].Index);
            }
        }
        VideoStreamInfo? baseLayerStream = null;
        VideoStreamInfo? enhancementLayerStream = null;
        if (streams.Count >= 2 && hevc.Length >= 2)
        {
            mediaTracks ??= await ReadMediaInfoVideoTracksAsync(input, cancellationToken);
            var dvTracks = mediaTracks.Where(HasDolbyVision).ToArray();
            // MediaInfo can combine a Blu-ray BL and EL as "4113 / 4117".
            // The final ID belongs to the enhancement layer.
            static string EnhancementId(MediaTrackInfo track) =>
                track.Fields.GetValueOrDefault("ID", "").Split('/').Last().Trim();
            var dvIds = dvTracks.Select(t => ParseId(EnhancementId(t)))
                .Where(id => id.HasValue).Select(id => id!.Value).ToHashSet();
            var candidates = hevc.Where(s => s.TransportId.HasValue && dvIds.Contains(s.TransportId.Value)).ToArray();
            // Fall back to video-track order only when FFprobe lacks IDs and counts agree.
            if (candidates.Length == 0 && mediaTracks.Count == streams.Count)
                candidates = streams.Where((s, i) => hevc.Contains(s) && HasDolbyVision(mediaTracks[i]) &&
                    (!s.TransportId.HasValue || !ParseId(mediaTracks[i].Fields.GetValueOrDefault("ID", "")).HasValue)).ToArray();
            // Resolution is only a hint, never a requirement.
            var hdHints = candidates.Where(s => s.Height == 1080 && s.Width <= 1920).ToArray();
            // Independent Dolby Vision tracks are not a BL/EL pair.
            bool profile7 = dvTracks.Length == 1 && System.Text.RegularExpressions.Regex.IsMatch(
                dvTracks[0].Fields.GetValueOrDefault("HDR_Format_Profile", "") + " " +
                dvTracks[0].Fields.GetValueOrDefault("HDR_Format_String", ""),
                @"(?i)(?:dv[he]\.0?7\b|profile\s*0?7\b|\b0?7\s*\(bl\+el)");
            enhancementLayerStream = !profile7 ? null : candidates.Length == 1 ? candidates[0] : hdHints.Length == 1 ? hdHints[0] : null;
            if (enhancementLayerStream is not null)
            {
                var remaining = hevc.Where(s => s.Index != enhancementLayerStream.Index).ToArray();
                var uhdHints = remaining.Where(s => s.Height == 2160 && s.Width >= 3840).ToArray();
                baseLayerStream = remaining.Length == 1 ? remaining[0] : uhdHints.Length == 1 ? uhdHints[0] : null;
            }
        }
        bool isDualLayer = baseLayerStream is not null && enhancementLayerStream is not null &&
            baseLayerStream.Index != enhancementLayerStream.Index;
        int primaryIndex = streams.FirstOrDefault()?.Index ?? 0;
        return new StreamAnalysisResult(streams.Count, isDualLayer,
            isDualLayer ? baseLayerStream!.Index : primaryIndex,
            isDualLayer ? enhancementLayerStream!.Index : primaryIndex, hevc, streams)
        { RpuCandidateIndices = rpuCandidates.Order().ToArray(),
            MediaInfoVideoTracksAvailable = mediaTracks is { Count: > 0 },
            MediaInfoReportsDolbyVision = mediaTracks?.Any(HasDolbyVision) == true };
    }

    private static int? ParseId(string text)
    {
        var match = Regex.Match(text.Trim(), @"^(0x[0-9a-fA-F]+|\d+)");
        if (!match.Success) return null;
        string value = match.Value;
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hex) ? hex : null;
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : null;
    }

    private static async Task<IReadOnlyList<MediaTrackInfo>> ReadMediaInfoVideoTracksAsync(string path, CancellationToken token)
    {
        using var session = await MediaInfoSession.OpenAsync(path, token);
        var result = await session.QueryAsync(new[] { "--Full", "--Output=JSON", path }, token);
        if (result.ExitCode != 0) return Array.Empty<MediaTrackInfo>();
        string json = result.StandardOutput.TrimStart('\uFEFF', '\u200B', '\r', '\n', ' ', '\t');
        int first = json.IndexOf('{'), last = json.LastIndexOf('}');
        if (first < 0 || last < first) return Array.Empty<MediaTrackInfo>();
        try
        {
            using var doc = JsonDocument.Parse(json.Substring(first, last - first + 1));
            if (!doc.RootElement.TryGetProperty("media", out var media) ||
                !media.TryGetProperty("track", out var tracks) || tracks.ValueKind != JsonValueKind.Array)
                return Array.Empty<MediaTrackInfo>();
            var resultTracks = new List<MediaTrackInfo>();
            foreach (var track in tracks.EnumerateArray())
            {
                if (!track.TryGetProperty("@type", out var type) || type.GetString() != "Video") continue;
                var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var field in track.EnumerateObject()) fields[field.Name] = field.Value.ToString();
                if (!fields.ContainsKey("HDR_Format_String"))
                    fields["HDR_Format_String"] = fields.GetValueOrDefault("HDR_Format/String", fields.GetValueOrDefault("HDR_Format", ""));
                resultTracks.Add(new MediaTrackInfo(fields));
            }
            return resultTracks;
        }
        catch (JsonException) { return Array.Empty<MediaTrackInfo>(); }
    }
    private static string GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty : string.Empty;

    private static int? GetInt(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.TryGetInt32(out var result) ? result : null;
}

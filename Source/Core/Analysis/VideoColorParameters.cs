using System.Collections.Concurrent;
using System.Text.Json;
using DDVT.Toolset.Core.Processes;

namespace DDVT.Toolset.Core.Analysis;

// Values are FFmpeg/zscale color identifiers, read from the selected stream.
internal sealed record VideoColorParameters(string? Primaries, string? Transfer, string? Matrix, string? Range)
{
    private static readonly ConcurrentDictionary<string, VideoColorParameters> Cache = new(StringComparer.OrdinalIgnoreCase);
    internal static async Task<VideoColorParameters?> ReadAsync(string probe, string path, int? index, CancellationToken token)
    {
        if (!File.Exists(path)) return null;
        var file = new FileInfo(path);
        string key = $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{index?.ToString() ?? "v:0"}";
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var result = await new ProcessRunner().RunAsync(probe,
            ["-v", "error", "-select_streams", index?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "v:0",
             "-show_entries", "stream=color_primaries,color_transfer,color_space,color_range", "-of", "json", path],
            cancellationToken: token).ConfigureAwait(false);
        if (result.ExitCode != 0) return null;
        try
        {
            using var json = JsonDocument.Parse(result.StandardOutput);
            var streams = json.RootElement.GetProperty("streams");
            if (streams.GetArrayLength() == 0) return null;
            var stream = streams[0];
            string? Get(string name) => stream.TryGetProperty(name, out var value) ? value.GetString() : null;
            var colors = new VideoColorParameters(Get("color_primaries"), Get("color_transfer"), Get("color_space"), Get("color_range"));
            if (Cache.Count > 512) Cache.Clear();
            Cache[key] = colors;
            return colors;
        }
        catch (JsonException) { return null; }
    }

    private static string? Map(string? value, Dictionary<string, string> values) =>
        value is not null && values.TryGetValue(value, out var mapped) ? mapped : null;
    private static readonly Dictionary<string, string> P = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bt709"]="1", ["bt470m"]="4", ["bt470bg"]="5", ["smpte170m"]="6", ["smpte240m"]="7",
        ["bt2020"]="9", ["smpte428"]="10", ["smpte431"]="11", ["smpte432"]="12", ["jedec-p22"]="22"
    };
    private static readonly Dictionary<string, string> T = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bt709"]="1", ["gamma22"]="4", ["gamma28"]="5", ["smpte170m"]="6", ["smpte240m"]="7",
        ["linear"]="8", ["iec61966-2-1"]="13", ["bt2020-10"]="14", ["bt2020-12"]="15",
        ["smpte2084"]="16", ["arib-std-b67"]="18"
    };
    private static readonly Dictionary<string, string> M = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gbr"]="0", ["rgb"]="0", ["bt709"]="1", ["fcc"]="4", ["bt470bg"]="5",
        ["smpte170m"]="6", ["smpte240m"]="7", ["bt2020nc"]="9", ["bt2020c"]="10",
        ["chroma-derived-nc"]="12", ["chroma-derived-c"]="13", ["ictcp"]="14"
    };
    internal string? PqBt2020ConversionFilter()
    {
        string? p = Map(Primaries, P), t = Map(Transfer, T), m = Map(Matrix, M);
        string? r = Range?.ToLowerInvariant() switch { "tv" or "mpeg" => "limited", "pc" or "jpeg" => "full", _ => null };
        if (p is null || t is null || m is null || r is null) return null;
        if (p == "9" && t == "16" && m == "9" && r == "limited") return null;
        return $"zscale=primariesin={p}:transferin={t}:matrixin={m}:rangein={r}:primaries=bt2020:transfer=smpte2084:matrix=bt2020nc:range=limited:npl=100,format=yuv422p10le";
    }
    internal string? LinearToneMapFilter()
    {
        string? p = Map(Primaries, P), t = Map(Transfer, T), m = Map(Matrix, M);
        string? r = Range?.ToLowerInvariant() switch { "tv" or "mpeg" => "limited", "pc" or "jpeg" => "full", _ => null };
        if (p is null || t is null || m is null) return null;
        return $"zscale=primariesin={p}:transferin={t}:matrixin={m}:rangein={r ?? "limited"}:primaries={p}:transfer=linear:matrix=gbr:range=full:npl=100,format=gbrpf32le,tonemap=tonemap=mobius:desat=2,zscale=primaries=bt709:transfer=bt709:matrix=bt709:range=limited,format=yuv420p,";
    }
}

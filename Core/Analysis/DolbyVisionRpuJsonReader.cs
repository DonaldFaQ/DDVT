using System.Globalization;
using System.Text.Json;

namespace DDVT.Toolset.Core.Analysis;

internal static class DolbyVisionRpuJsonReader
{
    internal static RpuAnalysis? Read(JsonElement root, string path, CancellationToken token)
    {
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0) return null;
        var first = root[0];
        if (first.ValueKind != JsonValueKind.Object || !first.TryGetProperty("dovi_profile", out _)
            || !first.TryGetProperty("header", out _) || !first.TryGetProperty("vdr_dm_data", out _)) return null;

        static int? Number(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object
            && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : null;
        static JsonElement Child(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object
            && e.TryGetProperty(key, out var v) ? v : default;
        var dm = Child(first, "vdr_dm_data");
        var levels = new Dictionary<string, JsonElement>();
        var trims = new List<int>();
        foreach (string version in new[] { "cmv29_metadata", "cmv40_metadata" })
        {
            var blocks = Child(Child(dm, version), "ext_metadata_blocks");
            if (blocks.ValueKind != JsonValueKind.Array) continue;
            foreach (var block in blocks.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object) continue;
                foreach (var property in block.EnumerateObject())
                {
                    levels.TryAdd(property.Name, property.Value);
                    if (property.Name == "Level2" && Number(property.Value, "target_max_pq") is int pq && pq is >= 0 and <= 4095)
                        trims.Add((int)Math.Round(PqToNits(pq)));
                }
            }
        }
        long shots = 0;
        bool hasRefresh = false;
        foreach (var frame in root.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            if (frame.ValueKind != JsonValueKind.Object || !frame.TryGetProperty("dovi_profile", out _))
                throw new InvalidDataException(T("The file could not be recognized as a Dolby Vision RPU."));
            if (Number(Child(frame, "vdr_dm_data"), "scene_refresh_flag") is int refresh)
            {
                hasRefresh = true;
                if (refresh == 1) shots++;
            }
        }
        JsonElement Level(string name) => levels.TryGetValue(name, out var e) ? e : default;
        static string F(double n, string format) => n.ToString(format, CultureInfo.InvariantCulture);
        var l1 = Level("Level1");
        string? l1Text = Number(l1, "max_pq") is int max && Number(l1, "avg_pq") is int avg
            && max is >= 0 and <= 4095 && avg is >= 0 and <= 4095
            ? $"MaxCLL: {F(PqToNits(max), "0.00")} nits, MaxFALL: {F(PqToNits(avg), "0.00")} nits" : null;
        var l5 = Level("Level5");
        int? left = Number(l5, "active_area_left_offset"), right = Number(l5, "active_area_right_offset"),
            top = Number(l5, "active_area_top_offset"), bottom = Number(l5, "active_area_bottom_offset");
        ActiveArea? area = left is >= 0 && right is >= 0 && top is >= 0 && bottom is >= 0
            ? new(left.Value, top.Value, right.Value, bottom.Value) : null;
        string? offsets = area is null ? null : $"top={top}, bottom={bottom}, left={left}, right={right}";
        var l6 = Level("Level6");
        int? l6max = Number(l6, "max_display_mastering_luminance"), l6min = Number(l6, "min_display_mastering_luminance"),
            cll = Number(l6, "max_content_light_level"), fall = Number(l6, "max_frame_average_light_level");
        string? mastering = l6max.HasValue && l6min.HasValue ? $"{F(l6min.Value / 10000d, "0.####")}/{l6max} nits" : null;
        string? l6Text = mastering is not null && cll.HasValue && fall.HasValue
            ? $"{mastering}, MaxCLL: {cll}, MaxFALL: {fall}" : null;
        int? dmIndex = Number(Level("Level254"), "dm_version_index");
        string? dmVersion = dmIndex switch { 1 => "1 (CM v2.9)", 2 => "2 (CM v4.0)", _ => dmIndex?.ToString(CultureInfo.InvariantCulture) };
        int? primary = Number(Level("Level9"), "source_primary_index");
        string? dcp = Number(Level("Level9"), "length") == 17
            ? string.Join(", ", new[] { "red", "green", "blue", "white" }.Select(c =>
                $"{c}=({Number(Level("Level9"), $"source_primary_{c}_x")}, {Number(Level("Level9"), $"source_primary_{c}_y")})"))
            : primary == 0 ? "DCI-P3 D65" : primary.HasValue ? $"Index {primary}" : null;
        string? profile = Number(first, "dovi_profile")?.ToString(CultureInfo.InvariantCulture);
        return new RpuAnalysis(path, new FileInfo(path).Length, profile, profile, null, dmVersion,
            root.GetArrayLength(), hasRefresh ? shots : null, mastering, l1Text, offsets, l6Text,
            trims.Count > 0 ? string.Join(", ", trims.Distinct().Order().Select(n => $"{n} nits")) : null,
            area, null, "", first.GetRawText()) { L9MasteringDcp = dcp };
    }

    private static double PqToNits(int pq)
    {
        double p = Math.Pow(pq / 4095d, 1 / (2523d / 32));
        return 10000 * Math.Pow(Math.Max(p - 3424d / 4096, 0) / (2413d / 128 - 2392d / 128 * p), 1 / (2610d / 16384));
    }
}

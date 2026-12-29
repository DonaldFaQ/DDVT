using System.Globalization;
using System.IO;
using System.Text.Json;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Calculates the L1 PQ threshold statistics used by the DDVT plot header.</summary>
public sealed record L1PlotStatistics(
    long SampleCount, long? MaxCllFrame, long? MaxFallFrame,
    IReadOnlyList<string> MaxCllLines, IReadOnlyList<string> MaxFallLines)
{
    public long FrameCount { get; init; }
    public long SceneCount { get; init; }
    public bool FrameLuminance { get; init; }
    public bool PixelPeak { get; init; }
    public bool LegacyComparison { get; init; }

    public static async Task<L1PlotStatistics> ReadAsync(string jsonPath, CancellationToken token)
    {
        (int Nits, int Pq)[] cllThresholds = [(4000, 3696), (2000, 3388), (1000, 3079), (500, 2771), (150, 2249)];
        (string Nits, int Pq)[] fallThresholds = [("91", 2042), ("50", 1803), ("25", 1542), ("10", 1229), ("2.5", 819)];
        long[] cll = new long[cllThresholds.Length], fall = new long[fallThresholds.Length];
        long frame = 0, samples = 0, scenes = 0;
        long? cllFrame = null, fallFrame = null;
        int maxCll = -1, maxFall = -1;
        using var stream = File.OpenRead(jsonPath);
        await foreach (var item in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(stream, cancellationToken: token))
        {
            if (frame == 0) scenes = 1;
            else if (item.TryGetProperty("vdr_dm_data", out var dm) && dm.ValueKind == JsonValueKind.Object &&
                dm.TryGetProperty("scene_refresh_flag", out var refresh) &&
                ((refresh.ValueKind == JsonValueKind.Number && refresh.TryGetInt32(out int flag) && flag != 0) ||
                 refresh.ValueKind == JsonValueKind.True)) scenes++;
            if (TryLevel1(item, out int max, out int avg))
            {
                samples++;
                if (max > maxCll) { maxCll = max; cllFrame = frame; }
                if (avg > maxFall) { maxFall = avg; fallFrame = frame; }
                for (int i = 0; i < cll.Length; i++) if (max > cllThresholds[i].Pq) cll[i]++;
                for (int i = 0; i < fall.Length; i++) if (avg > fallThresholds[i].Pq) fall[i]++;
            }
            frame++;
        }
        string Percent(long count) => count == 0 || samples == 0 ? "0" :
            (100.0 * count / samples).ToString("F2", CultureInfo.InvariantCulture);
        return new(samples, cllFrame, fallFrame,
            cllThresholds.Select((t, i) => PlotText.Format("MaxCLL above {0} nits: {1} %", t.Nits, Percent(cll[i]))).ToArray(),
            fallThresholds.Select((t, i) => PlotText.Format("MaxFALL above {0} nits: {1} %", t.Nits, Percent(fall[i]))).ToArray()) { FrameCount = frame, SceneCount = scenes };
    }

    // HDR10+ plot defaults to the maximum histogram value for its peak series.
    // JSON luminance values are linear nits multiplied by ten.
    public static async Task<(L1PlotStatistics Statistics, int Frames, int Scenes)> ReadHdr10PlusAsync(
        string jsonPath, CancellationToken token)
    {
        using var stream = File.OpenRead(jsonPath);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        var root = document.RootElement;
        var frames = root.GetProperty("SceneInfo");
        int[] cllThresholds = [4000, 2000, 1000, 500, 150];
        double[] fallThresholds = [91, 50, 25, 10, 2.5];
        long[] cll = new long[5], fall = new long[5];
        long count = 0;
        int peak = -1, average = -1, scenes = 0;
        long? peakFrame = null, averageFrame = null;
        if (root.TryGetProperty("SceneInfoSummary", out var summary) &&
            summary.TryGetProperty("SceneFirstFrameIndex", out var cuts) && cuts.ValueKind == JsonValueKind.Array)
            scenes = cuts.GetArrayLength();
        foreach (var frame in frames.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            long index = frame.TryGetProperty("SequenceFrameIndex", out var seq) && seq.TryGetInt64(out long n) ? n : count;
            count++;
            if (!frame.TryGetProperty("LuminanceParameters", out var lum) ||
                !lum.TryGetProperty("LuminanceDistributions", out var dist) ||
                !dist.TryGetProperty("DistributionValues", out var values) || values.ValueKind != JsonValueKind.Array ||
                !lum.TryGetProperty("AverageRGB", out var avg) || !avg.TryGetInt32(out int avgValue)) continue;
            int maxValue = -1;
            foreach (var value in values.EnumerateArray())
                if (value.TryGetInt32(out int v)) maxValue = Math.Max(maxValue, v);
            if (maxValue < 0) continue;
            // SequenceFrameIndex is zero-based. Display the frame number starting at one.
            if (maxValue > peak) { peak = maxValue; peakFrame = index + 1; }
            if (avgValue > average) { average = avgValue; averageFrame = index + 1; }
            for (int i = 0; i < 5; i++)
            {
                if (maxValue > cllThresholds[i] * 10) cll[i]++;
                if (avgValue > fallThresholds[i] * 10) fall[i]++;
            }
        }
        string Percent(long value) => value == 0 || count == 0 ? "0" :
            (100.0 * value / count).ToString("F2", CultureInfo.InvariantCulture);
        var result = new L1PlotStatistics(count, peakFrame, averageFrame,
            cllThresholds.Select((v, i) => PlotText.Format("MaxCLL above {0} nits: {1} %", v, Percent(cll[i]))).ToArray(),
            fallThresholds.Select((v, i) => PlotText.Format("MaxFALL above {0} nits: {1} %", v.ToString("0.#", CultureInfo.InvariantCulture), Percent(fall[i]))).ToArray());
        return (result, checked((int)count), scenes);
    }
    private static bool TryLevel1(JsonElement frame, out int max, out int avg)
    {
        max = avg = 0;
        if (!frame.TryGetProperty("vdr_dm_data", out var dm) || dm.ValueKind != JsonValueKind.Object) return false;
        foreach (string version in new[] { "cmv29_metadata", "cmv40_metadata" })
        {
            if (!dm.TryGetProperty(version, out var metadata) || metadata.ValueKind != JsonValueKind.Object ||
                !metadata.TryGetProperty("ext_metadata_blocks", out var blocks) || blocks.ValueKind != JsonValueKind.Array) continue;
            foreach (var block in blocks.EnumerateArray())
                if (block.TryGetProperty("Level1", out var l1) &&
                    l1.TryGetProperty("max_pq", out var m) && m.TryGetInt32(out max) &&
                    l1.TryGetProperty("avg_pq", out var a) && a.TryGetInt32(out avg)) return true;
        }
        return false;
    }
}

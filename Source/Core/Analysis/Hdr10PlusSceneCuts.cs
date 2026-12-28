using System.Text.Json;

namespace DDVT.Toolset.Core.Analysis;

public static class Hdr10PlusSceneCuts
{
    public static async Task<long[]> ReadAsync(string path, CancellationToken token = default)
    {
        await using var stream = File.OpenRead(path);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        var root = document.RootElement;
        var cuts = new SortedSet<long>();
        if (root.TryGetProperty("SceneInfoSummary", out var summary) &&
            summary.ValueKind == JsonValueKind.Object &&
            summary.TryGetProperty("SceneFirstFrameIndex", out var indices) &&
            indices.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in indices.EnumerateArray())
                if (item.TryGetInt64(out long frame) && frame >= 0) cuts.Add(frame);
        }
        if (cuts.Count == 0 && root.TryGetProperty("SceneInfo", out var scenes) &&
            scenes.ValueKind == JsonValueKind.Array)
        {
            long position = 0;
            long? previousScene = null;
            foreach (var scene in scenes.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                if (scene.ValueKind != JsonValueKind.Object) { position++; continue; }
                long? id = scene.TryGetProperty("SceneId", out var idValue) && idValue.TryGetInt64(out long i) ? i : null;
                bool first = scene.TryGetProperty("SceneFrameIndex", out var local) && local.TryGetInt64(out long n) && n == 0;
                long frame = scene.TryGetProperty("SequenceFrameIndex", out var sequence) && sequence.TryGetInt64(out long s) ? s : position;
                if ((first || (id.HasValue && id != previousScene)) && frame >= 0) cuts.Add(frame);
                previousScene = id;
                position++;
            }
        }
        return cuts.ToArray();
    }
}
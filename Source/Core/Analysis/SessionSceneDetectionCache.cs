using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Completed scene detection reports remain available for the entire DDVT session.</summary>
internal static class SessionSceneDetectionCache
{
    private sealed record Key(MediaFileIdentity Source, MediaFileIdentity? Reference, string Mode,
        string Video, string Settings, string Cuts);
    private static readonly MediaFileIdentityProvider Identity = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Key, SceneCutComparison> Reports = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Key, SemaphoreSlim> Gates = new();

    internal static async Task<SceneCutComparison?> GetAsync(string sourcePath, string? referencePath, string mode,
        VideoAnalysisResult video, IReadOnlyList<long>? cuts, Func<Task<SceneCutComparison?>> analyze, CancellationToken token)
    {
        static MediaFileIdentity Normalize(MediaFileIdentity id) => id with { FullPath = id.FullPath.ToUpperInvariant() };
        var source = Normalize(await Identity.CreateAsync(sourcePath, token));
        MediaFileIdentity? reference = referencePath is not null && File.Exists(referencePath)
            ? Normalize(await Identity.CreateAsync(referencePath, token)) : null;
        var options = AppSettings.LoadModule("Options");
        string settings = options["SceneCutSearchFrames"] + "|" + options["VariableSceneCutSearch"];
        string videoKey = string.Join("|", video.FrameCount, video.FrameRate, video.DurationSeconds.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            video.SelectedVideoStreamIndex, video.StreamLayout?.BaseLayerIndex, video.IsRawElementaryStream);
        var key = new Key(source, reference, mode, videoKey, settings,
            cuts is null ? "" : string.Join(",", cuts));
        if (Reports.TryGetValue(key, out var cached)) return cached;
        var gate = Gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token);
        try
        {
            if (Reports.TryGetValue(key, out cached)) return cached;
            var result = await analyze();
            token.ThrowIfCancellationRequested();
            if (result is not null && source == Normalize(await Identity.CreateAsync(sourcePath, token)) &&
                (reference is null || reference == Normalize(await Identity.CreateAsync(referencePath!, token))))
                Reports[key] = result;
            return result;
        }
        finally { gate.Release(); }
    }

    internal static void DeleteForSource(string path)
    {
        string full = Path.GetFullPath(path).ToUpperInvariant();
        foreach (var key in Reports.Keys)
            if (key.Source.FullPath == full || key.Reference?.FullPath == full) Reports.TryRemove(key, out _);
    }
}

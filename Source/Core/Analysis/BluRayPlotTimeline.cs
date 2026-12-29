using System.Globalization;
using DDVT.Toolset.Core.Media;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Resolves playlist play items to video streams and presentation-frame ranges.</summary>
internal sealed class BluRayPlotTimeline : IDisposable
{
    internal sealed record Part(string Path, int StreamIndex, int First, int End, int FrameCount, double Duration);
    private readonly IDisposable _mount;
    internal IReadOnlyList<Part> Parts { get; }
    private BluRayPlotTimeline(IDisposable mount, IReadOnlyList<Part> parts) { _mount = mount; Parts = parts; }
    public void Dispose() => _mount.Dispose();

    internal static int VideoIndex(StreamAnalysisResult layout, int? ordinal, bool baseLayer)
    {
        if (baseLayer || layout.IsDualLayer || ordinal is null) return layout.BaseLayerIndex;
        if (ordinal < 0 || ordinal >= layout.AllVideoStreams.Count)
            throw new InvalidDataException(T("The selected video stream was not found in the Blu-ray playlist."));
        return layout.AllVideoStreams[ordinal.Value].Index;
    }

    internal static async Task<BluRayPlotTimeline?> CreateAsync(string input, ToolLocator tools,
        ProcessRunner runner, bool baseLayer, CancellationToken token)
    {
        var selection = BluRayPlaylists.GetSelection(input);
        if (selection is null) return null;
        var mount = BluRayIsoMounts.Acquire(selection.Source);
        try
        {
            var (disc, _) = BluRayPlaylists.Read(selection.Source);
            using (disc)
            {
                var parts = new List<Part>();
                var cache = new Dictionary<string, (string Path, int Index, double[] Times)>();
                string probe = tools.Find("ffprobe.exe") ?? throw new FileNotFoundException(T("External tool not found."));
                foreach (var clip in selection.Playlist.Clips)
                {
                    token.ThrowIfCancellationRequested();
                    if (!cache.TryGetValue(clip.Id, out var item))
                    {
                        string path = disc.ResolveClip(clip.Id);
                        var layout = await new StreamAnalyzer(tools, runner).AnalyzeAsync(path, token);
                        int index = VideoIndex(layout, selection.VideoOrdinal, baseLayer);
                        var result = await runner.RunAsync(probe, ["-v", "error", "-select_streams",
                            index.ToString(CultureInfo.InvariantCulture), "-show_frames", "-show_entries",
                            "frame=best_effort_timestamp_time:frame_side_data=", "-of", "default=noprint_wrappers=1:nokey=1", path],
                            cancellationToken: token);
                        if (result.ExitCode != 0) throw new InvalidDataException(T("The Blu-ray playlist or video clip could not be read."));
                        var times = result.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                            .Select(line => double.TryParse(line.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var time) ? time : double.NaN)
                            .Where(double.IsFinite).ToArray();
                        if (times.Length == 0 || times.Where((t, i) => i > 0 && t <= times[i - 1]).Any())
                            throw new InvalidDataException(T("The Blu-ray playlist RPU frames could not be aligned with the video frames."));
                        item = (path, index, times);
                        cache.Add(clip.Id, item);
                    }
                    double start = clip.InTicks / 45000d, end = clip.OutTicks / 45000d;
                    int first = LowerBound(item.Times, start - 0.00002), last = LowerBound(item.Times, end - 0.00002);
                    if (first >= last || first >= item.Times.Length || item.Times[first] - start > .1 ||
                        end - item.Times[last - 1] > .2)
                        throw new InvalidDataException(T("The Blu-ray playlist RPU frames could not be aligned with the video frames."));
                    parts.Add(new(item.Path, item.Index, first, last, item.Times.Length, clip.Duration / 45000d));
                }
                return new(mount, parts);
            }
        }
        catch { mount.Dispose(); throw; }
    }

    private static int LowerBound(double[] values, double target)
    {
        int lo = 0, hi = values.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (values[mid] < target) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
}

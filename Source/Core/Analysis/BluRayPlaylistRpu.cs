using System.Globalization;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Media;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Builds a playlist-ordered RPU stream for metadata plots.</summary>
internal sealed class BluRayPlaylistRpu(ToolLocator tools, ProcessRunner runner)
{
    internal async Task<string?> CreateAsync(string input, string work, CancellationToken token)
    {
        var selection = BluRayPlaylists.GetSelection(input);
        if (selection is null) return null;
        using var access = BluRayIsoMounts.Acquire(selection.Source);
        var (disc, _) = BluRayPlaylists.Read(selection.Source);
        using (disc)
        {
            string output = Path.Combine(work, "playlist-rpu.bin");
            var cache = new Dictionary<string, (byte[] Bytes, List<int> Starts, double[] Times)>(StringComparer.OrdinalIgnoreCase);
            using var destination = File.Create(output);
            foreach (var clip in selection.Playlist.Clips)
            {
                token.ThrowIfCancellationRequested();
                if (!cache.TryGetValue(clip.Id, out var data))
                {
                    string path = disc.ResolveClip(clip.Id);
                    var streams = await new StreamAnalyzer(tools, runner).AnalyzeAsync(path, token);
                    if (streams.HevcStreams.Count == 0)
                        throw new InvalidDataException(T("No HEVC stream was found for Dolby Vision RPU extraction."));
                    int index = streams.IsDualLayer ? streams.EnhancementLayerIndex :
                        BluRayPlotTimeline.VideoIndex(streams, selection.VideoOrdinal, false);
                    if (!streams.IsDualLayer && selection.VideoOrdinal is not null &&
                        streams.RpuCandidateIndices.Count > 0 && !streams.RpuCandidateIndices.Contains(index))
                        throw new InvalidDataException(T("No Dolby Vision RPU detected."));
                    string rpu = Path.Combine(work, "clip-" + clip.Id + ".bin");
                    await new RpuExtractor(tools, runner).ExtractFromContainerAsync(path, index, rpu,
                        cancellationToken: token, showProgress: true, singleVideo: streams.AllVideoStreams.Count == 1);
                    string probe = tools.Find("ffprobe.exe") ?? throw new FileNotFoundException(T("External tool not found."));
                    // The base layer provides the presentation timestamps for dual-layer clips.
                    int videoIndex = BluRayPlotTimeline.VideoIndex(streams, selection.VideoOrdinal, false);
                    var result = await runner.RunAsync(probe, ["-v", "error", "-select_streams",
                        videoIndex.ToString(CultureInfo.InvariantCulture), "-show_frames", "-show_entries",
                        "frame=best_effort_timestamp_time:frame_side_data=", "-of", "default=noprint_wrappers=1:nokey=1", path],
                        cancellationToken: token);
                    if (result.ExitCode != 0) throw new InvalidDataException(T("The Blu-ray playlist or video clip could not be read."));
                    var times = result.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                        .Select(line => double.TryParse(line.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var time) ? time : double.NaN)
                        .Where(double.IsFinite).ToArray();
                    byte[] bytes = await File.ReadAllBytesAsync(rpu, token);
                    var starts = FindNalStarts(bytes);
                    if (starts.Count != times.Length || starts.Count == 0 ||
                        times.Where((time, i) => i > 0 && time <= times[i - 1]).Any())
                        throw new InvalidDataException(T("The Blu-ray playlist RPU frames could not be aligned with the video frames."));
                    data = (bytes, starts, times);
                    cache.Add(clip.Id, data);
                }
                // MPLS in/out times use the same 45 kHz clock as the clip's presentation timestamps.
                double start = clip.InTicks / 45000d, end = clip.OutTicks / 45000d;
                int first = LowerBound(data.Times, start - 0.00002);
                int last = LowerBound(data.Times, end - 0.00002);
                if (first >= last || first >= data.Times.Length ||
                    data.Times[first] - start > 0.1 || end - data.Times[last - 1] > 0.2)
                    throw new InvalidDataException(T("The Blu-ray playlist RPU frames could not be aligned with the video frames."));
                int byteStart = data.Starts[first];
                int byteEnd = last < data.Starts.Count ? data.Starts[last] : data.Bytes.Length;
                await destination.WriteAsync(data.Bytes.AsMemory(byteStart, byteEnd - byteStart), token);
            }
            return output;
        }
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

    private static List<int> FindNalStarts(byte[] bytes)
    {
        var starts = new List<int>();
        for (int i = 0; i + 6 <= bytes.Length; i++)
        {
            if (bytes[i] == 0 && bytes[i + 1] == 0 && bytes[i + 2] == 0 && bytes[i + 3] == 1 &&
                ((bytes[i + 4] >> 1) & 0x3f) == 62)
            {
                starts.Add(i);
                i += 5;
            }
        }
        if (starts.Count > 0 && starts[0] != 0) starts.Clear();
        return starts;
    }
}

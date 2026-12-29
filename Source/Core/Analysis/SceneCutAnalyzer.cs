using System.Globalization;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

public sealed record SceneWindow(long Start, long End, IReadOnlyList<long> VideoCuts);
public sealed record SceneCutComparison(IReadOnlyList<SceneWindow> Windows,
    IReadOnlyList<long> RpuCuts, long? Delay, bool InsufficientEvidence)
{
    public string? Warning { get; init; }
    public bool ReferenceIsVideo { get; init; }
    public long? OffsetAtStart { get; init; }
    public long? OffsetAtEnd { get; init; }
    public bool HasVariableOffset => OffsetAtStart.HasValue && OffsetAtEnd.HasValue && OffsetAtStart != OffsetAtEnd;
    public IReadOnlyDictionary<long, long?> MatchedVideoFrames { get; init; } = new Dictionary<long, long?>();
    public IReadOnlyDictionary<long, bool?> FrameResults { get; init; } = new Dictionary<long, bool?>();
    public IReadOnlyList<SceneCutDifferenceEntry> Differences { get; init; } = [];
}

public sealed class SceneCutAnalyzer(ToolLocator tools, ProcessRunner runner)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Path, long Size, long Modified, string Stream), double>
        _packetOrigins = new();
    private string Need(string name) => tools.Find(name) ?? throw new FileNotFoundException(
        T("Required external tool '{0}' was not found in the tools directory.", name));

    public async Task<SceneCutComparison> AnalyzeHdrAsync(string input, VideoAnalysisResult video,
        CancellationToken token, Action<string>? status = null, Action<double?>? progress = null,
        Action<long, long>? onFrame = null)
        => (await SessionSceneDetectionCache.GetAsync(input, null, "HDR", video, null,
            async () => await AnalyzeHdrCoreAsync(input, video, token, status, progress, onFrame), token))!;

    private async Task<SceneCutComparison> AnalyzeHdrCoreAsync(string input, VideoAnalysisResult video,
        CancellationToken token, Action<string>? status, Action<double?>? progress,
        Action<long, long>? onFrame)
    {
        using var temp = TempArtifactRegistry.BeginOperation();
        string json = Path.Combine(temp.DirectoryPath, "hdr-scenes.json");
        long.TryParse(video.FrameCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out long total);
        void Observe(object? sender, ProcessOutputEvent output)
        {
            if (!Path.GetFileName(output.ExecutablePath).Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase)) return;
            var match = Regex.Match(output.Text, @"^frame=\s*(\d+)");
            if (!match.Success || !long.TryParse(match.Groups[1].Value, out long frame)) return;
            onFrame?.Invoke(frame, total);
            if (total > 0) progress?.Invoke(Math.Min(99, 100d * frame / total));
        }
        status?.Invoke(T("Analyzing HDR10+ JSON …"));
        progress?.Invoke(null);
        runner.OutputReceived += Observe;
        try
        {
            await new Hdr10PlusStreamExtractor(tools, runner).ExtractAsync(input,
                video.SelectedVideoStreamIndex ?? video.StreamLayout?.BaseLayerIndex, json, token,
                preferFfmpegTunneling: true);
        }
        finally { runner.OutputReceived -= Observe; }
        var cuts = await Hdr10PlusSceneCuts.ReadAsync(json, token);
        return await AnalyzeAsync(input, video, token, status, progress,
            onFrame: onFrame, suppliedCuts: cuts);
    }

    /// <summary>Compare the donor picture with the target picture. Null means the donor
    /// cannot supply enough comparable cuts and the caller should use metadata instead.</summary>
    public async Task<SceneCutComparison?> AnalyzeVideosAsync(string target, VideoAnalysisResult targetVideo,
        string donor, VideoAnalysisResult donorVideo, CancellationToken token, Action<string>? status = null,
        Action<double?>? progress = null, Action<long, long>? onFrame = null)
        => await SessionSceneDetectionCache.GetAsync(target, donor, "video:" + donorVideo.FrameCount + "|" + donorVideo.FrameRate +
            "|" + donorVideo.SelectedVideoStreamIndex, targetVideo, null,
            () => AnalyzeVideosCoreAsync(target, targetVideo, donor, donorVideo, token, status, progress, onFrame), token);

    private async Task<SceneCutComparison?> AnalyzeVideosCoreAsync(string target, VideoAnalysisResult targetVideo,
        string donor, VideoAnalysisResult donorVideo, CancellationToken token, Action<string>? status,
        Action<double?>? progress, Action<long, long>? onFrame)
    {
        if (targetVideo.IsRawElementaryStream || donorVideo.IsRawElementaryStream ||
            !TryGetFrameRate(targetVideo.FrameRate, out double targetFps) ||
            !TryGetFrameRate(donorVideo.FrameRate, out double donorFps) ||
            Math.Abs(targetFps - donorFps) > 0.001 ||
            !long.TryParse(donorVideo.FrameCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out long count) || count < 20)
            return null;

        // Bound decoding to two non-overlapping regions. The usual comparison then
        // searches the target around the measured donor cuts, using the same scorer.
        long length = Math.Min(6000, count / 2);
        var ranges = new (long Start, long End)[] { (0, length - 1), (count - length, count - 1) };
        var evaluable = new HashSet<long>();
        foreach (var range in ranges)
            for (long frame = range.Start + 1; frame <= range.End; frame++) evaluable.Add(frame);
        string map = donorVideo.StreamLayout?.BaseLayerIndex is int index ? $"0:{index}" : "0:v:0";
        status?.Invoke(T("Analyzing donor video scene cuts …"));
        var cuts = await ScanSeekRangesAsync(Need("ffmpeg.exe"), donor, map, ranges, evaluable,
            donorFps, token, progress, onFrame);
        if (cuts.Count < 6) return null;
        var result = await AnalyzeAsync(target, targetVideo, token, status, progress,
            onFrame: onFrame, suppliedCuts: cuts.Order().ToArray());
        return result with { ReferenceIsVideo = true };
    }

    public async Task<SceneCutComparison> AnalyzeAsync(string input, VideoAnalysisResult video,
        CancellationToken token, Action<string>? status = null, Action<double?>? progress = null,
        Func<string, CancellationToken, Task>? provideRpu = null, Action<long, long>? onFrame = null,
        IReadOnlyList<long>? suppliedCuts = null, string? metadataSource = null)
    {
        // A custom provider without an identity cannot safely share results.
        if (provideRpu is not null && metadataSource is null)
            return await AnalyzeCoreAsync(input, video, token, status, progress, provideRpu, onFrame, suppliedCuts);
        return (await SessionSceneDetectionCache.GetAsync(input, metadataSource, "RPU", video, suppliedCuts,
            async () => await AnalyzeCoreAsync(input, video, token, status, progress, provideRpu, onFrame, suppliedCuts), token))!;
    }

    private async Task<SceneCutComparison> AnalyzeCoreAsync(string input, VideoAnalysisResult video,
        CancellationToken token, Action<string>? status, Action<double?>? progress,
        Func<string, CancellationToken, Task>? provideRpu, Action<long, long>? onFrame, IReadOnlyList<long>? suppliedCuts)
    {
        if (BluRayPlaylists.IsBluRayInput(input))
            throw new NotSupportedException(T("Scene-cut analysis is unavailable for Blu-ray sources."));
        using var silentAnalysis = runner.DebugLog?.SuppressAnalysisWrites();
        using var silentProcesses = runner.SuppressLogging();
        runner.Trace?.Invoke("INPUT", input);
        string ffmpeg = Need("ffmpeg.exe");
        void Report(string message) { runner.Trace?.Invoke("STEP", message); status?.Invoke(message); }
        using var tempOperation = TempArtifactRegistry.BeginOperation();
        string work = tempOperation.DirectoryPath;
        runner.Trace?.Invoke("WORK DIRECTORY", work);
        try
        {
            long.TryParse(video.FrameCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out long knownCount);
            long[] rpuCuts;
            if (suppliedCuts is not null)
                rpuCuts = suppliedCuts.Where(f => f >= 0).Distinct().Order().ToArray();
            else
            {
            string dovi = Need("dovi_tool.exe");
            Report(T("Extracting RPU scene cuts …"));
            progress?.Invoke(video.IsRawElementaryStream ? null : 0);
            string rpu = Path.Combine(work, "RPU.bin");
            var extractor = new RpuExtractor(tools, runner);
            if (provideRpu is not null)
                await provideRpu(rpu, token);
            else if (video.IsRawElementaryStream)
                await extractor.ExtractFromHevcAsync(input, rpu, cancellationToken: token);
            else
                await WithFrameProgressAsync(() => extractor.ExtractFromContainerAsync(input,
                    video.StreamLayout?.IsDualLayer == true ? video.StreamLayout.EnhancementLayerIndex : video.StreamLayout?.BaseLayerIndex,
                    rpu, cancellationToken: token, showProgress: true, singleVideo: video.VideoCount == "1",
                    allowNativeFallback: false), knownCount, progress, onFrame);
            progress?.Invoke(null);
            Report(T("Reading RPU scene cuts …"));
            string scenes = Path.Combine(work, "scenes.txt");
            var export = await runner.RunAsync(dovi, new[] { "export","-i",rpu,"-d","scenes=" + scenes }, cancellationToken: token);
            Ensure(export);
            if (!File.Exists(scenes)) throw new InvalidDataException(T("The RPU scene-cut export was not created."));
            runner.Trace?.Invoke("RPU FILE", $"{rpu} · {new FileInfo(rpu).Length} bytes");
            rpuCuts = Regex.Matches(await File.ReadAllTextAsync(scenes, token), @"\d+")
                .Select(m => long.Parse(m.Value, CultureInfo.InvariantCulture)).Distinct().Order().ToArray();


            }
            if (rpuCuts.Count(frame => frame > 0) < 2)
                return new([], [], null, true)
                { Warning = "Too few RPU scene cuts for analysis." };
            long count = knownCount;
            if (count < 2)
            {
                Report(T("Counting video frames..."));
                var indexed = AviSynthRawTiming.IsHevc(video.Codec) || AviSynthRawTiming.IsRawHevc(input)
                    ? await AviSynthRawTiming.TryReadAsync(input, runner, token,
                        video.SelectedVideoStreamIndex ?? video.StreamLayout?.BaseLayerIndex, progress)
                    : null;
                if (indexed is { } timing)
                    count = timing.Frames;
                else
                {
                var probe = await runner.RunAsync(Need("ffprobe.exe"), new[] {
                    "-v","error","-select_streams", video.StreamLayout?.BaseLayerIndex is int bi ? bi.ToString(CultureInfo.InvariantCulture) : "v:0",
                    "-count_frames","-show_entries","stream=nb_read_frames","-of","default=nw=1:nk=1", input
                }, cancellationToken: token);
                Ensure(probe);
                if (!long.TryParse(probe.StandardOutput.Trim().Split('\n')[0].Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out count))
                    throw new InvalidDataException(T("The video frame count could not be determined."));
                }
            }
            if (count < 3)
                return new([], [], null, true)
                { Warning = "Too few video frames for scene-cut analysis." };
            string map = video.StreamLayout?.BaseLayerIndex is int index ? $"0:{index}" : "0:v:0";
            // Frame zero has no preceding video frame for comparison.
            // Skip out-of-range RPU cuts from either end before selecting pairs.
            var validCuts = rpuCuts.Skip(1).SkipLast(1).Where(f => f >= 1 && f < count).ToArray();
            if (validCuts.Length < 4)
                return new([], [], null, true)
                { Warning = "At least four usable RPU scene cuts are required, two at each end." };
            int perSide = Math.Min(5, validCuts.Length / 2);
            var frontTargets = validCuts.Take(perSide).ToArray();
            var backTargets = validCuts.TakeLast(perSide).ToArray();
            var targets = frontTargets.Concat(backTargets).ToArray();
            runner.Trace?.Invoke("SELECTED RPU SCENE CUTS", $"Count: {targets.Length}\n{string.Join(", ", targets)}");
            if (targets.Length == 0)
                return new([], [], null, true);

            // Include the predecessor of every candidate frame so scdet compares
            // consecutive original frames, including around possible offsets.
            var settings = DDVT.Toolset.Core.Settings.AppSettings.LoadModule("Options");
            long tolerance = int.TryParse(settings["SceneCutSearchFrames"]?.ToString(), out int configured)
                ? Math.Clamp(configured, 100, 10000) : 1000;
            var evaluable = new HashSet<long>();
            var videoCuts = new HashSet<long>();
            // Raw streams require decoding from the beginning. Scan them once.
            bool variableSearch = !bool.TryParse(settings["VariableSceneCutSearch"]?.ToString(), out bool variable) || variable;
            long radius = !variableSearch || video.IsRawElementaryStream || !TryGetFrameRate(video.FrameRate, out _)
                ? tolerance : Math.Min(100, tolerance);
            long firstRadius = radius;
            int pass = 0;
            int totalPasses = radius == tolerance ? 1 : 1 + (int)Math.Ceiling((tolerance - radius) / 100d);
            while (true)
            {
            var wanted = new SortedSet<long>();
            foreach (long target in targets)
                for (long f = Math.Max(1, target - radius); f <= Math.Min(count - 1, target + radius); f++)
                    if (!evaluable.Contains(f)) wanted.Add(f);
            var ranges = new List<(long Start, long End)>();
            foreach (long f in wanted)
            {
                // scdet also uses the preceding frame difference, so retain
                // two warm-up frames at each independently decoded boundary.
                if (ranges.Count > 0 && f <= ranges[^1].End + 2)
                    ranges[^1] = (ranges[^1].Start, f);
                else ranges.Add((Math.Max(0, f - 2), f));
            }
            if (ranges.Count == 0) break;
            var selected = new List<long>();
            var newEvaluable = new HashSet<long>(wanted);
            foreach (var range in ranges)
                for (long f = range.Start; f <= range.End; f++) selected.Add(f);
            pass++;
            Report(variableSearch && firstRadius < tolerance
                ? T("Analyzing video scene cuts …") + " · " + T("Pass {0}/{1}", pass, totalPasses)
                : T("Analyzing video scene cuts …"));
            progress?.Invoke(0);
            if (!video.IsRawElementaryStream && TryGetFrameRate(video.FrameRate, out double fps))
            {
                videoCuts.UnionWith(await ScanSeekRangesAsync(ffmpeg, input, map, ranges, newEvaluable, fps, token, progress, onFrame));
            }
            else
            {
            string expression = string.Join("+", ranges.Select(r =>
                FormattableString.Invariant($"between(n,{r.Start},{r.End})")));
            string filterPath = Path.Combine(work, "scene-filter.txt");
            await File.WriteAllTextAsync(filterPath,
                $"trim=end_frame={ranges[^1].End + 1},select='{expression}',scale=320:-2,scdet=threshold=3.0,metadata=mode=print:key=lavfi.scd.time:file=-", token);


            long lastPercent = -1;
            void ObserveScan(object? sender, ProcessOutputEvent output)
            {
                if (Path.GetFileName(output.ExecutablePath).Equals("dovi_tool.exe", StringComparison.OrdinalIgnoreCase))
            {
                var pct = Regex.Match(output.Text, @"(?<![\d.,])(\d{1,3}(?:[.,]\d+)?)\s*%");
                if (pct.Success && double.TryParse(pct.Groups[1].Value.Replace(',', '.'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double value) && value <= 100) progress?.Invoke(value);
                return;
            }
            if (progress is null || selected.Count == 0 ||
                    !Path.GetFileName(output.ExecutablePath).Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase)) return;
                var match = Regex.Match(output.Text, @"^frame=\s*(\d+)");
                if (!match.Success || !long.TryParse(match.Groups[1].Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out long frame)) return;
                onFrame?.Invoke(frame, selected.Count);
                long percent = Math.Clamp((long)(100.0 * frame / selected.Count), 0, 100);
                if (percent == lastPercent) return;
                lastPercent = percent;
                progress(percent);
            }
            runner.OutputReceived += ObserveScan;
            ProcessResult scan;
            try
            {
                scan = await runner.RunAsync(ffmpeg, new[] {
                    "-hide_banner","-nostdin","-v","error","-nostats","-stats_period","0.2","-progress","pipe:2","-threads",
                    Math.Clamp(Environment.ProcessorCount / 2, 2, 8).ToString(CultureInfo.InvariantCulture),
                    "-i",input,"-map",map,"-an","-sn","-dn","-filter_script:v",filterPath,
                    "-fps_mode","passthrough","-f","null","NUL"
                }, cancellationToken: token);
            }
            finally { runner.OutputReceived -= ObserveScan; }
            Ensure(scan);
            progress?.Invoke(100);

            foreach (Match match in Regex.Matches(scan.StandardOutput, @"(?m)^frame:(\d+)\s+pts:"))
            {
                if (long.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long i)
                    && i >= 0 && i < selected.Count && newEvaluable.Contains(selected[(int)i]))
                    videoCuts.Add(selected[(int)i]);
            }

            }

            evaluable.UnionWith(newEvaluable);
            long midpoint = count / 2;
            var windows = new[] {
                new SceneWindow(0, midpoint, videoCuts.Where(f => f < midpoint).Order().ToArray()),
                new SceneWindow(midpoint, count, videoCuts.Where(f => f >= midpoint).Order().ToArray())
            };
            var scores = new List<(long Delay, int Front, int Back)>();
            var frontScores = new List<(long Delay, int Score)>();
            var backScores = new List<(long Delay, int Score)>();
            for (long delay = -radius; delay <= radius; delay++)
            {
                int CountMatches(long[] group) => group.Select(f => f + delay)
                    .Where(f => f >= 1 && f < count && evaluable.Contains(f) && videoCuts.Contains(f))
                    .Distinct().Count();
                int front = CountMatches(frontTargets);
                int back = CountMatches(backTargets);
                // A missed cut must not shift the correspondence of later cuts.
                bool frontValid = front >= 2;
                bool backValid = back >= 2;
                if (frontValid) frontScores.Add((delay, front));
                if (backValid) backScores.Add((delay, back));
                if (frontValid && backValid) scores.Add((delay, front, back));
            }
            int bestScore = scores.Count == 0 ? 0 : scores.Max(v => v.Front + v.Back);
            var best = scores.Where(s => s.Front + s.Back == bestScore).ToList();
            static long? UniqueOffset(List<(long Delay, int Score)> candidates)
            {
                if (candidates.Count == 0) return null;
                int max = candidates.Max(c => c.Score);
                var winners = candidates.Where(c => c.Score == max).Take(2).ToArray();
                return winners.Length == 1 ? winners[0].Delay : null;
            }
            long? frontOffset = UniqueOffset(frontScores), backOffset = UniqueOffset(backScores);
            bool variableOffset = frontOffset.HasValue && backOffset.HasValue && frontOffset != backOffset;
            progress?.Invoke(100);
            long? confirmedDelay = !variableOffset && best.Count == 1 &&
                frontOffset.HasValue && frontOffset == backOffset ? best[0].Delay : null;
            var matches = new Dictionary<long, long?>();
            var used = new HashSet<long>();
            foreach (long target in targets)
            {
                var candidates = videoCuts.Where(f => !used.Contains(f) && Math.Abs(f - target) <= radius)
                    .OrderBy(f => Math.Abs(f - target)).ThenBy(f => f).ToArray();
                long? sideOffset = variableOffset ? (frontTargets.Contains(target) ? frontOffset : backOffset) : confirmedDelay;
                long? match = sideOffset is long delay
                    ? videoCuts.Contains(target + delay) ? target + delay : null
                    : candidates.Length == 0 ? null
                    : candidates.Length > 1 && Math.Abs(candidates[0] - target) == Math.Abs(candidates[1] - target)
                        ? null : candidates[0];
                matches[target] = match;
                if (match is long found) used.Add(found);
            }
            var results = matches.ToDictionary(p => p.Key, p => evaluable.Contains(p.Key) ? (bool?)p.Value.HasValue : null);
            // Compare only frames within the measured ranges. Unscanned frames
            // cannot be classified as missing video scene cuts.
            var differences = SceneCutDifference.Compare(rpuCuts.Where(evaluable.Contains),
                videoCuts.Order(), "Metadata", "Video");
            if (confirmedDelay is null && !variableOffset && radius < tolerance)
            {
                radius = Math.Min(tolerance, radius + 100);
                continue;
            }
            return new(windows, targets, confirmedDelay, best.Count > 1)
                { FrameResults = results, MatchedVideoFrames = matches, Differences = differences,
                    OffsetAtStart = variableOffset ? frontOffset : null, OffsetAtEnd = variableOffset ? backOffset : null };
            }
            return new([], targets, null, true);

        }
        finally
        {
            runner.Trace?.Invoke("CLEANUP", work);
        }
    }

    private static bool TryGetFrameRate(string text, out double fps)
    {
        fps = 0;
        var rational = Regex.Match(text, @"(\d+)\s*/\s*(\d+)");
        if (rational.Success &&
            double.TryParse(rational.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) &&
            double.TryParse(rational.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0)
            fps = n / d;
        else
        {
            var number = Regex.Match(text, @"\d+(?:[.,]\d+)?");
            if (number.Success)
                double.TryParse(number.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out fps);
        }
        return double.IsFinite(fps) && fps >= 1 && fps <= 240;
    }

    private async Task<HashSet<long>> ScanSeekRangesAsync(string ffmpeg, string input, string map,
        IReadOnlyList<(long Start, long End)> ranges, HashSet<long> evaluable, double fps,
        CancellationToken token, Action<double?>? progress, Action<long, long>? onFrame)
    {
        // Container seeks can land on a different frame than the requested one.
        // Use original presentation timestamps to map detections to video frames.
        string stream = map.StartsWith("0:", StringComparison.Ordinal) ? map[2..] : "v:0";
        var file = new FileInfo(input);
        var originKey = (file.FullName, file.Length, file.LastWriteTimeUtc.Ticks, stream);
        if (!_packetOrigins.TryGetValue(originKey, out double firstPts))
        {
        var timing = await runner.RunAsync(Need("ffprobe.exe"), new[] {
            "-v", "error", "-select_streams", stream, "-read_intervals", "%+#32",
            "-show_entries", "packet=pts_time",
            "-of", "default=nw=1:nk=1", input
        }, cancellationToken: token);
        Ensure(timing);
        var timestamps = timing.StandardOutput.Split('\n')
            .Select(s => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double t)
                ? (double?)t : null).Where(t => t.HasValue).Select(t => t!.Value).ToArray();
        if (timestamps.Length == 0)
            throw new InvalidDataException(T("The video frame count could not be determined."));
        // The first packets may precede the first decodable picture (e.g.
        // leading B-frames). Anchor to presentation order, including them.
        firstPts = timestamps.Min();
        _packetOrigins[originKey] = firstPts;
        }
        using var limit = new SemaphoreSlim(2);
        var gate = new object();
        var completed = new long[ranges.Count];
        long total = ranges.Sum(r => r.End - r.Start + 1);
        var tasks = ranges.Select(async (range, index) =>
        {
            await limit.WaitAsync(token);
            try
            {
                var local = new ProcessRunner(runner.DebugLog) { Trace = runner.Trace };
                long length = range.End - range.Start + 1;
                void Observe(object? sender, ProcessOutputEvent output)
                {
                    var match = Regex.Match(output.Text, @"^frame=\s*(\d+)");
                    if (!match.Success || !long.TryParse(match.Groups[1].Value, out long frame)) return;
                    lock (gate)
                    {
                        completed[index] = Math.Clamp(frame, 0, length);
                        onFrame?.Invoke(completed.Sum(), total);
                    progress?.Invoke(100.0 * completed.Sum() / total);
                    }
                }
                local.OutputReceived += Observe;
                // Decode a lead-in so scdet has preceding frames even when the
                // container's seek point is imprecise.
                double seconds = Math.Max(0, (range.Start - 64) / fps);
                var args = new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-nostats",
                    "-stats_period", "0.2", "-progress", "pipe:2", "-threads", "4", "-copyts" };
                if (seconds > 0)
                    args.AddRange(["-ss", seconds.ToString("F9", CultureInfo.InvariantCulture)]);
                args.AddRange(["-i", input, "-map", map, "-an", "-sn", "-dn", "-vf",
                    "scale=320:-2,scdet=threshold=3.0,metadata=mode=print:key=lavfi.scd.time:file=-",
                    "-frames:v", (length + 128).ToString(CultureInfo.InvariantCulture),
                    "-fps_mode", "passthrough", "-f", "null", "NUL"]);
                var scan = await local.RunAsync(ffmpeg, args, cancellationToken: token);
                Ensure(scan);
                var cuts = new List<long>();
                foreach (Match match in Regex.Matches(scan.StandardOutput, @"(?m)^frame:\d+\s+pts:\S+\s+pts_time:([-\d.]+)"))
                    if (double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double pts))
                    {
                        long frame = (long)Math.Round((pts - firstPts) * fps, MidpointRounding.AwayFromZero);
                        if (frame >= range.Start && frame <= range.End && evaluable.Contains(frame))
                            cuts.Add(frame);
                    }
                lock (gate)
                {
                    completed[index] = length;
                    onFrame?.Invoke(completed.Sum(), total);
                    progress?.Invoke(100.0 * completed.Sum() / total);
                }
                return cuts;
            }
            finally { limit.Release(); }
        }).ToArray();
        return (await Task.WhenAll(tasks)).SelectMany(c => c).ToHashSet();
    }
    private async Task<T> WithFrameProgressAsync<T>(Func<Task<T>> run, long total, Action<double?>? progress, Action<long, long>? onFrame)
    {
        void Observe(object? sender, ProcessOutputEvent output)
        {
            if (Path.GetFileName(output.ExecutablePath).Equals("dovi_tool.exe", StringComparison.OrdinalIgnoreCase))
            {
                var pct = Regex.Match(output.Text, @"(?<![\d.,])(\d{1,3}(?:[.,]\d+)?)\s*%");
                if (pct.Success && double.TryParse(pct.Groups[1].Value.Replace(',', '.'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double value) && value <= 100) progress?.Invoke(value);
                return;
            }
            // Extraction reports tool percentages only. FFmpeg frame counts belong to video scanning.
        }
        runner.OutputReceived += Observe;
        try { return await run(); }
        finally { runner.OutputReceived -= Observe; }
    }

    private static void Ensure(ProcessResult result)
    {
        if (result.ExitCode != 0) throw new InvalidOperationException(
            T("External analysis failed (exit {0}). {1}", result.ExitCode, result.StandardError));
    }
}



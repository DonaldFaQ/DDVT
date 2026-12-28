using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using DDVT.Toolset.Core.Settings;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

internal static class ActiveAreaPreviewService
{
    private static readonly ConcurrentDictionary<string, Lazy<Task<BitmapSource?>>> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, double> EditorTimes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<System.Windows.Media.ImageSource, PreviewPosition> Positions = new();
    internal sealed record PreviewPosition(double Seconds);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, ToneMappingInfo> ToneMappings = new();
    private sealed record ToneMappingInfo(string Filter);
    internal static void RegisterToneMapping(BitmapSource image, string filter) => ToneMappings.Add(image, new ToneMappingInfo(filter));
    internal static string? GetToneMapping(BitmapSource image) => ToneMappings.TryGetValue(image, out var info) ? info.Filter : null;
    internal static void RegisterPreviewFrame(BitmapSource image, VideoAnalysisResult video, long frame)
    {
        if (TryFrameRate(video.FrameRate, out double fps) && !Positions.TryGetValue(image, out _))
            Positions.Add(image, new PreviewPosition((frame - 1) / fps));
    }
    internal static double? GetPreviewSeconds(System.Windows.Media.ImageSource image) =>
        Positions.TryGetValue(image, out var position) ? position.Seconds : null;
    private static readonly Lazy<BitmapSource> Fallback = new(() =>
    {
        var bitmap = new BitmapImage(new Uri("pack://application:,,,/Assets/AlpineLakeFallback.jpg"));
        bitmap.Freeze();
        return bitmap;
    });
    public static BitmapSource FallbackImage => Fallback.Value;
    public static bool AlwaysRender => bool.TryParse(
        AppSettings.LoadModule("Options")["RenderVideoPreview"]?.ToString(), out bool enabled) && enabled;

    private static string Key(string path)
    {
        if (BluRayIsoMounts.IsRememberedIso(path) && BluRayPlaylists.GetSelection(path) is { } selection)
        {
            var iso = new FileInfo(selection.Source);
            return $"{iso.FullName}|{iso.Length}|{iso.LastWriteTimeUtc.Ticks}|{selection.Playlist.Name}|{Path.GetFileName(path)}";
        }
        var file = new FileInfo(path);
        return $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";
    }
    public static Task<BitmapSource?> PrepareAsync(VideoAnalysisResult video, string path, CancellationToken token = default)
    {
        if (!BluRayIsoMounts.CanAccess(path)) return Task.FromResult<BitmapSource?>(null);
        var task = Cache.GetOrAdd(Key(path), _ => new Lazy<Task<BitmapSource?>>(
            () => Task.Run(() => ExtractActiveAreaPreviewAsync(video, path, false, CancellationToken.None)))).Value;
        return task.WaitAsync(token);
    }
    public static Task<BitmapSource?> PrepareEditorAsync(VideoAnalysisResult video, string path, CancellationToken token = default, IProgress<double>? progress = null)
    {
        if (!BluRayIsoMounts.CanAccess(path)) return Task.FromResult<BitmapSource?>(null);
        string key = Key(path) + "|editor" + (video.SelectedVideoStreamIndex is int selectedIndex ? "|stream:" + selectedIndex : "");
        var entry = Cache.GetOrAdd(key, _ => new Lazy<Task<BitmapSource?>>(
            () => Task.Run(() => ExtractActiveAreaPreviewAsync(video, path, true, CancellationToken.None, progress))));
        return AwaitEditorAsync(key, entry, token);
    }

    private static async Task<BitmapSource?> AwaitEditorAsync(string key, Lazy<Task<BitmapSource?>> entry, CancellationToken token)
    {
        try
        {
            var image = await entry.Value.WaitAsync(token);
            if (image is null) Cache.TryRemove(new KeyValuePair<string, Lazy<Task<BitmapSource?>>>(key, entry));
            return image;
        }
        catch when (entry.IsValueCreated && entry.Value.IsFaulted)
        {
            Cache.TryRemove(new KeyValuePair<string, Lazy<Task<BitmapSource?>>>(key, entry));
            throw;
        }
    }
    public static async Task<BitmapSource?> RescanEditorAsync(VideoAnalysisResult video, string path,
        IProgress<double>? progress = null, CancellationToken token = default)
    {
        if (!BluRayIsoMounts.CanAccess(path)) return null;
        string key = Key(path) + "|editor" + (video.SelectedVideoStreamIndex is int selectedIndex ? "|stream:" + selectedIndex : "");
        var image = await Task.Run(() => ExtractActiveAreaPreviewAsync(video, path, true, token, progress, rescan: true), token);
        if (image is not null)
        {
            var completed = new Lazy<Task<BitmapSource?>>(() => Task.FromResult<BitmapSource?>(image));
            _ = completed.Value;
            Cache[key] = completed;
        }
        return image;
    }
    public static BitmapSource? GetEditorCompleted(string path, int? selectedStreamIndex = null)
    {
        if (!BluRayIsoMounts.CanAccess(path) || !Cache.TryGetValue(Key(path) + "|editor" + (selectedStreamIndex is int selectedIndex ? "|stream:" + selectedIndex : ""), out var entry) || !entry.IsValueCreated) return null;
        return entry.Value.IsCompletedSuccessfully ? entry.Value.Result : null;
    }
    public static BitmapSource? GetCompleted(string path)
    {
        if (!File.Exists(path) || !Cache.TryGetValue(Key(path), out var entry) || !entry.IsValueCreated) return null;
        return entry.Value.IsCompletedSuccessfully ? entry.Value.Result : null;
    }
    private static async Task<BitmapSource?> ExtractActiveAreaPreviewAsync(VideoAnalysisResult video, string path, bool highResolution, CancellationToken token, IProgress<double>? progress = null, bool rescan = false)
    {
        var selection = BluRayPlaylists.GetSelection(path);
        // Keep the original identity across ISO remounts and changing volume paths.
        string editorKey = Key(path) + "|editor" + (video.SelectedVideoStreamIndex is int selectedIndex ? "|stream:" + selectedIndex : "");
        using var mountAccess = BluRayIsoMounts.Acquire(path);
        path = mountAccess.Path;
        var log = highResolution ? new AnalysisDebugLog(path, "MediaInfo", "L5 preview rendering") : null;
        using var activity = AnalysisActivity.Start(path, AnalysisKind.Preview);
        int completed = 0;
        using var tempOperation = TempArtifactRegistry.BeginOperation();
        string temp = Path.Combine(tempOperation.DirectoryPath, "preview.png");
        try
        {
            string? ffmpeg = new ToolLocator().Find("ffmpeg.exe");
            if (ffmpeg is null) return null;
            string map = video.SelectedVideoStreamIndex is int selectedStream ? $"0:{selectedStream}" : video.StreamLayout?.BaseLayerIndex is int index ? $"0:{index}" : "0:v:0";
            double duration = selection?.Playlist.AnalysisDuration ?? (video.DurationSeconds > 0 ? video.DurationSeconds : 15);
            if (duration <= 0) duration = 15;
            var times = Enumerable.Range(0, 10)
                .Select(i => duration * (0.03 + 0.94 * (i + Random.Shared.NextDouble()) / 10)).ToArray();

            double? previousTime = EditorTimes.TryGetValue(editorKey, out double previous) ? previous : null;
            if (rescan)
            {
                // Pick a different section before scoring, including for Blu-ray playlists.
                double gap = Math.Min(duration / 4, Math.Max(1, duration / 10));
                if (previousTime is double last)
                {
                    times = times.Where(t => Math.Abs(t - last) >= gap).ToArray();
                    if (times.Length == 0) times = new[] { (last + duration / 2) % duration };
                }
            }
            progress?.Report(0);
            bool playlist = selection is not null;
            CropSample[]? positions = null;
            if (playlist)
            {
                // The lease above already resolves the selected clip on the current mount.
                // Keep every preview read on that mount, including after a remount changes
                // the volume GUID. Reading the playlist again can return a stale path.
                var clip = selection!.Playlist.AnalysisClip;
                double start = clip.InTicks / 45000d;
                double length = Math.Max(0, clip.Duration / 45000d - 0.001);
                positions = times.Select(t => new CropSample(path, start + Math.Clamp(t, 0, length))).ToArray();
            }
            using var gate = new SemaphoreSlim(2);
            // Sequential decoding is needed for problematic VC-1 transport streams.
            // Indexed containers such as MKV must seek directly, even if the
            // displayed codec description contains a VC-1 label.
            string extension = Path.GetExtension(path);
            bool transportStream = extension.Equals(".m2ts", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".mts", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".ts", StringComparison.OrdinalIgnoreCase);
            bool sequential = !playlist && transportStream && SequentialVideoSampling.IsVc1(video.Codec);
            (double Time, double Score)[] samples;
            if (playlist)
            {
                // Avoid decoding the Blu-ray ten times just to select a preview.
                // Start inside the selected clip rather than at its opening frame.
                double playlistTime = rescan ? times[Random.Shared.Next(times.Length)] : duration * 0.1;
                samples = new[] { (Time: playlistTime, Score: 100d) };
                progress?.Report(90);
            }
            else if (sequential)
            {
                times = times.OrderBy(t => t).ToArray();
                var args = new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-threads", "4", "-i", path,
                    "-map", map, "-an", "-sn", "-dn", "-vf", SequentialVideoSampling.SelectTimes(times) +
                    ",scale=160:90,signalstats,metadata=print:key=lavfi.signalstats.YAVG:file=-",
                    "-frames:v", times.Length.ToString(CultureInfo.InvariantCulture), "-fps_mode", "passthrough", "-f", "null", "NUL" };
                var result = await new ProcessRunner().RunAsync(ffmpeg, args, cancellationToken: token);
                var scores = Regex.Matches(result.StandardOutput, @"lavfi\.signalstats\.YAVG=([\d.]+)");
                samples = times.Select((time, index) => (Time: time,
                    Score: result.ExitCode == 0 && index < scores.Count &&
                        double.TryParse(scores[index].Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double score) ? score : -1)).ToArray();
                activity.ReportProgress(90, times.Length, times.Length);
                progress?.Report(90);
            }
            else samples = await Task.WhenAll(times.Select(async time =>
            {
                await gate.WaitAsync(token);
                try
                {
                    int index = Array.IndexOf(times, time);
                    var sample = positions is null ? new CropSample(path, time) : positions[index];
                    var args = PreviewArguments(sample.Path, positions is null ? map : "0:v:0", sample.SeekSeconds, positions is not null);
                    args.AddRange(["-vf", "scale=160:90,signalstats,metadata=print:key=lavfi.signalstats.YAVG:file=-",
                        "-frames:v", "1", "-f", "null", "NUL"]);
                    var result = await new ProcessRunner().RunAsync(ffmpeg, args, cancellationToken: token);
                    lock (times)
                    {
                        double percent = ++completed * 90.0 / times.Length;
                        activity.ReportProgress(percent, completed, times.Length);
                        progress?.Report(percent);
                    }
                    var match = Regex.Match(result.StandardOutput, @"lavfi\.signalstats\.YAVG=([\d.]+)");
                    return (Time: time, Score: result.ExitCode == 0 && match.Success &&
                        double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double score) ? score : -1);
                }
                finally { gate.Release(); }
            }));
            var best = samples.OrderByDescending(s => s.Score).First();
            if (best.Score <= 17)
            {
                log?.Write("Preview sampling", "No bright sample was confirmed; trying a playlist frame directly.");
                best = (Time: times[0], Score: 0);
            }
            bool hlg = video.HdrFormat.Contains("HLG", StringComparison.OrdinalIgnoreCase) ||
                video.DetectedFormat.Contains("HLG", StringComparison.OrdinalIgnoreCase);
            bool hdr = hlg || video.HasPqSignal || video.HasDolbyVision ||
                video.HdrFormat.Contains("HDR", StringComparison.OrdinalIgnoreCase) ||
                video.DetectedFormat.Contains("HDR", StringComparison.OrdinalIgnoreCase);
            string? colorFilter = await GetColorFilterAsync(path, map, token);
            string filter = IsDolbyVisionProfile5(video)
            ? "libplacebo=apply_dolbyvision=1:colorspace=bt709:color_primaries=bt709:color_trc=bt709:range=tv:format=yuv420p,"
            : hdr
                ? colorFilter ?? ("zscale=primariesin=bt2020:transferin=" + (hlg ? "arib-std-b67" : "smpte2084") +
                  ":matrixin=bt2020nc:rangein=limited:primaries=bt2020:transfer=linear:matrix=gbr:range=full:npl=100,format=gbrpf32le,tonemap=tonemap=mobius:desat=2,zscale=primaries=bt709:transfer=bt709:matrix=bt709:range=limited,format=yuv420p,")
                : "";
            filter += highResolution ? "scale=w='min(3840,iw)':h='min(2160,ih)':force_original_aspect_ratio=decrease:force_divisible_by=2" : "scale=1280:720:force_original_aspect_ratio=decrease:force_divisible_by=2";
            var selected = playlist
                ? new CropSample(path, selection!.Playlist.AnalysisClip.InTicks / 45000d + best.Time)
                : positions is null ? new CropSample(path, best.Time) : positions[Array.IndexOf(times, best.Time)];
            var finalArgs = sequential
                ? new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-threads", "4", "-i", path, "-map", map, "-an", "-sn", "-dn" }
                : PreviewArguments(selected.Path, positions is null ? map : "0:v:0", selected.SeekSeconds, positions is not null);
            if (sequential) filter = SequentialVideoSampling.SelectTimes(new[] { best.Time }) + "," + filter;
            finalArgs.AddRange(["-filter_threads", "1", "-vf", filter, "-frames:v", "1", "-threads:v", "1", "-y", temp]);
            var renderWatch = System.Diagnostics.Stopwatch.StartNew();
            var extraction = await new ProcessRunner().RunAsync(ffmpeg, finalArgs, cancellationToken: token);
            if (extraction.ExitCode != 0 || !File.Exists(temp))
            {
                log?.Write("Preview render failed", $"Exit: {extraction.ExitCode}\n{extraction.StandardError}");
                if (IsDolbyVisionProfile5(video)) return null;
                // Some FFmpeg builds cannot tone-map every Blu-ray stream. Render a plain frame as a fallback.
                var fallback = sequential
                    ? new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-threads", "4", "-i", path, "-map", map, "-an", "-sn", "-dn" }
                    : PreviewArguments(selected.Path, positions is null ? map : "0:v:0", selected.SeekSeconds, positions is not null);
                string fallbackFilter = "scale=1280:720:force_original_aspect_ratio=decrease:force_divisible_by=2";
                if (sequential) fallbackFilter = SequentialVideoSampling.SelectTimes(new[] { best.Time }) + "," + fallbackFilter;
                fallback.AddRange(["-filter_threads", "1", "-vf", fallbackFilter, "-frames:v", "1", "-threads:v", "1", "-y", temp]);
                extraction = await new ProcessRunner().RunAsync(ffmpeg, fallback, cancellationToken: token);
                if (extraction.ExitCode != 0 || !File.Exists(temp))
                {
                    log?.Write("Preview fallback failed", $"Exit: {extraction.ExitCode}\n{extraction.StandardError}");
                    if (sequential) return null;
                    if (playlist)
                    {
                        foreach (double fraction in new[] { 0.1, 0.05, 0.25 })
                        {
                            var relative = PreviewArguments(path, "0:v:0", duration * fraction);
                            relative.AddRange(["-filter_threads", "1", "-vf",
                                "scale=1280:720:force_original_aspect_ratio=decrease:force_divisible_by=2",
                                "-frames:v", "1", "-threads:v", "1", "-y", temp]);
                            extraction = await new ProcessRunner().RunAsync(ffmpeg, relative, cancellationToken: token);
                            if (extraction.ExitCode == 0 && File.Exists(temp)) { best.Time = duration * fraction; break; }
                        }
                        if (extraction.ExitCode != 0 || !File.Exists(temp))
                        {
                            log?.Write("Preview retry failed", $"Exit: {extraction.ExitCode}\n{extraction.StandardError}");
                            return null;
                        }
                    }
                    else
                    {
                    // Retry transport streams with output seeking if input seeking failed.
                    var retry = new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-threads", "4",
                        "-i", selected.Path, "-ss", (positions is null ? best.Time : selected.SeekSeconds).ToString("F3", CultureInfo.InvariantCulture),
                        "-map", positions is null ? map : "0:v:0", "-an", "-sn", "-dn",
                        "-filter_threads", "1", "-vf", "scale=1280:720:force_original_aspect_ratio=decrease:force_divisible_by=2",
                        "-frames:v", "1", "-threads:v", "1", "-y", temp };
                    extraction = await new ProcessRunner().RunAsync(ffmpeg, retry, cancellationToken: token);
                    if (extraction.ExitCode != 0 || !File.Exists(temp))
                    {
                        log?.Write("Preview retry failed", $"Exit: {extraction.ExitCode}\n{extraction.StandardError}");
                        return null;
                    }
                    }
                }
            }
            renderWatch.Stop();
            log?.Write("Preview render finished", $"Elapsed: {renderWatch.Elapsed.TotalSeconds:F2}s");
            progress?.Report(95);
            using var stream = File.OpenRead(temp);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            if (highResolution)
            {
                EditorTimes[editorKey] = best.Time;
                Positions.Add(bitmap, new PreviewPosition(best.Time));
            }
            progress?.Report(100);
            activity.Complete();
            return bitmap;
        }
        catch (OperationCanceledException) { return null; }
        catch (IOException ex) { log?.Write("Preview error", ex.ToString()); return null; }
        catch (InvalidOperationException ex) { log?.Write("Preview error", ex.ToString()); return null; }
        catch (System.ComponentModel.Win32Exception ex) { log?.Write("Preview error", ex.ToString()); return null; }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } }
    }

    private sealed record NativeFrameKey(string Path, long Length, long Modified, long Frame,
        int? Stream, int? BaseLayer, string Format, string Profile, bool FullQuality, bool RenderProfile5InSdr);
    private static readonly object NativeFrameGate = new();
    private static readonly Dictionary<NativeFrameKey, NativeFrameWork> NativeFrames = new();
    private sealed class NativeFrameWork
    {
        internal readonly CancellationTokenSource Cancellation = new();
        internal Task<BitmapSource?> Task = null!;
        internal int Waiters;
    }

    internal static async Task<BitmapSource?> RenderFrameAsync(VideoAnalysisResult video, string source,
        long frame, bool fullQuality, CancellationToken token, bool nativeResolution = false)
    {
        // Share only identical native frames. Different frames and tone-mapping settings stay independent.
        if (!nativeResolution || !File.Exists(source) || BluRayPlaylists.GetSelection(source) is not null)
            return await RenderFrameCoreAsync(video, source, frame, fullQuality, token, nativeResolution);
        var file = new FileInfo(source);
        var key = new NativeFrameKey(file.FullName.ToUpperInvariant(), file.Length, file.LastWriteTimeUtc.Ticks,
            frame, video.SelectedVideoStreamIndex, video.StreamLayout?.BaseLayerIndex,
            video.DetectedFormat + "|" + video.HasPqSignal + "|" + video.HasHdr10Base + "|" + video.HasDolbyVision,
            video.RpuProfile + "|" + video.DolbyVisionProfile, fullQuality,
            DDVT.Toolset.Core.Settings.ProcessingSettings.RenderDolbyVisionProfile5ScreenshotsInSdr);
        NativeFrameWork work;
        lock (NativeFrameGate)
        {
            if (!NativeFrames.TryGetValue(key, out work!))
            {
                work = new NativeFrameWork();
                NativeFrames[key] = work;
                work.Task = RenderFrameCoreAsync(video, source, frame, fullQuality, work.Cancellation.Token, true);
            }
            work.Waiters++;
        }
        try { return await work.Task.WaitAsync(token); }
        finally
        {
            lock (NativeFrameGate)
            {
                work.Waiters--;
                if (NativeFrames.GetValueOrDefault(key) == work &&
                    (work.Task.IsFaulted || work.Task.IsCanceled ||
                     (work.Task.IsCompletedSuccessfully && work.Task.Result is null) ||
                     (!work.Task.IsCompleted && work.Waiters == 0)))
                {
                    NativeFrames.Remove(key);
                    if (!work.Task.IsCompleted) work.Cancellation.Cancel();
                }
                // Native frames can be large; retain at most two completed frames.
                if (NativeFrames.Count > 2)
                    foreach (var old in NativeFrames.Where(p => p.Key != key && p.Value.Task.IsCompletedSuccessfully && p.Value.Waiters == 0)
                                 .Take(NativeFrames.Count - 2).Select(p => p.Key).ToArray())
                        NativeFrames.Remove(old);
            }
        }
    }

    private static async Task<BitmapSource?> RenderFrameCoreAsync(VideoAnalysisResult video, string source,
        long frame, bool fullQuality, CancellationToken token, bool nativeResolution = false)
    {
        if (!TryFrameRate(video.FrameRate, out double fps) || frame < 1 || !BluRayIsoMounts.CanAccess(source)) return null;
        var selection = BluRayPlaylists.GetSelection(source);
        using var access = BluRayIsoMounts.Acquire(source);
        string path = access.Path;
        double seconds = (frame - 1) / fps;
        bool playlist = selection is not null;
        double seek = playlist ? selection!.Playlist.AnalysisClip.InTicks / 45000d + seconds : seconds;
        string map = playlist ? "0:v:0" : video.SelectedVideoStreamIndex is int selected ? $"0:{selected}" :
            video.StreamLayout?.BaseLayerIndex is int index ? $"0:{index}" : "0:v:0";
        string? ffmpeg = new ToolLocator().Find("ffmpeg.exe");
        if (ffmpeg is null) return null;
        using var temp = TempArtifactRegistry.BeginOperation();
        string output = Path.Combine(temp.DirectoryPath, "frame.png");
        bool hlg = video.DetectedFormat.Contains("HLG", StringComparison.OrdinalIgnoreCase);
        bool previewProfile5 = IsDolbyVisionProfile5(video) && (!nativeResolution ||
            !DDVT.Toolset.Core.Settings.ProcessingSettings.RenderDolbyVisionProfile5ScreenshotsInSdr);
        bool hdr = !previewProfile5 && (hlg || video.HasPqSignal || video.HasHdr10Base || video.HasDolbyVision);
        string? colorFilter = await GetColorFilterAsync(path, map, token);
        string filter = previewProfile5 ? "" : IsDolbyVisionProfile5(video)
            ? "libplacebo=apply_dolbyvision=1:colorspace=bt709:color_primaries=bt709:color_trc=bt709:range=tv:format=yuv420p,"
            : hdr
            ? colorFilter ?? ("zscale=primariesin=bt2020:transferin=" + (hlg ? "arib-std-b67" : "smpte2084") +
              ":matrixin=bt2020nc:rangein=limited:primaries=bt2020:transfer=linear:matrix=gbr:range=full:npl=100,format=gbrpf32le,tonemap=tonemap=mobius:desat=2,zscale=primaries=bt709:transfer=bt709:matrix=bt709:range=limited,format=yuv420p,")
            : "";
        filter += nativeResolution ? "null" : fullQuality
            ? "scale=w='min(1920,iw)':h='min(1080,ih)':force_original_aspect_ratio=decrease:force_divisible_by=2"
            : "scale=960:540:force_original_aspect_ratio=decrease:force_divisible_by=2";
        var args = PreviewArguments(path, map, seek, playlist);
        args.AddRange(["-filter_threads", "1", "-vf", filter, "-frames:v", "1", "-threads:v", "1", "-y", output]);
        var result = await new ProcessRunner().RunAsync(ffmpeg, args, cancellationToken: token);
        if (result.ExitCode != 0 || !File.Exists(output)) return null;
        token.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(output);
        var image = new BitmapImage();
        image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit();
        image.Freeze();
        Positions.Add(image, new PreviewPosition(seconds));
        if (hdr) RegisterToneMapping(image, IsDolbyVisionProfile5(video) ? "libplacebo" : "Möbius");
        return image;
    }

    private static async Task<string?> GetColorFilterAsync(string path, string map, CancellationToken token)
    {
        string? probe = new ToolLocator().Find("ffprobe.exe");
        if (probe is null) return null;
        int? index = map.StartsWith("0:", StringComparison.Ordinal) &&
            int.TryParse(map.AsSpan(2), out int parsed) ? parsed : null;
        var colors = await VideoColorParameters.ReadAsync(probe, path, index, token);
        return colors?.LinearToneMapFilter();
    }
    internal static bool IsDolbyVisionProfile5(VideoAnalysisResult video) =>
        Regex.IsMatch(video.RpuProfile ?? "", @"^5(?:\.|$)") ||
        (video.DolbyVisionProfile ?? "").StartsWith("Profile 5", StringComparison.OrdinalIgnoreCase);

    internal static bool TryFrameRate(string text, out double fps)
    {
        var rate = Regex.Match(text ?? "", @"\((\d+)/(\d+)\)");
        if (rate.Success && double.TryParse(rate.Groups[1].Value, CultureInfo.InvariantCulture, out double n) &&
            double.TryParse(rate.Groups[2].Value, CultureInfo.InvariantCulture, out double d) && d > 0)
        { fps = n / d; return fps > 0; }
        rate = Regex.Match(text ?? "", @"\d+(?:\.\d+)?");
        return double.TryParse(rate.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out fps) && fps > 0;
    }
    private static List<string> PreviewArguments(string path, string map, double time, bool absolute = false)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-v", "error" };
        if (absolute) args.AddRange(["-seek_timestamp", "1"]);
        args.AddRange(["-ss", time.ToString("F3", CultureInfo.InvariantCulture),
            "-i", path, "-map", map, "-an", "-sn", "-dn"]);
        return args;
    }

}

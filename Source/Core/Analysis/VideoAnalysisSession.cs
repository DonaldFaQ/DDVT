namespace DDVT.Toolset.Core.Analysis;

/// <summary>Shares analysis results between module views for each unchanged file.</summary>
public sealed class VideoAnalysisSession
{
    private readonly MediaFileIdentityProvider _files = new();
    private readonly Dictionary<MediaFileIdentity, VideoAnalysisResult> _videos = new();
    private sealed record AreaKey(MediaFileIdentity Source, double Duration, long? RawFrameCount, int Quality, string? PlaylistIdentity = null);
    private readonly Dictionary<AreaKey, ActiveAreaDetection> _areas = new();
    private readonly Dictionary<MediaFileIdentity, RpuAnalysis> _rpus = new();
    private readonly Dictionary<MediaFileIdentity, Task<VideoAnalysisResult>> _videoTasks = new();
    private sealed class AreaFlight
    {
        public readonly CancellationTokenSource Cancellation = new();
        public Task<ActiveAreaDetection> Task = null!;
        public int Waiters;
    }
    private readonly Dictionary<AreaKey, AreaFlight> _areaTasks = new();
    private readonly Dictionary<MediaFileIdentity, Task<RpuAnalysis>> _rpuTasks = new();
    private readonly object _gate = new();
    private long _cacheBytes;
    private long _cacheLimitBytes = (long)DDVT.Toolset.Core.Settings.ProcessingSettings.AnalysisCacheLimitMb * 1024 * 1024;

    public void SetCacheLimitMb(int limit)
    {
        lock (_gate)
        {
            _cacheLimitBytes = (long)Math.Clamp(limit, 16, 4096) * 1024 * 1024;
            TrimCacheIfFull();
        }
    }

    // Called with _gate held. In-flight tasks remain available to their callers.
    private void AccountCachedResult(object value)
    {
        _cacheBytes += AnalysisCacheSize.Estimate(value) + 128;
        TrimCacheIfFull();
    }

    private void TrimCacheIfFull()
    {
        if (_cacheBytes < _cacheLimitBytes) return;
        _videos.Clear();
        _areas.Clear();
        _rpus.Clear();
        foreach (var key in _rawTiming.Where(entry => entry.Value.IsCompleted).Select(entry => entry.Key).ToArray())
            _rawTiming.Remove(key);
        _cacheBytes = 0;
    }
    public MediaFileIdentity? Source { get; private set; }
    public VideoAnalysisResult? Result { get; private set; }

    public async Task<VideoAnalysisResult> GetAsync(VideoAnalyzer analyzer, string path,
        CancellationToken token = default, Action<string>? ffprobeStatus = null, Action<string>? analysisStatus = null)
    {
        var (source, result) = await GetDetachedAsync(analyzer, path, token, ffprobeStatus, analysisStatus);
        token.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_areas.TryGetValue(new(source, result.DurationSeconds, null, DDVT.Toolset.Core.Settings.ProcessingSettings.ActiveAreaQuality,
                BluRayPlaylists.GetSelection(path) is { } selection ? BluRayPlaylists.SelectionIdentity(selection) : null), out var area)) result = WithMeasuredArea(result, area);
            Source = source;
            Result = result;
        }
        return result;
    }

    public async Task<(MediaFileIdentity Source, VideoAnalysisResult Result)> GetDetachedAsync(VideoAnalyzer analyzer, string path,
        CancellationToken token = default, Action<string>? ffprobeStatus = null, Action<string>? analysisStatus = null)
    {
        using var access = BluRayIsoMounts.Acquire(path);
        path = access.Path;
        var source = await _files.CreateAsync(path, token);
        Task<VideoAnalysisResult> task;
        lock (_gate)
        {
            if (_videos.TryGetValue(source, out var cached))
            {
                var selected = BluRayPlaylists.ApplyPlaylist(cached, path);
                var selection = BluRayPlaylists.GetSelection(path);
                if (_areas.TryGetValue(new(source, selected.DurationSeconds, null,
                    DDVT.Toolset.Core.Settings.ProcessingSettings.ActiveAreaQuality,
                    selection is null ? null : BluRayPlaylists.SelectionIdentity(selection)), out var measuredArea))
                    selected = WithMeasuredArea(selected, measuredArea);
                return (source, selected);
            }
            if (!_videoTasks.TryGetValue(source, out task!))
                _videoTasks[source] = task = AnalyzeVideoAsync();
        }
        VideoAnalysisResult result;
        try { result = await task.WaitAsync(token); }
        finally
        {
            _ = task.ContinueWith(_ =>
            {
                lock (_gate) { if (_videoTasks.GetValueOrDefault(source) == task) _videoTasks.Remove(source); }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        lock (_gate)
        {
            if (_areas.TryGetValue(new(source, result.DurationSeconds, null, DDVT.Toolset.Core.Settings.ProcessingSettings.ActiveAreaQuality,
                BluRayPlaylists.GetSelection(path) is { } selection ? BluRayPlaylists.SelectionIdentity(selection) : null), out var area)) result = WithMeasuredArea(result, area);
        }
        return (source, BluRayPlaylists.ApplyPlaylist(result, path));

        async Task<VideoAnalysisResult> AnalyzeVideoAsync()
        {
            using var taskAccess = BluRayIsoMounts.Acquire(path);
            var value = await analyzer.AnalyzeAsync(path, CancellationToken.None, ffprobeStatus, analysisStatus, analyzeActiveArea: false);
            if (source != await _files.CreateAsync(path)) throw new IOException(T("Source changed during analysis."));
            lock (_gate)
            {
                _videos[source] = value;
                AccountCachedResult(value);
            }
            return value;
        }
    }

    public async Task<RpuAnalysis> GetRpuAsync(RpuAnalyzer analyzer, string path, CancellationToken token)
        => await GetRpuAsync(path, () => analyzer.AnalyzeAsync(path, CancellationToken.None), token);

    public async Task<RpuAnalysis> GetRpuAsync(string path, Func<Task<RpuAnalysis>> analyze, CancellationToken token)
    {
        var source = await _files.CreateAsync(path, token);
        Task<RpuAnalysis> task;
        lock (_gate)
        {
            if (_rpus.TryGetValue(source, out var cached)) return cached;
            if (!_rpuTasks.TryGetValue(source, out task!))
            {
                _rpuTasks[source] = task = AnalyzeRpuAsync();
                _ = task.ContinueWith(_ =>
                {
                    lock (_gate) { if (_rpuTasks.GetValueOrDefault(source) == task) _rpuTasks.Remove(source); }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        return await task.WaitAsync(token);

        async Task<RpuAnalysis> AnalyzeRpuAsync()
        {
            var result = await analyze();
            if (source != await _files.CreateAsync(path)) throw new IOException(T("Source changed during analysis."));
            lock (_gate) { _rpus[source] = result; AccountCachedResult(result); }
            return result;
        }
    }

    private readonly Dictionary<(MediaFileIdentity Source, string? FrameRate), Task<(string FrameCount, double DurationSeconds, string DurationText)>> _rawTiming = new();

    public async Task<(string FrameCount, double DurationSeconds, string DurationText)> GetRawTimingAsync(
        VideoAnalyzer analyzer, string path, string? frameRate, CancellationToken token,
        Action<string>? status = null, AnalysisDebugLog? debugLog = null)
    {
        var source = await _files.CreateAsync(path, token);
        var key = (source, frameRate);
        Task<(string FrameCount, double DurationSeconds, string DurationText)> task;
        lock (_gate)
        {
            if (!_rawTiming.TryGetValue(key, out task!))
            {
                _rawTiming[key] = task = CountAsync();
                _ = task.ContinueWith(completed =>
                {
                    lock (_gate)
                    {
                        if (_rawTiming.GetValueOrDefault(key) != completed) return;
                        if (completed.IsCompletedSuccessfully) AccountCachedResult(completed.Result);
                        else _rawTiming.Remove(key);
                    }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        try { return await task.WaitAsync(token); }
        catch when (task.IsFaulted || task.IsCanceled)
        {
            lock (_gate) { if (_rawTiming.GetValueOrDefault(key) == task) _rawTiming.Remove(key); }
            throw;
        }

        async Task<(string FrameCount, double DurationSeconds, string DurationText)> CountAsync()
        {
            var timing = await analyzer.AnalyzeRawStreamTimingAsync(path, frameRate, CancellationToken.None, status, debugLog);
            if (source != await _files.CreateAsync(path)) throw new IOException(T("Source changed during analysis."));
            return timing;
        }
    }
    public async Task<ActiveAreaDetection> GetActiveAreaAsync(VideoAnalyzer analyzer, string path, double duration,
        ActiveArea? rpuArea, CancellationToken token = default, Action<string>? status = null,
        AnalysisDebugLog? debugLog = null, long? rawFrameCount = null)
    {
        using var access = BluRayIsoMounts.Acquire(path);
        path = access.Path;
        var source = await _files.CreateAsync(path, token);
        var selection = BluRayPlaylists.GetSelection(path);
        string? playlistIdentity = selection is null ? null : BluRayPlaylists.SelectionIdentity(selection);
        var key = new AreaKey(source, duration, rawFrameCount, DDVT.Toolset.Core.Settings.ProcessingSettings.ActiveAreaQuality, playlistIdentity);
        AreaFlight flight;
        lock (_gate)
        {
            if (_areas.TryGetValue(key, out var cached))
            {
                var compared = CompareArea(cached, rpuArea);
                if (DDVT.Toolset.Core.Settings.ProcessingSettings.DebugLogging)
                    debugLog?.Write("Active Area cached measurements", compared.RawLog);
                return compared;
            }
            if (!_areaTasks.TryGetValue(key, out flight!))
            {
                flight = new AreaFlight();
                flight.Task = AnalyzeAreaAsync(flight.Cancellation.Token);
                _areaTasks[key] = flight;
            }
            flight.Waiters++;
        }
        ActiveAreaDetection detection;
        try { detection = await flight.Task.WaitAsync(token); }
        finally
        {
            lock (_gate)
            {
                if (--flight.Waiters == 0)
                {
                    if (_areaTasks.GetValueOrDefault(key) == flight) _areaTasks.Remove(key);
                    if (!flight.Task.IsCompleted) flight.Cancellation.Cancel();
                    _ = flight.Task.ContinueWith(_ => flight.Cancellation.Dispose(), CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
            }
        }
        return CompareArea(detection, rpuArea);

        async Task<ActiveAreaDetection> AnalyzeAreaAsync(CancellationToken cancellation)
        {
            using var taskAccess = BluRayIsoMounts.Acquire(path);
            IReadOnlyList<CropSample>? samples = selection is null ? null :
                await Task.Run(() => BluRayPlaylists.PrepareCropSamples(selection, key.Quality, cancellation), cancellation);
            var value = await analyzer.AnalyzeActiveAreaAsync(path, samples is null ? duration : selection!.Playlist.AnalysisDuration,
                null, cancellation, status, debugLog, rawFrameCount, key.Quality, samples);
            if (source != await _files.CreateAsync(path)) throw new IOException(T("Source changed during analysis."));
            lock (_gate)
            {
                _areas[key] = value;
                AccountCachedResult(value);
                if (Equals(Source, source) && Result is { } video && video.DurationSeconds == duration && rawFrameCount is null && key.Quality == DDVT.Toolset.Core.Settings.ProcessingSettings.ActiveAreaQuality)
                    Result = WithMeasuredArea(video, value);
            }
            return value;
        }
    }

    public static ActiveAreaDetection CompareArea(ActiveAreaDetection detection, ActiveArea? rpuArea)
    {
        bool differs = rpuArea is not null &&
            (Math.Abs(detection.Area.Left - rpuArea.Left) > 8 || Math.Abs(detection.Area.Top - rpuArea.Top) > 8 ||
             Math.Abs(detection.Area.Right - rpuArea.Right) > 8 || Math.Abs(detection.Area.Bottom - rpuArea.Bottom) > 8);
        return detection with { AllSamplesDifferFromRpu = differs };
    }

    // Only detector output enters the shared cache. Manual editor values remain local to the view.
    private static VideoAnalysisResult WithMeasuredArea(VideoAnalysisResult video, ActiveAreaDetection detection)
    {
        var compared = CompareArea(detection, video.RpuActiveAreaValues);
        var area = compared.Area;
        return video with
        {
            DetectedAreaValues = area,
            DetectedActiveArea = T("Top: {0} px, Bottom: {1} px, Left: {2} px, Right: {3} px", area.Top, area.Bottom, area.Left, area.Right),
            HasMultipleActiveAreas = compared.HasMultipleAreas,
            AllSamplesDifferFromRpu = compared.AllSamplesDifferFromRpu
        };
    }
    // Reset the current selection while keeping results available to other modules.
    public void Clear() { Source = null; Result = null; }
}

using System.Globalization;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

public sealed record CropSample(string Path, double SeekSeconds);

/// <summary>Detects black letterbox/pillarbox borders with FFmpeg's cropdetect filter.
/// Supports container formats and raw HEVC/H.264 elementary streams.</summary>
public sealed class FfmpegCropDetector
{
    private static readonly Regex CropLine = new(
        @"crop\s*=\s*(\d+)\s*:\s*(\d+)\s*:\s*(\d+)\s*:\s*(\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex VideoSize = new(
        @"\b(\d{2,5})x(\d{2,5})(?:\[[^\]]+\])?\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly ToolLocator _tools;
    private readonly ProcessRunner _runner;

    public FfmpegCropDetector(ToolLocator tools, ProcessRunner runner)
    {
        _tools = tools;
        _runner = runner;
    }

    public async Task<ActiveAreaDetection> DetectAsync(string mediaPath, bool rawElementaryStream,
        double durationSeconds, ActiveArea? rpuActiveArea, CancellationToken cancellationToken = default,
        Action<string>? status = null, AnalysisDebugLog? debugLog = null, long? rawFrameCount = null, int? quality = null, IReadOnlyList<CropSample>? plannedSamples = null, int? videoStreamIndex = null)
    {
        string input = Path.GetFullPath(mediaPath);
        if (!File.Exists(input)) throw new FileNotFoundException(T("Input video not found."), input);
        if (durationSeconds <= 0 || double.IsNaN(durationSeconds) || double.IsInfinity(durationSeconds))
        {
            if (rawElementaryStream && AviSynthRawTiming.IsRawHevc(input))
            {
                var indexed = await AviSynthRawTiming.TryReadAsync(input, _runner, cancellationToken);
                if (indexed is { } timing)
                {
                    durationSeconds = timing.Frames / timing.Rate;
                    debugLog?.Write("AviSynth cropdetect duration", $"{timing.Frames} frames; {durationSeconds:R} seconds");
                }
            }
            if (durationSeconds <= 0)
            {
            string ffprobe = _tools.Find("ffprobe.exe")
                ?? throw new InvalidDataException(T("No usable duration was provided by MediaInfo and ffprobe.exe is unavailable."));
            var probeArgs = new List<string> { "-v", "error" };
            if (rawElementaryStream) probeArgs.Add("-count_frames");
            if (rawElementaryStream)
            {
                string probeDemuxer = Path.GetExtension(input).ToLowerInvariant() switch
                {
                    ".hevc" or ".h265" or ".265" => "hevc",
                    ".h264" or ".264" or ".avc" => "h264",
                    _ => throw new NotSupportedException(T("Unsupported raw video extension: {0}", Path.GetExtension(input)))
                };
                probeArgs.AddRange(new[] { "-f", probeDemuxer });
            }
            probeArgs.AddRange(new[]
            {
                "-select_streams", videoStreamIndex.HasValue && plannedSamples is not { Count: > 0 } ? videoStreamIndex.Value.ToString(CultureInfo.InvariantCulture) : "v:0",
                "-show_entries",
                "format=duration:stream=duration,duration_ts,time_base,nb_frames,nb_read_frames,avg_frame_rate,r_frame_rate",
                "-of", "json", input
            });
            var probe = await _runner.RunAsync(ffprobe, probeArgs, cancellationToken: cancellationToken);
            if (probe.ExitCode != 0)
                throw new InvalidDataException(T("FFprobe could not inspect the video duration: ") + probe.StandardError.Trim());
            using var json = System.Text.Json.JsonDocument.Parse(probe.StandardOutput);
            if (json.RootElement.TryGetProperty("format", out var format) &&
                TryGetPositiveNumber(format, "duration", out var parsedDuration))
                durationSeconds = parsedDuration;
            if (durationSeconds <= 0 && json.RootElement.TryGetProperty("streams", out var streams) &&
                streams.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var stream in streams.EnumerateArray())
                {
                    if (TryGetPositiveNumber(stream, "duration", out parsedDuration))
                    {
                        durationSeconds = parsedDuration;
                        break;
                    }

                    if (TryGetPositiveNumber(stream, "duration_ts", out var durationTicks) &&
                        stream.TryGetProperty("time_base", out var timeBaseElement) &&
                        TryParsePositiveRational(timeBaseElement.ToString(), out var timeBase))
                    {
                        durationSeconds = durationTicks * timeBase;
                        if (durationSeconds > 0) break;
                    }

                    double frameCount = TryGetPositiveNumber(stream, "nb_read_frames", out var readFrames)
                        ? readFrames
                        : TryGetPositiveNumber(stream, "nb_frames", out var declaredFrames) ? declaredFrames : 0;
                    string frameRateText = stream.TryGetProperty("avg_frame_rate", out var averageRate)
                        ? averageRate.ToString()
                        : string.Empty;
                    if (!TryParsePositiveRational(frameRateText, out var frameRate) &&
                        (!stream.TryGetProperty("r_frame_rate", out var nominalRate) ||
                         !TryParsePositiveRational(nominalRate.ToString(), out frameRate)))
                        continue;
                    if (frameCount > 0)
                    {
                        durationSeconds = frameCount / frameRate;
                        if (durationSeconds > 0) break;
                    }
                }
            }
            debugLog?.Write("FFprobe cropdetect duration", $"Exit code: {probe.ExitCode}\nDuration seconds: {durationSeconds}\nSTDOUT: {probe.StandardOutput}\nSTDERR: {probe.StandardError}");
            if (durationSeconds <= 0) throw new InvalidDataException(T("Neither MediaInfo nor ffprobe could determine the duration required for the 10-point crop analysis."));
            }
        }

        string ffmpeg = _tools.Find("ffmpeg.exe")
            ?? throw new FileNotFoundException(T("Required tool '{0}' was not found in the tools folder.", "ffmpeg.exe"), _tools.ToolsRoot);
        string? demuxer = rawElementaryStream ? Path.GetExtension(input).ToLowerInvariant() switch
        {
            ".hevc" or ".h265" or ".265" => "hevc",
            ".h264" or ".264" or ".avc" => "h264",
            _ => throw new NotSupportedException(T("Unsupported raw video extension: {0}", Path.GetExtension(input)))
        } : null;

        var samples = new List<ActiveArea>();
        var validatedSamples = new List<ActiveArea>();
        var leftPairValues = new List<int>();
        var rightPairValues = new List<int>();
        var topPairValues = new List<int>();
        var bottomPairValues = new List<int>();
        var frameDebugLines = new List<string>();
        var pairLog = new List<KeyValuePair<string, string>>();
        bool imaxPairDetected = false;
        int sourceWidth = 0, sourceHeight = 0;
        ProcessResult? rawScanResult = null;
        Match[] rawCropMatches = Array.Empty<Match>();
        // Containers support independent seeks. RAW remains a single sequential scan.
        int profile = quality ?? DDVT.Toolset.Core.Settings.ProcessingSettings.ActiveAreaQuality;
        int sampleCount = rawElementaryStream ? 10 : profile switch { 0 => 10, 2 => 60, _ => 30 };
        if (plannedSamples is { Count: > 0 }) sampleCount = plannedSamples.Count;
        double[] sampleTimestamps = Enumerable.Range(0, sampleCount)
            .Select(i => durationSeconds * (0.10 + i * (0.80 / (sampleCount - 1)))).ToArray();
        if (rawElementaryStream && rawFrameCount is > 0)
        {
            string filter = "select=" + string.Join("+", Enumerable.Range(0, 10).Select(i =>
                $"eq(n\\,{Math.Clamp((long)Math.Floor(rawFrameCount.Value * (0.10 + i * (0.80 / 9.0))), 0, rawFrameCount.Value - 1)})")) +
                ",cropdetect=limit=0.0941176471:round=2:reset=1:skip=0";
            var scanArgs = new List<string> { "-hide_banner", "-loglevel", "info", "-f", demuxer!, "-i", input,
                "-map", "0:v:0", "-vf", filter, "-fps_mode", "passthrough", "-an", "-sn", "-dn", "-f", "null", "-" };
            debugLog?.Write("FFmpeg RAW cropdetect scan", $"Frame count: {rawFrameCount}\nDuration: {durationSeconds.ToString("R", CultureInfo.InvariantCulture)} s\nFilter: {filter}");
            int reportedMatches = 0;
            EventHandler<ProcessOutputEvent>? cropProgressHandler = null;
            if (status is not null)
            {
                cropProgressHandler = (_, e) =>
                {
                    if (e.Kind != ProcessOutputKind.Error || !CropLine.IsMatch(e.Text)) return;
                    int sample = Interlocked.Increment(ref reportedMatches);
                    if (sample > 10) return;
                    string position = TimeSpan.FromSeconds(sampleTimestamps[sample - 1]).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
                    status($"CROPDETECT|START|{sample}|10|{position}");
                    status($"CROPDETECT|DONE|{sample}|10|{position}");
                };
                _runner.OutputReceived += cropProgressHandler;
            }
            try
            {
                ActiveAreaConcurrency.Configure(DDVT.Toolset.Core.Settings.ProcessingSettings.ActiveAreaParallelism);
                using var slot = await ActiveAreaConcurrency.EnterAsync(cancellationToken);
                rawScanResult = await _runner.RunAsync(ffmpeg, scanArgs, cancellationToken: cancellationToken);
            }
            finally
            {
                if (cropProgressHandler is not null) _runner.OutputReceived -= cropProgressHandler;
            }
            rawCropMatches = CropLine.Matches(rawScanResult.StandardError).Cast<Match>().ToArray();
            debugLog?.Write("FFmpeg RAW cropdetect result",
                $"Exit code: {rawScanResult.ExitCode}\nElapsed: {rawScanResult.Duration}\nSelected crop results: {rawCropMatches.Length}\nSTDOUT:\n{rawScanResult.StandardOutput}\nSTDERR:\n{rawScanResult.StandardError}");
            if (rawScanResult.ExitCode != 0)
            {
                string detail = rawScanResult.StandardError.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? string.Empty;
                throw new InvalidOperationException(T("FFmpeg cropdetect failed while scanning the RAW stream (exit {0}). {1}", rawScanResult.ExitCode, detail));
            }
        }
        var sequentialResults = new Dictionary<int, ProcessResult>();
        if (!rawElementaryStream && rawScanResult is null && _tools.Find("ffprobe.exe") is string sampleProbe)
        {
            var groups = Enumerable.Range(0, sampleCount).GroupBy(i =>
                plannedSamples is { Count: > 0 } ? plannedSamples[i].Path : input, StringComparer.OrdinalIgnoreCase);
            foreach (var group in groups)
            {
                var probe = await _runner.RunAsync(sampleProbe, new[] { "-v", "error", "-select_streams", videoStreamIndex.HasValue && plannedSamples is not { Count: > 0 } ? videoStreamIndex.Value.ToString(CultureInfo.InvariantCulture) : "v:0",
                    "-show_entries", "stream=codec_name:format=start_time", "-of", "json", group.Key },
                    cancellationToken: cancellationToken);
                if (probe.ExitCode != 0) continue;
                using var info = System.Text.Json.JsonDocument.Parse(probe.StandardOutput);
                if (!info.RootElement.TryGetProperty("streams", out var streams) ||
                    streams.ValueKind != System.Text.Json.JsonValueKind.Array || streams.GetArrayLength() == 0 ||
                    !streams[0].TryGetProperty("codec_name", out var codec) ||
                    !SequentialVideoSampling.IsVc1(codec.GetString())) continue;
                double start = 0;
                if (info.RootElement.TryGetProperty("format", out var format) &&
                    format.TryGetProperty("start_time", out var startTime))
                    double.TryParse(startTime.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out start);
                var ordered = group.Select(i => (Index: i, Time: plannedSamples is { Count: > 0 }
                    ? Math.Max(0, plannedSamples[i].SeekSeconds - start) : sampleTimestamps[i]))
                    .OrderBy(x => x.Time).ToArray();
                string filter = SequentialVideoSampling.SelectTimes(ordered.Select(x => x.Time)) +
                    ",cropdetect=limit=0.0941176471:round=2:reset=1:skip=0";
                var args = new[] { "-hide_banner", "-nostdin", "-loglevel", "info", "-threads", "4", "-filter_threads", "1",
                    "-i", group.Key, "-map", videoStreamIndex.HasValue && plannedSamples is not { Count: > 0 } ? "0:" + videoStreamIndex.Value.ToString(CultureInfo.InvariantCulture) : "0:v:0", "-vf", filter, "-frames:v", ordered.Length.ToString(CultureInfo.InvariantCulture),
                    "-fps_mode", "passthrough", "-an", "-sn", "-dn", "-f", "null", "-" };
                ProcessResult scan;
                using (await ActiveAreaConcurrency.EnterAsync(cancellationToken))
                    scan = await _runner.RunAsync(ffmpeg, args, cancellationToken: cancellationToken);
                debugLog?.Write("FFmpeg VC-1 sequential cropdetect", $"Exit code: {scan.ExitCode}\nElapsed: {scan.Duration}\nSTDERR:\n{scan.StandardError}");
                var matches = CropLine.Matches(scan.StandardError).Cast<Match>().ToArray();
                if (scan.ExitCode != 0 || matches.Length < ordered.Length)
                    throw new InvalidDataException(T("FFmpeg cropdetect did not return valid crop data at any sample position."));
                var size = VideoSize.Match(scan.StandardError);
                for (int j = 0; j < ordered.Length; j++)
                {
                    sequentialResults[ordered[j].Index] = scan with { StandardError = size.Value + "\n" + matches[j].Value };
                    string position = TimeSpan.FromSeconds(sampleTimestamps[ordered[j].Index]).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
                    status?.Invoke($"CROPDETECT|DONE|{j + 1}|{sampleCount}|{position}");
                }
            }
        }
        List<string> SampleArguments(int index)
        {
            var args = new List<string> { "-hide_banner", "-loglevel", "info", "-threads", "1", "-filter_threads", "1" };
            if (demuxer is not null) args.AddRange(new[] { "-f", demuxer });
            if (plannedSamples is { Count: > 0 }) args.AddRange(new[] { "-seek_timestamp", "1" });
            args.AddRange(new[] { "-ss", (plannedSamples is { Count: > 0 } ? plannedSamples[index].SeekSeconds : sampleTimestamps[index]).ToString("0.###", CultureInfo.InvariantCulture), "-i", plannedSamples is { Count: > 0 } ? plannedSamples[index].Path : input,
                "-map", videoStreamIndex.HasValue && plannedSamples is not { Count: > 0 } ? "0:" + videoStreamIndex.Value.ToString(CultureInfo.InvariantCulture) : "0:v:0", "-frames:v", "1", "-vf", "cropdetect=limit=0.0941176471:round=2:reset=0:skip=0",
                "-an", "-sn", "-dn", "-f", "null", "-" });
            return args;
        }

        ProcessResult[]? sampleResults = null;
        if (rawScanResult is null)
        {
            ActiveAreaConcurrency.Configure(DDVT.Toolset.Core.Settings.ProcessingSettings.ActiveAreaParallelism);
            using var rawSlots = rawElementaryStream ? new SemaphoreSlim(1) : null;
            object progressGate = new();
            int completed = 0;
            async Task<ProcessResult> MeasureAsync(int index)
            {
                if (sequentialResults.TryGetValue(index, out var sequential)) return sequential;
                if (rawSlots is not null) await rawSlots.WaitAsync(cancellationToken);
                try
                {
                    using var slot = await ActiveAreaConcurrency.EnterAsync(cancellationToken);
                    string position = TimeSpan.FromSeconds(sampleTimestamps[index]).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
                    lock (progressGate) status?.Invoke($"CROPDETECT|START|{completed + 1}|{sampleCount}|{position}");
                    using var compactLog = debugLog?.CompactRepeatedProcessDetails();
                    var result = await _runner.RunAsync(ffmpeg, SampleArguments(index), cancellationToken: cancellationToken);
                    lock (progressGate)
                    {
                        completed++;
                        status?.Invoke($"CROPDETECT|DONE|{completed}|{sampleCount}|{position}");
                    }
                    return result;
                }
                finally { rawSlots?.Release(); }
            }
            sampleResults = await Task.WhenAll(Enumerable.Range(0, sampleCount).Select(MeasureAsync));
        }

        // Aggregate in timestamp order, regardless of completion order.
        for (int i = 0; i < sampleCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double timestamp = sampleTimestamps[i];
            string position = TimeSpan.FromSeconds(timestamp).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
            string log;
            Match? cropMatch;
            if (rawScanResult is not null)
            {
                log = rawScanResult.StandardError;
                cropMatch = i < rawCropMatches.Length ? rawCropMatches[i] : null;
            }
            else
            {
                var args = SampleArguments(i);
                var result = sampleResults![i];
                log = result.StandardError;
                var cropMatches = CropLine.Matches(log);
                cropMatch = cropMatches.Count > 0 ? cropMatches[^1] : null;
                if (result.ExitCode != 0)
                {
                    debugLog?.Write($"FFmpeg cropdetect sample {i + 1} error",
                        $"Timestamp: {timestamp.ToString("0.###", CultureInfo.InvariantCulture)} s ({position})\nExit code: {result.ExitCode}\nSTDERR:\n{result.StandardError}");
                    frameDebugLines.Add($"Frame {i + 1} ({position}): Error (Exit {result.ExitCode}): {log.Trim()}");
                    debugLog?.Write("FFmpeg cropdetect frames", string.Join(Environment.NewLine, frameDebugLines));
                    string detail = log.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? string.Empty;
                    throw new InvalidOperationException(T("FFmpeg cropdetect failed at sample {0} (exit {1}). {2}", i + 1, result.ExitCode, detail));
                }
            }
            if (cropMatch is null)
            {
                frameDebugLines.Add($"Frame {i + 1}: Top=N/A, Bottom=N/A, Left=N/A, Right=N/A");
                pairLog.Add(new($"{i + 1:00} ({position})", "N/A"));
                continue;
            }
            var crop = cropMatch;
            int cw = Parse(crop.Groups[1].Value), ch = Parse(crop.Groups[2].Value);
            int cx = Parse(crop.Groups[3].Value), cy = Parse(crop.Groups[4].Value);
            if (sourceWidth == 0)
            {
                foreach (Match size in VideoSize.Matches(log))
                {
                    if (int.TryParse(size.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out sourceWidth) &&
                        int.TryParse(size.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out sourceHeight)) break;
                }
            }
            if (cw > 0 && ch > 0 && cx >= 0 && cy >= 0 && sourceWidth > 0 && sourceHeight > 0 &&
                cx + cw <= sourceWidth && cy + ch <= sourceHeight)
            {
                var area = new ActiveArea(cx, cy, sourceWidth - cx - cw, sourceHeight - cy - ch);
                samples.Add(area);
                bool horizontalValid = IsValidSymmetricPair(area.Left, area.Right);
                bool verticalValid = IsValidSymmetricPair(area.Top, area.Bottom);
                static double PairDeviation(int first, int second) => Math.Max(first, second) == 0
                    ? 0 : Math.Abs(first - second) * 100.0 / Math.Max(first, second);
                string horizontal = FormattableString.Invariant(
                    $"{area.Left}/{area.Right}, {PairDeviation(area.Left, area.Right):0.##}% {(horizontalValid ? "OK" : "NO")}");
                string vertical = FormattableString.Invariant(
                    $"{area.Top}/{area.Bottom}, {PairDeviation(area.Top, area.Bottom):0.##}% {(verticalValid ? "OK" : "NO")}");
                frameDebugLines.Add($"Frame {i + 1} | Links/Rechts={horizontal} | Oben/Unten={vertical} | Toleranz=3%");
                pairLog.Add(new($"{i + 1:00} ({position})", $"L/R {horizontal} | T/B {vertical}"));
                if (horizontalValid)
                {
                    leftPairValues.Add(area.Left);
                    rightPairValues.Add(area.Right);
                    // IMAX detection is based only on a confirmed, non-zero horizontal
                    // Left/Right pair. A 0/0 pair is merely an empty measurement, and
                    // symmetric Top/Bottom bars are ordinary letterboxing.
                    if (area.Left > 0 && area.Right > 0) imaxPairDetected = true;
                }
                if (verticalValid)
                {
                    topPairValues.Add(area.Top);
                    bottomPairValues.Add(area.Bottom);
                    // Top/Bottom symmetry is recorded for ActiveArea, but never
                    // triggers the IMAX warning on its own.
                }
                frameDebugLines.Add($"Frame {i + 1}: Top={area.Top}, Bottom={area.Bottom}, Left={area.Left}, Right={area.Right}" +
                    $" | Pair validation: Horizontal={(horizontalValid ? $"OK (Left={area.Left}, Right={area.Right})" : "rejected")}, Vertical={(verticalValid ? $"OK (Top={area.Top}, Bottom={area.Bottom})" : "rejected")}");
            }
            else
            {
                frameDebugLines.Add($"Frame {i + 1}: Top=N/A, Bottom=N/A, Left=N/A, Right=N/A");
                pairLog.Add(new($"{i + 1:00} ({position})", "N/A"));
            }

        }

        if (samples.Count == 0 || sourceWidth <= 0 || sourceHeight <= 0)
        {
            string decoderDetail = rawScanResult?.StandardError
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                               line.Contains("missing", StringComparison.OrdinalIgnoreCase) ||
                               line.Contains("invalid", StringComparison.OrdinalIgnoreCase))
                .TakeLast(3).Select(line => line.Trim()).LastOrDefault() ?? string.Empty;
            throw new InvalidDataException(T("FFmpeg cropdetect did not return valid crop data at any sample position.") +
                (string.IsNullOrWhiteSpace(decoderDetail) ? string.Empty : " " + decoderDetail));
        }

        // A border value needs at least three identical observations.
        // Pair symmetry is checked again after selecting the values.
        var left = RepeatedValue(leftPairValues);
        var right = RepeatedValue(rightPairValues);
        var top = RepeatedValue(topPairValues);
        var bottom = RepeatedValue(bottomPairValues);
        bool horizontalAccepted = left.HasValue && right.HasValue && IsValidSymmetricPair(left.Value, right.Value);
        bool verticalAccepted = top.HasValue && bottom.HasValue && IsValidSymmetricPair(top.Value, bottom.Value);
        var representative = new ActiveArea(horizontalAccepted ? left!.Value : 0,
            verticalAccepted ? top!.Value : 0, horizontalAccepted ? right!.Value : 0,
            verticalAccepted ? bottom!.Value : 0);
        // Distinct symmetric pairs must each occur at least three times.
        // A 0/0 pair represents a full-frame segment and can coexist with a non-zero pair.
        static string ConfirmedPairs(List<int> first, List<int> second) =>
            string.Join(", ", first.Zip(second, (a, b) => (a, b))
                .GroupBy(pair => pair)
                .Where(group => group.Count() >= 3 && IsValidSymmetricPair(group.Key.a, group.Key.b))
                .OrderByDescending(group => group.Count())
                .Select(group => $"{group.Key.a}/{group.Key.b} ({group.Count()}x)"));
        string horizontalPairs = ConfirmedPairs(leftPairValues, rightPairValues);
        string verticalPairs = ConfirmedPairs(topPairValues, bottomPairValues);
        static int PairCount(List<int> first, List<int> second) =>
            first.Zip(second, (a, b) => (a, b)).GroupBy(pair => pair)
                .Count(group => group.Count() >= 3 && IsValidSymmetricPair(group.Key.a, group.Key.b));
        imaxPairDetected = PairCount(leftPairValues, rightPairValues) >= 2 ||
                           PairCount(topPairValues, bottomPairValues) >= 2;
        pairLog.Add(new("Confirmed L/R pairs", horizontalPairs.Length == 0 ? "N/A" : horizontalPairs));
        pairLog.Add(new("Confirmed T/B pairs", verticalPairs.Length == 0 ? "N/A" : verticalPairs));
        pairLog.Add(new("Selected L/R", horizontalAccepted
            ? $"{left!.Value} ({leftPairValues.Count(v => v == left.Value)}x) / {right!.Value} ({rightPairValues.Count(v => v == right.Value)}x)" : "N/A (<3 identical or asymmetric)"));
        pairLog.Add(new("Selected T/B", verticalAccepted
            ? $"{top!.Value} ({topPairValues.Count(v => v == top.Value)}x) / {bottom!.Value} ({bottomPairValues.Count(v => v == bottom.Value)}x)" : "N/A (<3 identical or asymmetric)"));
        debugLog?.WriteFields("Letterbox pair check (3%, minimum 3 identical)", pairLog);
        if (!horizontalAccepted || !verticalAccepted)
            throw new InvalidDataException(T("Letterbox analysis could not confirm both border pairs with three identical measurements."));
        // Multiple confirmed opposing pairs on either axis trigger the IMAX warning.
        // Only a non-zero horizontal Left/Right pair indicates IMAX-style side borders;
        // zero/zero pairs and symmetric Top/Bottom letterbox bars do not.
        bool allDifferFromRpu = rpuActiveArea is not null && !Close(representative, rpuActiveArea, 8);
        frameDebugLines.Add($"Ergebnis: Top={representative.Top}, Bottom={representative.Bottom}, Left={representative.Left}, Right={representative.Right}");
        frameDebugLines.Add($"IMAX-Paar erkannt: {imaxPairDetected}; alle Samples weichen von RPU ab: {allDifferFromRpu}");
        debugLog?.Write("FFmpeg cropdetect frames", string.Join(Environment.NewLine, frameDebugLines));
        status?.Invoke($"CROPDETECT|COMPLETE|{sampleCount}|{sampleCount}");
        return new ActiveAreaDetection(representative, string.Join(Environment.NewLine, frameDebugLines), 0, imaxPairDetected, allDifferFromRpu);
    }

    private static bool IsValidSymmetricPair(int first, int second)
    {
        if (first < 0 || second < 0) return false;
        if (first == 0 && second == 0) return true;
        if (first == 0 || second == 0) return false;
        int larger = Math.Max(first, second);
        return Math.Abs(first - second) <= larger * 0.03;
    }

    private static bool TryGetPositiveNumber(System.Text.Json.JsonElement element, string property, out double value)
    {
        value = 0;
        return element.TryGetProperty(property, out var propertyValue) &&
            double.TryParse(propertyValue.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            value > 0 && double.IsFinite(value);
    }

    private static bool TryParsePositiveRational(string text, out double value)
    {
        value = 0;
        string[] parts = text.Split('/');
        if (parts.Length == 2)
        {
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double numerator) ||
                !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double denominator) ||
                numerator <= 0 || denominator <= 0)
                return false;
            value = numerator / denominator;
        }
        else if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        return value > 0 && double.IsFinite(value);
    }

    private static int? RepeatedValue(IEnumerable<int> values)
    {
        return values.GroupBy(value => value)
            .Where(group => group.Count() >= 3)
            .OrderByDescending(group => group.Key > 0)
            .ThenByDescending(group => group.Count())
            .ThenBy(group => group.Key)
            .Select(group => (int?)group.Key)
            .FirstOrDefault();
    }
    private static bool Close(ActiveArea a, ActiveArea b, int tolerance) =>
        Math.Abs(a.Left - b.Left) <= tolerance && Math.Abs(a.Top - b.Top) <= tolerance &&
        Math.Abs(a.Right - b.Right) <= tolerance && Math.Abs(a.Bottom - b.Bottom) <= tolerance;

    private static int Parse(string value) => int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
}

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using DDVT.Toolset.Core.Processes;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>FFprobe-based bitrate plot generation without Python or Matplotlib.</summary>
internal static class VideoBitratePlot
{
    private const int Width = 3000;
    private const int Height = 1200;
    private const double Left = 180;
    private const double Right = 2880;
    private const double Top = 220;
    private const double Bottom = 1080;

    private sealed record Frame(double Time, int Size, long Index);
    private sealed record FrameReadResult(List<Frame> Frames, long FramesSeen);

    public static async Task CreateAsync(string ffprobe, string input, string output, Action<string>? progress,
        CancellationToken token, AnalysisDebugLog? debugLog = null)
    {
        string? rawDemuxer = GetRawDemuxer(input);
        double durationSeconds = 0;
        FrameReadResult readResult;
        if (rawDemuxer is not null)
        {
            double frameRate = await ReadRawFrameRateAsync(ffprobe, input, rawDemuxer, token, debugLog);
            readResult = await ReadFramesAsync(ffprobe, input, 0, progress, token, debugLog, rawDemuxer, frameRate);
            if (readResult.FramesSeen <= 0)
                throw new InvalidDataException("FFprobe did not return any RAW video frames for the bitrate plot.");
            durationSeconds = readResult.FramesSeen / frameRate;
            debugLog?.Write("RAW bitrate plot timing",
                $"Frames read: {readResult.FramesSeen}\nFrame rate: {frameRate.ToString("0.########", CultureInfo.InvariantCulture)} FPS\nCalculated duration: {durationSeconds.ToString("0.###", CultureInfo.InvariantCulture)} s");
        }
        else
        {
            string durationText = (await RunSmallAsync(ffprobe,
                new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=duration:format=duration", "-of", "default=noprint_wrappers=1:nokey=1", input }, token, debugLog)).Trim();
            string? usableDuration = durationText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim()).FirstOrDefault(line => double.TryParse(line, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value > 0);
            if (usableDuration is null || !double.TryParse(usableDuration, NumberStyles.Float, CultureInfo.InvariantCulture, out durationSeconds))
                throw new InvalidDataException("FFprobe could not determine the video duration required for the bitrate plot.");
            readResult = await ReadFramesAsync(ffprobe, input, (int)Math.Ceiling(durationSeconds), progress, token, debugLog);
        }
        int duration = (int)Math.Ceiling(durationSeconds);
        if (duration < 1) throw new InvalidDataException("The video is too short to create a bitrate plot.");
        if (readResult.Frames.Count == 0) throw new InvalidDataException("FFprobe did not return any video frames for the bitrate plot.");
        var bitrates = CalculateBitrates(readResult.Frames, duration);
        var boundaries = FrameBoundaries(readResult.Frames, bitrates.Count, readResult.FramesSeen);
        int peakBucket = bitrates.IndexOf(bitrates.Max());
        long peakFrameIndex = boundaries[peakBucket];
        var peakSourceFrame = readResult.Frames.FirstOrDefault(frame => frame.Index >= peakFrameIndex);
        double peakTimeSeconds = peakSourceFrame is null ? 0 :
            Math.Max(0, peakSourceFrame.Time - readResult.Frames[0].Time);
        Render(bitrates, output, Path.GetFileName(input), readResult.FramesSeen, boundaries, durationSeconds, peakTimeSeconds);
    }

    internal static async Task CreatePlaylistAsync(string ffprobe, BluRayPlotTimeline timeline, string output,
        string title, Action<string>? progress, CancellationToken token, AnalysisDebugLog? debugLog)
    {
        var frames = new List<Frame>();
        double offset = 0;
        long index = 0;
        foreach (var part in timeline.Parts)
        {
            var read = await ReadFramesAsync(ffprobe, part.Path, 0, progress, token, debugLog,
                streamSpecifier: part.StreamIndex.ToString(CultureInfo.InvariantCulture));
            if (read.FramesSeen != part.FrameCount || read.Frames.Count != part.FrameCount)
                throw new InvalidDataException(T("The Blu-ray playlist metadata could not be aligned with the video frames."));
            double firstTime = read.Frames[part.First].Time;
            foreach (var frame in read.Frames.Skip(part.First).Take(part.End - part.First))
                frames.Add(new Frame(offset + frame.Time - firstTime, frame.Size, index++));
            offset += part.Duration;
        }
        if (frames.Count == 0 || offset <= 0) throw new InvalidDataException(T("The video is too short to create a bitrate plot."));
        var rates = CalculateBitrates(frames, checked((int)Math.Ceiling(offset)));
        var boundaries = FrameBoundaries(frames, rates.Count, index);
        int peak = rates.IndexOf(rates.Max());
        var peakFrame = frames.FirstOrDefault(f => f.Index >= boundaries[peak]);
        Render(rates, output, title, index, boundaries, offset, peakFrame?.Time ?? 0);
    }

    private static string? GetRawDemuxer(string input) => Path.GetExtension(input).ToLowerInvariant() switch
    {
        ".hevc" or ".h265" or ".265" => "hevc",
        ".h264" or ".264" or ".avc" => "h264",
        _ => null
    };

    private static async Task<double> ReadRawFrameRateAsync(string ffprobe, string input, string demuxer,
        CancellationToken token, AnalysisDebugLog? debugLog)
    {
        string jsonText = await RunSmallAsync(ffprobe,
            new[] { "-v", "error", "-f", demuxer, "-select_streams", "v:0", "-show_entries",
                "stream=avg_frame_rate,r_frame_rate", "-of", "json", input }, token, debugLog);
        using var document = JsonDocument.Parse(jsonText);
        if (document.RootElement.TryGetProperty("streams", out var streams) &&
            streams.ValueKind == JsonValueKind.Array && streams.GetArrayLength() > 0)
        {
            var stream = streams[0];
            foreach (string key in new[] { "avg_frame_rate", "r_frame_rate" })
            {
                if (!stream.TryGetProperty(key, out var value) ||
                    !TryParseRate(value.ToString(), out double rate)) continue;
                debugLog?.Write("RAW bitrate plot frame rate", $"Source: {key}\nFrame rate: {rate.ToString("0.########", CultureInfo.InvariantCulture)} FPS");
                return rate;
            }
        }
        throw new InvalidDataException("FFprobe could not determine a usable frame rate for the RAW bitrate plot.");
    }

    private static bool TryParseRate(string value, out double rate)
    {
        rate = 0;
        string[] parts = value.Split('/', 2);
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double numerator)) return false;
        double denominator = 1;
        if (parts.Length == 2 && !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out denominator)) return false;
        if (denominator == 0) return false;
        rate = numerator / denominator;
        return rate > 0 && double.IsFinite(rate);
    }

    private static async Task<string> RunSmallAsync(string executable, IEnumerable<string> args, CancellationToken token, AnalysisDebugLog? debugLog)
    {
        var start = CreateStartInfo(executable, args);
        debugLog?.Write("Process started", FormatCommand(executable, args));
        ToolConsoleLog.Command(executable, args);
        var watch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new InvalidOperationException("Could not start FFprobe.");
        ProcessLifetimeRegistry.Register(process);
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { } });
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(token);
        string result = await stdout;
        string error = await stderr;
        ToolConsoleLog.Write("ffprobe", "ERR", error);
        ToolConsoleLog.Write("ffprobe", "EXIT", process.ExitCode.ToString());
        watch.Stop();
        debugLog?.Write("FFprobe duration result", $"Exit code: {process.ExitCode}\nElapsed: {watch.Elapsed}\nSTDOUT:\n{result}\nSTDERR:\n{error}");
        if (process.ExitCode != 0) throw new InvalidOperationException("ffprobe failed: " + error.Trim());
        return result;
    }

    private static async Task<FrameReadResult> ReadFramesAsync(string executable, string input, int duration, Action<string>? progress,
        CancellationToken token, AnalysisDebugLog? debugLog, string? rawDemuxer = null, double rawFrameRate = 0, string streamSpecifier = "V")
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "panic" };
        if (rawDemuxer is not null) args.AddRange(new[] { "-f", rawDemuxer });
        args.AddRange(new[] { "-select_streams", streamSpecifier, "-threads", Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture), "-print_format", "xml", "-show_entries", "frame=pict_type,pkt_pts_time,best_effort_timestamp_time,pkt_size", input });
        debugLog?.Write("Process started", FormatCommand(executable, args));
        ToolConsoleLog.Command(executable, args);
        var watch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = CreateStartInfo(executable, args) };
        if (!process.Start()) throw new InvalidOperationException("Could not start FFprobe.");
        ProcessLifetimeRegistry.Register(process);
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { } });
        var stderr = process.StandardError.ReadToEndAsync();
        var frames = new List<Frame>();
        long framesSeen = 0;
        var settings = new XmlReaderSettings { Async = true, IgnoreComments = true, IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Ignore };
        using (var reader = XmlReader.Create(process.StandardOutput, settings))
        {
            double lastPercent = -1;
            while (await reader.ReadAsync())
            {
                token.ThrowIfCancellationRequested();
                if (reader.NodeType != XmlNodeType.Element || reader.Name != "frame") continue;
                long frameIndex = framesSeen++;
                string? timeText = reader.GetAttribute("best_effort_timestamp_time") ?? reader.GetAttribute("pkt_pts_time");
                string? sizeText = reader.GetAttribute("pkt_size");
                bool hasTimestamp = double.TryParse(timeText, NumberStyles.Float, CultureInfo.InvariantCulture, out double time);
                if (!hasTimestamp && rawDemuxer is not null && rawFrameRate > 0)
                    time = frameIndex / rawFrameRate;
                if (!int.TryParse(sizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int size)) continue;
                frames.Add(new Frame(time, size, frameIndex));
                if (duration > 0)
                {
                    double percent = Math.Round(time / duration * 100.0, 1);
                    if (percent > lastPercent)
                    {
                        progress?.Invoke($"Progress: {percent,5:0.0}%");
                        lastPercent = percent;
                    }
                }
            }
        }
        await process.WaitForExitAsync(token);
        string error = await stderr;
        ToolConsoleLog.Write("ffprobe", "ERR", error);
        ToolConsoleLog.Write("ffprobe", "EXIT", process.ExitCode.ToString());
        watch.Stop();
        debugLog?.Write("FFprobe frame data result", $"Exit code: {process.ExitCode}\nElapsed: {watch.Elapsed}\nFrames read: {framesSeen}\nFrames with packet sizes: {frames.Count}\nSTDERR:\n{error}");
        if (process.ExitCode != 0) throw new InvalidOperationException("FFprobe failed while reading frame data: " + error.Trim());
        progress?.Invoke("Progress: 100.0%");
        return new FrameReadResult(frames, framesSeen);
    }

    private static string FormatCommand(string executable, IEnumerable<string> args) =>
        "\"" + executable + "\" " + string.Join(" ", args.Select(arg => "\"" + arg.Replace("\"", "\\\"", StringComparison.Ordinal) + "\""));

    private static ProcessStartInfo CreateStartInfo(string executable, IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        return start;
    }

    private static List<int> CalculateBitrates(List<Frame> frames, int duration)
    {
        double offset = Math.Floor(frames[0].Time);
        var seconds = new long[duration + 1];
        foreach (Frame frame in frames)
        {
            int second = (int)Math.Floor(frame.Time - offset);
            if (second >= 0 && second < seconds.Length) seconds[second] += frame.Size;
        }
        return seconds.Select(bytes => (int)(bytes * 8 / 1000)).ToList();
    }

    private static long[] FrameBoundaries(IReadOnlyList<Frame> frames, int buckets, long totalFrames)
    {
        var boundaries = Enumerable.Repeat(totalFrames, buckets + 1).ToArray();
        double offset = Math.Floor(frames[0].Time);
        foreach (var frame in frames)
        {
            int bucket = (int)Math.Clamp(Math.Floor(frame.Time - offset), 0, buckets - 1);
            boundaries[bucket] = Math.Min(boundaries[bucket], frame.Index);
        }
        for (int i = buckets - 1; i >= 0; i--)
            boundaries[i] = Math.Min(boundaries[i], boundaries[i + 1]);
        boundaries[0] = 0;
        return boundaries;
    }
    private static void Render(IReadOnlyList<int> values, string output, string sourceName, long totalFrames, long[] boundaries, double durationSeconds, double peakTimeSeconds)
    {
        if ((Core.Settings.AppSettings.LoadModule("Options")["PlotDesign"]?.ToString() ?? "DDVT") != "DDVT")
        {
            RenderStandard(values, output, sourceName);
            return;
        }
        double peak = values.Max();
        double mean = values.Average();

        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(ColorThemes.PlotBrush("PlotPaper"), null, new Rect(0, 0, Width, Height));
            bool ddvtStyle = (Core.Settings.AppSettings.LoadModule("Options")["PlotDesign"]?.ToString() ?? "DDVT") == "DDVT";
            if (ddvtStyle)
            {
                long seconds = Math.Max(0, (long)Math.Round(durationSeconds));
                string timeLabel = seconds >= 3600
                    ? $"{seconds / 3600}h {(seconds % 3600) / 60}min"
                    : $"{seconds / 60}min {seconds % 60}sec";
                DrawText(dc, $"Frames={totalFrames}, Time={timeLabel}", new Point(Left, 30), 20, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Left, FontWeights.Normal, 550);
            }
            DrawText(dc, sourceName, new Point(Width / 2.0, 26), 30, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Center, FontWeights.Bold, ddvtStyle ? 1100 : 1500);
            DrawText(dc, PlotText.Format("(Video Bitrate Plot)"), new Point(Width / 2.0, 65), 25, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Center);
            var axis = new Pen(ColorThemes.PlotBrush("PlotInk"), 2);
            var grid = new Pen(ColorThemes.PlotBrush("PlotBitrateGrid"), 1);
            const double step = 20000;
            double ceiling = Math.Max(step, Math.Ceiling(peak / step) * step);
            int gridCount = Math.Max(1, (int)Math.Round(ceiling / step));
            
            for (int tick = 0; tick <= gridCount; tick++)
            {
                double value = ceiling * tick / gridCount;
                double py = MapY(value, ceiling);
                dc.DrawLine(grid, new Point(Left, py), new Point(Right, py));
                DrawText(dc, value.ToString("N0", CultureInfo.InvariantCulture), new Point(Left - 18, py - 12), 21, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Right);
            }
            long frameCount = Math.Max(1, totalFrames);
            double frameStep = Math.Pow(10, Math.Max(0, Math.Floor(Math.Log10(frameCount / 4.0))));
            foreach (double multiplier in new[] { 1.0, 2.0, 5.0, 10.0 })
            {
                if (Math.Ceiling(frameCount / (frameStep * multiplier)) <= 8)
                { frameStep *= multiplier; break; }
            }
            double frameCeiling = Math.Ceiling(frameCount / frameStep) * frameStep;
            double PlotFrame(double value) => MapX(value, frameCeiling);
            double PlotBucket(double bucket)
            {
                int i = Math.Clamp((int)Math.Floor(bucket), 0, values.Count - 1);
                double fraction = Math.Clamp(bucket - i, 0, 1);
                return PlotFrame(boundaries[i] + fraction * (boundaries[i + 1] - boundaries[i]));
            }
            for (double frame = 0; frame <= frameCeiling; frame += frameStep)
            {
                double px = PlotFrame(frame);
                dc.DrawLine(grid, new Point(px, Top), new Point(px, Bottom));
                dc.DrawLine(axis, new Point(px, Bottom), new Point(px, Bottom + 8));
                DrawText(dc, frame.ToString("0", CultureInfo.InvariantCulture), new Point(px, Bottom + 12), 20, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Center);
            }
            dc.DrawLine(axis, new Point(Left, Top), new Point(Left, Bottom));
            dc.DrawLine(axis, new Point(Left, Bottom), new Point(Right, Bottom));
            // Draw each per-second measurement as a horizontal step, like the
            // original dovi_tool chart, rather than connecting isolated samples.
            // Connect the per-second samples directly to give peaks pointed tops.
            double SampleX(int index) => PlotBucket(index + 0.5);
            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(SampleX(0), Bottom), true, true);
                for (int i = 0; i < values.Count; i++)
                    g.LineTo(new Point(SampleX(i), MapY(values[i], ceiling)), true, false);
                g.LineTo(new Point(SampleX(values.Count - 1), Bottom), true, false);
            }
            area.Freeze();
            dc.DrawGeometry(ColorThemes.PlotBrush("PlotBitrateFill"), null, area);
            var outline = new StreamGeometry();
            using (var g = outline.Open())
            {
                g.BeginFigure(new Point(SampleX(0), MapY(values[0], ceiling)), false, false);
                for (int i = 1; i < values.Count; i++)
                    g.LineTo(new Point(SampleX(i), MapY(values[i], ceiling)), true, false);
            }
            outline.Freeze();
            dc.DrawGeometry(null, new Pen(ColorThemes.PlotBrush("PlotBitrateLine"), 2), outline);
            int peakIndex = values.ToList().IndexOf((int)peak);
            long peakFrame = boundaries[Math.Clamp(peakIndex, 0, values.Count - 1)];
            long roundedSeconds = Math.Max(0, (long)Math.Floor(peakTimeSeconds));
            string statisticsTime = roundedSeconds >= 3600
                ? $"{roundedSeconds / 3600}h {(roundedSeconds % 3600) / 60}min {roundedSeconds % 60}sec"
                : $"{roundedSeconds / 60}min {roundedSeconds % 60}sec";
            string maxLine = FormattableString.Invariant($"Max: {peak:N0} kbit/s · Frame {peakFrame} / {statisticsTime}");
            int[] thresholds = [100000, 80000, 60000, 40000, 20000];
            double measuredSeconds = Math.Max(0, durationSeconds);
            string[] lines = thresholds.Select(threshold =>
            {
                double above = 0;
                for (int i = 0; i < values.Count; i++)
                    if (values[i] > threshold) above += Math.Clamp(measuredSeconds - i, 0, 1);
                double percent = measuredSeconds > 0 ? 100 * above / measuredSeconds : 0;
                return FormattableString.Invariant($"Above {threshold:N0} kbit/s: {percent:F2} %");
            }).ToArray();
            double blockWidth = Math.Max(CreateText(maxLine, 20, ColorThemes.PlotBrush("PlotInk"), weight: FontWeights.Bold).Width,
                lines.Max(line => CreateText(line, 20, ColorThemes.PlotBrush("PlotInk")).Width));
            double statisticsLeft = Right - blockWidth;
            DrawText(dc, maxLine, new Point(statisticsLeft, 30), 20, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Left, FontWeights.Bold);
            for (int i = 0; i < lines.Length; i++)
                DrawText(dc, lines[i], new Point(statisticsLeft, 54 + i * 24), 20, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Left);
            double peakY = MapY(peak, ceiling);
            double meanY = MapY(mean, ceiling);
            var peakBrush = ColorThemes.PlotBrush("PlotInk");
            var meanBrush = ColorThemes.PlotBrush("PlotMean");
            dc.DrawLine(new Pen(peakBrush, 3), new Point(Left, peakY), new Point(Right, peakY));
            dc.DrawLine(new Pen(meanBrush, 3), new Point(Left, meanY), new Point(Right, meanY));
            DrawText(dc, PlotText.Format("Peak: {0} kbit/s", peak.ToString("N0", CultureInfo.InvariantCulture)), new Point(Left, 155), 24, peakBrush, TextAlignment.Left, FontWeights.Bold);
            DrawText(dc, PlotText.Format("Average: {0} kbit/s", mean.ToString("N0", CultureInfo.InvariantCulture)), new Point(Left, 185), 24, meanBrush, TextAlignment.Left, FontWeights.Bold);
        }
        // DrawingVisual coordinates are WPF device-independent pixels. Render at
        // 96 DPI so the exported image remains exactly 3000 x 1200 pixels.
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(output);
        encoder.Save(stream);
    }

    private static void RenderStandard(IReadOnlyList<int> values, string output, string sourceName)
    {
        const double Right = 2720;
        double MapX(double second, double duration) => Left + (duration <= 0 ? 0 : second / duration * (Right - Left));
        double peak = values.Max();
        double mean = values.Average();

        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(ColorThemes.PlotBrush("PlotPaper"), null, new Rect(0, 0, Width, Height));
            DrawText(dc, sourceName, new Point(Width / 2.0, 26), 30, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Center, FontWeights.Bold);
            DrawText(dc, PlotText.Format("(Video Bitrate Plot)"), new Point(Width / 2.0, 65), 25, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Center);
            var axis = new Pen(ColorThemes.PlotBrush("PlotInk"), 2);
            var grid = new Pen(ColorThemes.PlotBrush("PlotBitrateGrid"), 1);
            const double step = 20000;
            double ceiling = Math.Max(step, Math.Ceiling(peak / step) * step);
            int gridCount = (int)Math.Round(ceiling / step);
            for (int tick = 0; tick <= gridCount; tick++)
            {
                double value = ceiling * tick / gridCount;
                double py = MapY(value, ceiling);
                dc.DrawLine(grid, new Point(Left, py), new Point(Right, py));
                DrawText(dc, value.ToString("N0", CultureInfo.InvariantCulture), new Point(Left - 18, py - 12), 21, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Right);
            }
            int duration = values.Count - 1;
            int tickCount = 10;
            for (int tick = 0; tick <= tickCount; tick++)
            {
                int second = (int)Math.Round(duration * tick / (double)tickCount);
                double px = MapX(second, duration);
                dc.DrawLine(grid, new Point(px, Top), new Point(px, Bottom));
                dc.DrawLine(axis, new Point(px, Bottom), new Point(px, Bottom + 8));
                DrawText(dc, TimeSpan.FromSeconds(second).ToString(duration >= 3600 ? "hh\\:mm\\:ss" : "mm\\:ss"), new Point(px, Bottom + 12), 20, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Center);
            }
            dc.DrawLine(axis, new Point(Left, Top), new Point(Left, Bottom));
            dc.DrawLine(axis, new Point(Left, Bottom), new Point(Right, Bottom));
            // Draw each per-second measurement as a horizontal step, like the
            // original dovi_tool chart, rather than connecting isolated samples.
            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(Left, Bottom), true, true);
                g.LineTo(new Point(Left, MapY(values[0], ceiling)), true, false);
                for (int i = 0; i < values.Count; i++)
                {
                    double xRight = MapX(i + 1, duration + 1);
                    double y = MapY(values[i], ceiling);
                    g.LineTo(new Point(xRight, y), true, false);
                    if (i + 1 < values.Count) g.LineTo(new Point(xRight, MapY(values[i + 1], ceiling)), true, false);
                }
                g.LineTo(new Point(Right, Bottom), true, false);
            }
            area.Freeze();
            dc.DrawGeometry(ColorThemes.PlotBrush("PlotBitrateFill"), null, area);
            var outline = new StreamGeometry();
            using (var g = outline.Open())
            {
                g.BeginFigure(new Point(Left, MapY(values[0], ceiling)), false, false);
                for (int i = 0; i < values.Count; i++)
                {
                    double xRight = MapX(i + 1, duration + 1);
                    double y = MapY(values[i], ceiling);
                    g.LineTo(new Point(xRight, y), true, false);
                    if (i + 1 < values.Count) g.LineTo(new Point(xRight, MapY(values[i + 1], ceiling)), true, false);
                }
            }
            outline.Freeze();
            dc.DrawGeometry(null, new Pen(ColorThemes.PlotBrush("PlotBitrateLine"), 2), outline);
            double peakY = MapY(peak, ceiling);
            double meanY = MapY(mean, ceiling);
            var peakBrush = ColorThemes.PlotBrush("PlotInk");
            var meanBrush = ColorThemes.PlotBrush("PlotMean");
            dc.DrawLine(new Pen(peakBrush, 3), new Point(Left, peakY), new Point(Right, peakY));
            dc.DrawLine(new Pen(meanBrush, 3), new Point(Left, meanY), new Point(Right, meanY));
            const double headerRightEdge = Width - 120;
            DrawText(dc, PlotText.Format("Peak: {0} kbit/s", peak.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)), new Point(headerRightEdge, 30), 24, peakBrush, TextAlignment.Right, FontWeights.Bold);
            DrawText(dc, PlotText.Format("Average: {0} kbit/s", mean.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)), new Point(headerRightEdge, 66), 24, meanBrush, TextAlignment.Right, FontWeights.Bold);
            DrawRotatedText(dc, PlotText.Format("Bitrate (kbit/s)"), new Point(24, (Top + Bottom) / 2), 22);
            DrawText(dc, PlotText.Format("Time"), new Point((Left + Right) / 2, Bottom + 64), 22, ColorThemes.PlotBrush("PlotInk"), TextAlignment.Center);
        }
        // DrawingVisual coordinates are WPF device-independent pixels. Render at
        // 96 DPI so the exported image remains exactly 3000 x 1200 pixels.
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(output);
        encoder.Save(stream);
    }


    private static double MapX(double second, double duration) => Left + (duration <= 0 ? 0 : second / duration * (Right - Left));
    private static double MapY(double value, double maxY) => Bottom - value / maxY * (Bottom - Top);


    private static void DrawRotatedText(DrawingContext dc, string text, Point center, double size)
    {
        var formatted = CreateText(text, size, ColorThemes.PlotBrush("PlotInk"));
        dc.PushTransform(new RotateTransform(-90, center.X, center.Y));
        dc.DrawText(formatted, new Point(center.X - formatted.Width / 2, center.Y - formatted.Height / 2));
        dc.Pop();
    }

    private static void DrawText(DrawingContext dc, string text, Point anchor, double size, Brush brush,
        TextAlignment alignment, FontWeight? weight = null, double? maxWidth = null)
    {
        // Position the glyph run ourselves. Setting TextAlignment on FormattedText
        // and also shifting its origin applies alignment twice and clips tick labels.
        var formatted = CreateText(text, size, brush, TextAlignment.Left, weight ?? FontWeights.Normal);
        if (maxWidth is double limit) { formatted.MaxTextWidth = limit; formatted.Trimming = TextTrimming.CharacterEllipsis; }
        double x = alignment switch
        {
            TextAlignment.Center => anchor.X - formatted.Width / 2,
            TextAlignment.Right => anchor.X - formatted.Width,
            _ => anchor.X
        };
        dc.DrawText(formatted, new Point(x, anchor.Y));
    }

    private static FormattedText CreateText(string text, double size, Brush brush,
        TextAlignment alignment = TextAlignment.Left, FontWeight? weight = null) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Arial"), FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, brush, 1.0)
        { TextAlignment = alignment };
}

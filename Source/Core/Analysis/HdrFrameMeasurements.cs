using System.Buffers;
using System.Runtime.InteropServices;
using System.Text.Json;
using DDVT.Toolset.Core.Processes;

namespace DDVT.Toolset.Core.Analysis;

internal readonly record struct HdrFrame(double Peak, double Average, double Minimum)
{
    internal double LegacyAverage { get; init; }
}
internal enum HdrAnalysisBackend { Ffmpeg, AnalyzerCpu, AnalyzerCuda, CmAnalyze, Mixed }
internal sealed record HdrFrameMeasurements(IReadOnlyList<HdrFrame> Frames)
{
    internal HdrAnalysisBackend Backend { get; init; } = HdrAnalysisBackend.Ffmpeg;
    internal bool UsedFallback { get; init; }
    internal string BackendLabel => Backend switch
    {
        HdrAnalysisBackend.AnalyzerCuda => "HDR Analyzer (CUDA: On)",
        HdrAnalysisBackend.AnalyzerCpu => "HDR Analyzer (CUDA: Off)",
        HdrAnalysisBackend.CmAnalyze => "Dolby CM Analyze (HDR10 BDA)",
        HdrAnalysisBackend.Mixed => "Mixed (HDR Analyzer / FFmpeg or CPU / CUDA)",
        _ => "FFmpeg"
    };
    private static readonly float[] PqToNits = BuildPqTable();

    internal static string LinearFilter(int matrixId, int primariesId, string range, int? width = null, int? height = null)
    {
        string resize = width is int w && height is int h ? FormattableString.Invariant($"w={w}:h={h}:filter=point:") : "";
        return FormattableString.Invariant(
            $"zscale={resize}matrixin={matrixId}:transferin=16:primariesin={primariesId}:rangein={range}:matrix=0:transfer=8:primaries={primariesId}:range=full:npl=10000:agamma=0,format=gbrpf32le");
    }

    private static float[] BuildPqTable()
    {
        const double m1 = 2610.0 / 16384, m2 = 2523.0 / 32;
        const double c1 = 3424.0 / 4096, c2 = 2413.0 / 128, c3 = 2392.0 / 128;
        var table = new float[65536];
        for (int i = 0; i < table.Length; i++)
        {
            double p = Math.Pow(i / 65535.0, 1 / m2);
            table[i] = (float)(10000 * Math.Pow(Math.Max(0, p - c1) / (c2 - c3 * p), 1 / m1));
        }
        return table;
    }

    private static HdrFrame Measure(ReadOnlySpan<byte> bytes, int pixels, double wr, double wg, double wb, bool compare)
    {
        var samples = MemoryMarshal.Cast<byte, ushort>(bytes);
        var green = samples[..pixels];
        var blue = samples.Slice(pixels, pixels);
        var red = samples.Slice(pixels * 2, pixels);
        double min = double.MaxValue, peak = 0;
        double sum = 0, legacy = 0;
        for (int i = 0; i < pixels; i++)
        {
            double value = wr * PqToNits[red[i]] + wg * PqToNits[green[i]] + wb * PqToNits[blue[i]];
            if (compare) legacy += PqToNits[Math.Max(red[i], Math.Max(green[i], blue[i]))];
            if (value < min) min = value;
            peak = Math.Max(peak, value);
            sum += value;
        }
        double average = sum / pixels;
        return new(peak, average, min) { LegacyAverage = legacy / pixels };
    }

    // zscale outputs linear floating-point RGB normalized to 10,000 nits.
    // Measure linear-light luminance over every pixel, including the frame borders.
    private static HdrFrame MeasureLinear(ReadOnlySpan<byte> bytes, int pixels, double wr, double wg, double wb, bool compare)
    {
        var samples = MemoryMarshal.Cast<byte, float>(bytes);
        var green = samples[..pixels];
        var blue = samples.Slice(pixels, pixels);
        var red = samples.Slice(pixels * 2, pixels);
        double min = double.MaxValue, peak = 0;
        double sum = 0, legacy = 0;
        for (int i = 0; i < pixels; i++)
        {
            double value = wr * Math.Clamp(red[i], 0, 1) + wg * Math.Clamp(green[i], 0, 1)
                + wb * Math.Clamp(blue[i], 0, 1);
            if (compare) legacy += Math.Max(Math.Clamp(red[i], 0, 1), Math.Max(Math.Clamp(green[i], 0, 1), Math.Clamp(blue[i], 0, 1)));
            if (!double.IsFinite(value)) throw new InvalidDataException("Invalid linear HDR sample.");
            min = Math.Min(min, value);
            peak = Math.Max(peak, value);
            sum += value;
        }
        double average = sum / pixels * 10000;
        return new(peak * 10000, average, min * 10000d) { LegacyAverage = legacy / pixels * 10000 };
    }

    // Read the analyzer's full-resolution PQ sidecar without decoding the video again.
    internal static async Task<HdrFrameMeasurements> ReadAnalyzerSidecarAsync(string path, CancellationToken token)
    {
        using var stream = File.OpenRead(path);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
        var root = json.RootElement;
        if (root.GetProperty("analysis").GetProperty("luminance_mapping").GetString() != "pq" ||
            root.GetProperty("analysis").GetProperty("downscale").GetInt32() != 1 ||
            root.GetProperty("analysis").GetProperty("sample_rate").GetInt32() != 1)
            throw new InvalidDataException("Unsupported HDR-Analyze measurement settings.");
        var frames = root.GetProperty("frames");
        var averages = frames.GetProperty("luminance_nits");
        int count = averages.GetArrayLength();
        if (count == 0 || !root.GetProperty("analysis").GetProperty("no_crop").GetBoolean())
            throw new InvalidDataException("Invalid HDR-Analyze measurement lengths.");
        var source = root.GetProperty("source");
        if (source.GetProperty("stream_frames").GetInt64() - source.GetProperty("leading_skipped_frames").GetInt64() != count)
            throw new InvalidDataException("HDR-Analyze frame alignment could not be verified.");
        var result = new List<HdrFrame>(count);
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            double average = averages[i].GetDouble();
            if (!double.IsFinite(average) || average < 0 || average > 10000)
                throw new InvalidDataException("Invalid HDR-Analyze luminance.");
            result.Add(new(average, average, 0));
        }
        return new(result)
        {
            Backend = root.GetProperty("analysis").TryGetProperty("gpu", out var gpu) && gpu.ValueKind == JsonValueKind.True
                ? HdrAnalysisBackend.AnalyzerCuda : HdrAnalysisBackend.AnalyzerCpu
        };
    }
    internal static async Task<HdrFrameMeasurements> ReadAsync(ProcessRunner runner, string ffprobe,
        string ffmpeg, string input, CancellationToken token, int? streamIndex = null, bool compare = false)
    {
        var probe = await runner.RunAsync(ffprobe,
            ["-v", "error", "-select_streams", streamIndex?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "v:0", "-show_entries",
             "stream=width,height,color_space,color_transfer,color_primaries,color_range", "-of", "json", input],
            cancellationToken: token).ConfigureAwait(false);
        if (probe.ExitCode != 0) throw new IOException(probe.StandardError);
        using var json = JsonDocument.Parse(probe.StandardOutput);
        var streams = json.RootElement.GetProperty("streams");
        if (streams.GetArrayLength() == 0) throw new InvalidDataException(T("No video stream was found."));
        var stream = streams[0];
        int width = stream.GetProperty("width").GetInt32(), height = stream.GetProperty("height").GetInt32();
        string transfer = stream.TryGetProperty("color_transfer", out var tr) ? tr.GetString() ?? "" : "";
        if (!transfer.Equals("smpte2084", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(T("HDR measurement requires a video with PQ transfer characteristics."));
        string matrix = stream.TryGetProperty("color_space", out var cs) ? cs.GetString() ?? "" : "";
        string primaries = stream.TryGetProperty("color_primaries", out var cp) ? cp.GetString() ?? "" : "";
        string range = stream.TryGetProperty("color_range", out var cr) ? cr.GetString() ?? "" : "";
        int matrixId = matrix switch
        {
            "gbr" => 0, "bt709" => 1, "bt470bg" => 5, "smpte170m" => 6,
            "bt2020nc" => 9, "bt2020c" => 10, _ => -1
        };
        int primariesId = primaries switch
        {
            "bt709" => 1, "bt470bg" => 5, "smpte170m" => 6, "bt2020" => 9,
            _ => matrixId switch { 0 or 1 => 1, 5 => 5, 6 => 6, 9 or 10 => 9, _ => -1 }
        };
        int pixels = checked(width * height);
        var weights = primariesId switch
        {
            9 => (R: 0.2627, G: 0.6780, B: 0.0593),
            1 => (R: 0.2126, G: 0.7152, B: 0.0722),
            5 => (R: 0.222004, G: 0.706655, B: 0.071341),
            _ => (R: 0.212376, G: 0.701060, B: 0.086564)
        };
        if (matrixId >= 0 && primariesId >= 0)
        {
            string inputRange = range switch { "pc" => "full", "tv" => "limited", _ => matrixId == 0 ? "full" : "limited" };
            string filter = LinearFilter(matrixId, primariesId, inputRange);
            string[] linearArgs = ["-hide_banner", "-nostdin", "-loglevel", "error", "-nostats", "-stats_period", "0.5",
                "-progress", "pipe:2", "-noautorotate", "-i", input, "-map", streamIndex is int selected ? "0:" + selected : "0:v:0",
                "-an", "-sn", "-dn", "-vf", filter, "-fps_mode", "passthrough", "-f", "rawvideo", "pipe:1"];
            try
            {
                return await ReadFramesAsync(runner, ffmpeg, linearArgs, pixels, checked(pixels * 12),
                    (data, count) => MeasureLinear(data, count, weights.R, weights.G, weights.B, compare), token);
            }
            catch (IOException ex) when (!token.IsCancellationRequested)
            {
                runner.Trace?.Invoke("HDR PLOT", "Linear zscale unavailable, using legacy RGB conversion: " + ex.Message);
            }
        }
        string scaleMatrix = matrix switch { "bt709" => "bt709", "smpte170m" or "bt470bg" => "bt601", _ => "bt2020" };
        int bytes = checked(pixels * 6);
        string[] args = ["-hide_banner", "-nostdin", "-loglevel", "error", "-nostats", "-stats_period", "0.5",
            "-progress", "pipe:2", "-noautorotate", "-i", input, "-map", streamIndex is int index ? "0:" + index : "0:v:0", "-an", "-sn", "-dn",
            "-vf", "scale=in_color_matrix=" + scaleMatrix + ":in_range=auto:out_range=full,format=gbrp16le",
            "-fps_mode", "passthrough", "-f", "rawvideo", "pipe:1"];
        return await ReadFramesAsync(runner, ffmpeg, args, pixels, bytes,
            (data, count) => Measure(data, count, weights.R, weights.G, weights.B, compare), token);
    }

    private delegate HdrFrame FrameMeasure(ReadOnlySpan<byte> bytes, int pixels);

    private static async Task<HdrFrameMeasurements> ReadFramesAsync(ProcessRunner runner, string ffmpeg,
        string[] args, int pixels, int bytes, FrameMeasure measure, CancellationToken token)
    {
        return await Task.Run(() => runner.ReadBinaryAsync(ffmpeg, args, async (pipe, ct) =>
        {
            var frames = new List<HdrFrame>();
            byte[] buffer = ArrayPool<byte>.Shared.Rent(bytes);
            try
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    int first = await pipe.ReadAsync(buffer.AsMemory(0, bytes), ct).ConfigureAwait(false);
                    if (first == 0) break;
                    await pipe.ReadExactlyAsync(buffer.AsMemory(first, bytes - first), ct).ConfigureAwait(false);
                    frames.Add(measure(buffer.AsSpan(0, bytes), pixels));
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
            if (frames.Count == 0) throw new InvalidDataException(T("No HDR frames could be measured."));
            return new HdrFrameMeasurements(frames);
        }, token), token).ConfigureAwait(false);
    }

    internal L1PlotStatistics Statistics()
    {
        bool pixelPeak = DDVT.Toolset.Core.Settings.ProcessingSettings.HdrPlotPixelPeak;
        bool legacy = DDVT.Toolset.Core.Settings.ProcessingSettings.HdrPlotLegacyComparison;
        double Primary(HdrFrame f) => legacy ? f.LegacyAverage : pixelPeak ? f.Peak : f.Average;
        int peakFrame = 0, averageFrame = 0;
        int[] peaks = [4000, 2000, 1000, 500, 150];
        double[] averages = [91, 50, 25, 10, 2.5];
        int[] pc = new int[5], ac = new int[5];
        for (int i = 0; i < Frames.Count; i++)
        {
            var f = Frames[i];
            if (Primary(f) > Primary(Frames[peakFrame])) peakFrame = i;
            if (f.Average > Frames[averageFrame].Average) averageFrame = i;
            for (int j = 0; j < 5; j++)
            {
                if (Primary(f) > peaks[j]) pc[j]++;
                if (f.Average > averages[j]) ac[j]++;
            }
        }
        string Percent(int n) => n == 0 ? "0" : (100d * n / Frames.Count).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        return new(Frames.Count, peakFrame + 1, averageFrame + 1,
            peaks.Select((v, i) => PlotText.Format(legacy ? "MaxRGB average above {0} nits: {1} %" : pixelPeak ? "Pixel peak above {0} nits: {1} %" :
                "Frame average above {0} nits: {1} %", v, Percent(pc[i]))).ToArray(),
            averages.Select((v, i) => PlotText.Format("Frame average above {0} nits: {1} %",
                v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), Percent(ac[i]))).ToArray())
        { FrameCount = Frames.Count, FrameLuminance = true, PixelPeak = pixelPeak, LegacyComparison = legacy };
    }
}

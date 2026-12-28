using System.Buffers;
using System.Runtime.InteropServices;
using System.Text.Json;
using DDVT.Toolset.Core.Processes;

namespace DDVT.Toolset.Core.Analysis;

internal readonly record struct HdrFrame(double Peak, double Average, double Minimum);
internal sealed record HdrFrameMeasurements(IReadOnlyList<HdrFrame> Frames)
{
    private static readonly float[] PqToNits = BuildPqTable();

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

    private static HdrFrame Measure(ReadOnlySpan<byte> bytes, int pixels)
    {
        var samples = MemoryMarshal.Cast<byte, ushort>(bytes);
        var green = samples[..pixels];
        var blue = samples.Slice(pixels, pixels);
        var red = samples.Slice(pixels * 2, pixels);
        int min = 65535, max = 0;
        double sum = 0;
        for (int i = 0; i < pixels; i++)
        {
            int value = Math.Max(red[i], Math.Max(green[i], blue[i]));
            if (value < min) min = value;
            if (value > max) max = value;
            sum += PqToNits[value];
        }
        return new(PqToNits[max], sum / pixels, PqToNits[min]);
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
        var peaks = frames.GetProperty("max_pq_12bit");
        var minima = frames.GetProperty("min_pq_12bit");
        var averages = frames.GetProperty("luminance_nits");
        int count = peaks.GetArrayLength();
        if (count == 0 || minima.GetArrayLength() != count || averages.GetArrayLength() != count)
            throw new InvalidDataException("Invalid HDR-Analyze measurement lengths.");
        var source = root.GetProperty("source");
        if (source.GetProperty("stream_frames").GetInt64() - source.GetProperty("leading_skipped_frames").GetInt64() != count)
            throw new InvalidDataException("HDR-Analyze frame alignment could not be verified.");
        static double Nits(int pq)
        {
            if (pq < 0 || pq > 4095) throw new InvalidDataException("Invalid PQ value.");
            return PqToNits[(int)Math.Round(pq * 65535.0 / 4095)];
        }
        var result = new List<HdrFrame>(count);
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            double average = averages[i].GetDouble();
            if (!double.IsFinite(average) || average < 0 || average > 10000)
                throw new InvalidDataException("Invalid HDR-Analyze luminance.");
            result.Add(new(Nits(peaks[i].GetInt32()), average, Nits(minima[i].GetInt32())));
        }
        return new(result);
    }
    internal static async Task<HdrFrameMeasurements> ReadAsync(ProcessRunner runner, string ffprobe,
        string ffmpeg, string input, CancellationToken token)
    {
        var probe = await runner.RunAsync(ffprobe,
            ["-v", "error", "-select_streams", "v:0", "-show_entries",
             "stream=width,height,color_space,color_transfer", "-of", "json", input],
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
        string scaleMatrix = matrix switch { "bt709" => "bt709", "smpte170m" or "bt470bg" => "bt601", _ => "bt2020" };
        int pixels = checked(width * height), bytes = checked(pixels * 6);
        string[] args = ["-hide_banner", "-nostdin", "-loglevel", "error", "-nostats", "-stats_period", "0.5",
            "-progress", "pipe:2", "-noautorotate", "-i", input, "-map", "0:v:0", "-an", "-sn", "-dn",
            "-vf", "scale=in_color_matrix=" + scaleMatrix + ":in_range=auto:out_range=full,format=gbrp16le",
            "-fps_mode", "passthrough", "-f", "rawvideo", "pipe:1"];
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
                    frames.Add(Measure(buffer.AsSpan(0, bytes), pixels));
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
            if (frames.Count == 0) throw new InvalidDataException(T("No HDR frames could be measured."));
            return new HdrFrameMeasurements(frames);
        }, token), token).ConfigureAwait(false);
    }

    internal L1PlotStatistics Statistics()
    {
        int peakFrame = 0, averageFrame = 0;
        int[] peaks = [4000, 2000, 1000, 500, 150];
        double[] averages = [91, 50, 25, 10, 2.5];
        int[] pc = new int[5], ac = new int[5];
        for (int i = 0; i < Frames.Count; i++)
        {
            var f = Frames[i];
            if (f.Peak > Frames[peakFrame].Peak) peakFrame = i;
            if (f.Average > Frames[averageFrame].Average) averageFrame = i;
            for (int j = 0; j < 5; j++)
            {
                if (f.Peak > peaks[j]) pc[j]++;
                if (f.Average > averages[j]) ac[j]++;
            }
        }
        string Percent(int n) => n == 0 ? "0" : (100d * n / Frames.Count).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        return new(Frames.Count, peakFrame + 1, averageFrame + 1,
            peaks.Select((v, i) => PlotText.Format("MaxCLL above {0} nits: {1} %", v, Percent(pc[i]))).ToArray(),
            averages.Select((v, i) => PlotText.Format("MaxFALL above {0} nits: {1} %",
                v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), Percent(ac[i]))).ToArray())
        { FrameCount = Frames.Count };
    }
}
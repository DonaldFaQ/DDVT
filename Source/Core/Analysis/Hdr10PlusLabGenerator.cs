using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

internal sealed record HdrAnalysisOptions(int Device = 0, int Metric = 0, double Threshold = 3,
    int MinimumLength = 12, bool Crop = true, int CropProbes = 7, int Sampling = 1, int Scale = 1);

// Experimental Profile A authoring. Scene boundaries come from HDR-Analyze.
// RGB statistics are measured from a downsampled, linear-light PQ decode.
internal static class Hdr10PlusLabGenerator
{
    private const int Width = 320, Height = 180, FrameBytes = Width * Height * 12;
    private static readonly int[] Percentiles = [1, 5, 10, 25, 50, 75, 90, 95, 99];
    private sealed record Scene(int Start, int End);
    private sealed record Stats(int[] MaxScl, int Average, int[] Distribution);

    private static int ToTenths(float linear)
    {
        if (!float.IsFinite(linear)) throw new InvalidDataException("Invalid linear HDR sample.");
        return (int)Math.Round(Math.Clamp((double)linear, 0, 1) * 100000);
    }

    private static void AccumulateLinear(ReadOnlySpan<byte> buffer, int[] maxima, long[] histogram,
        ref long sum, ref long pixels)
    {
        var samples = MemoryMarshal.Cast<byte, float>(buffer);
        const int count = Width * Height;
        var green = samples[..count];
        var blue = samples.Slice(count, count);
        var red = samples.Slice(count * 2, count);
        for (int i = 0; i < count; i++)
        {
            int r = ToTenths(red[i]), g = ToTenths(green[i]), b = ToTenths(blue[i]);
            maxima[0] = Math.Max(maxima[0], r);
            maxima[1] = Math.Max(maxima[1], g);
            maxima[2] = Math.Max(maxima[2], b);
            int peak = Math.Max(r, Math.Max(g, b));
            histogram[peak]++;
            sum += peak;
            pixels++;
        }
    }

    internal static async Task GenerateAsync(string input, string output, string work, ToolLocator tools,
        ProcessRunner runner, CancellationToken token, HdrAnalysisOptions? options = null,
        Action<double>? decodeProgress = null)
    {
        string Find(string name) => tools.Find(name) ?? throw new FileNotFoundException(
            T("Required tool '{0}' was not found in the tools folder.", name));
        string probe = Find("ffprobe.exe"), ffmpeg = Find("ffmpeg.exe"), analyzer = Find("hdr_analyzer_mvp.exe");
        var info = await runner.RunAsync(probe, ["-v","error","-select_streams","v:0","-show_entries",
            "stream=color_transfer,color_primaries,color_space,color_range,width,height","-of","json",input], cancellationToken:token);
        if (info.ExitCode != 0) throw new IOException(info.StandardError);
        int matrixId = 9;
        string inputRange = "limited";
        using (var probeJson = JsonDocument.Parse(info.StandardOutput))
        {
            var streams = probeJson.RootElement.GetProperty("streams");
            if (streams.GetArrayLength() == 0 || !streams[0].TryGetProperty("color_transfer", out var trc) ||
                trc.GetString() != "smpte2084" || !streams[0].TryGetProperty("color_primaries", out var prim) ||
                prim.GetString() != "bt2020")
                throw new UnsupportedVideoInputException();
            var stream = streams[0];
            string matrix = stream.TryGetProperty("color_space", out var cs) ? cs.GetString() ?? "" : "";
            matrixId = matrix switch
            {
                "gbr" => 0, "bt709" => 1, "bt2020nc" => 9, "bt2020c" => 10,
                "" or "unknown" => 9,
                _ => throw new InvalidDataException("Unsupported HDR color matrix.")
            };
            inputRange = stream.TryGetProperty("color_range", out var range) && range.GetString() == "pc"
                ? "full" : matrixId == 0 ? "full" : "limited";
        }
        string measurements = Path.Combine(work, "measurements.bin");
        options ??= new();
        var args = new List<string> { "--input", input, "--output", measurements, "--transfer", "pq",
            "--scene-threshold", options.Threshold.ToString(CultureInfo.InvariantCulture),
            "--scene-metric", options.Metric == 1 ? "hybrid" : "hist",
            "--min-scene-length", options.MinimumLength.ToString(CultureInfo.InvariantCulture),
            "--sample-rate", options.Sampling.ToString(CultureInfo.InvariantCulture),
            "--downscale", options.Scale.ToString(CultureInfo.InvariantCulture) };
        if (options.Crop) args.AddRange(["--crop-probes", options.CropProbes.ToString(CultureInfo.InvariantCulture)]);
        else args.Add("--no-crop");
        int device = options.Device;
        var accelerated = new List<string>(args);
        if (device != 1) accelerated.AddRange(["--hwaccel", "cuda"]);
        if (device == 2) accelerated.Add("--require-gpu");
        var result = await runner.RunAsync(analyzer, accelerated, cancellationToken:token, captureTerminal: true);
        if (result.ExitCode != 0 && device == 0 && !token.IsCancellationRequested)
            result = await runner.RunAsync(analyzer, args, cancellationToken:token, captureTerminal: true);
        if (result.ExitCode != 0) throw new IOException(result.StandardError);
        using var sidecar = JsonDocument.Parse(await File.ReadAllTextAsync(measurements + ".l1.json", token));
        var root = sidecar.RootElement;
        var source = root.GetProperty("source");
        int leading = checked((int)source.GetProperty("leading_skipped_frames").GetInt64());
        int frames = checked((int)source.GetProperty("stream_frames").GetInt64()) - leading;
        var scenes = root.GetProperty("scenes").EnumerateArray()
            .Select(s => new Scene(s.GetProperty("start").GetInt32(), s.GetProperty("end").GetInt32())).ToArray();
        if (frames <= 0 || scenes.Length == 0 || scenes[0].Start != 0 || scenes[^1].End != frames - 1 ||
            scenes.Where((s, i) => s.End < s.Start || (i > 0 && s.Start != scenes[i-1].End + 1)).Any())
            throw new InvalidDataException(T("Scene alignment could not be verified."));
        var crop = root.GetProperty("crop");
        int x = crop.GetProperty("x").GetInt32(), y = crop.GetProperty("y").GetInt32();
        int w = crop.GetProperty("width").GetInt32(), h = crop.GetProperty("height").GetInt32();
        if (w <= 0 || h <= 0) throw new InvalidDataException(T("Scene alignment could not be verified."));
        var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in new[] { "-nostdin","-v","error","-i",input,"-map","0:v:0","-an","-sn",
            "-vf",$"crop={w}:{h}:{x}:{y}:exact=1," + HdrFrameMeasurements.LinearFilter(matrixId, 9, inputRange, Width, Height),
            "-fps_mode","passthrough","-f","rawvideo","pipe:1" }) start.ArgumentList.Add(arg);
        ToolConsoleLog.Command(start.FileName, start.ArgumentList);
        using var process = Process.Start(start) ?? throw new IOException("FFmpeg could not start.");
        ProcessLifetimeRegistry.Register(process);
        var errors = process.StandardError.ReadToEndAsync(token);
        using var cancel = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } });
        var stats = new List<Stats>();
        byte[] buffer = new byte[FrameBytes];
        int[] maxima = new int[3];
        long[] histogram = new long[100001];
        long sum = 0, pixels = 0;
        int frame = 0, sceneIndex = 0, lastPercent = -1;
        try
        {
            var stream = process.StandardOutput.BaseStream;
            while (true)
            {
                int first = await stream.ReadAsync(buffer.AsMemory(0, 1), token);
                if (first == 0) break;
                await stream.ReadExactlyAsync(buffer.AsMemory(1), token);
                if (sceneIndex >= scenes.Length) throw new InvalidDataException(T("Scene alignment could not be verified."));
                AccumulateLinear(buffer, maxima, histogram, ref sum, ref pixels);
                if (frame == scenes[sceneIndex].End)
                {
                    int[] distribution = new int[Percentiles.Length];
                    long cumulative = 0; int q = 0;
                    for (int n = 0; n < histogram.Length && q < distribution.Length; n++)
                    {
                        cumulative += histogram[n];
                        while (q < distribution.Length && cumulative * 100 >= pixels * Percentiles[q]) distribution[q++] = n;
                    }
                    stats.Add(new Stats((int[])maxima.Clone(), (int)Math.Round((double)sum / pixels), distribution));
                    Array.Clear(maxima); Array.Clear(histogram); sum = pixels = 0; sceneIndex++;
                }
                frame++;
                int percent = (int)Math.Min(100, frame * 100L / frames);
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    decodeProgress?.Invoke(percent);
                }
            }
            await process.WaitForExitAsync(token);
            string stderr = await errors;
            ToolConsoleLog.Write("ffmpeg", "ERR", stderr);
            ToolConsoleLog.Write("ffmpeg", "EXIT", process.ExitCode.ToString());
            if (process.ExitCode != 0) throw new IOException(stderr);
            if (frame != frames || stats.Count != scenes.Length) throw new InvalidDataException(T("Scene alignment could not be verified."));
        }
        finally
        {
            if (!process.HasExited) process.Kill(true);
            ProcessLifetimeRegistry.Unregister(process);
        }
        await using var file = File.Create(output);
        using var writer = new Utf8JsonWriter(file);
        writer.WriteStartObject();
        writer.WritePropertyName("JSONInfo"); JsonSerializer.Serialize(writer, new { HDR10plusProfile = "A", Version = "1.0" });
        writer.WritePropertyName("SceneInfo"); writer.WriteStartArray();
        for (int i = 0; i < scenes.Length; i++)
        {
            var scene = scenes[i]; var s = stats[i];
            var luminance = new { AverageRGB = s.Average, LuminanceDistributions = new {
                DistributionIndex = Percentiles, DistributionValues = s.Distribution }, MaxScl = s.MaxScl };
            // Undecodable leading pictures reuse the first measured scene.
            int first = i == 0 ? 0 : scene.Start + leading;
            for (int f = first; f <= scene.End + leading; f++)
            {
                token.ThrowIfCancellationRequested();
                JsonSerializer.Serialize(writer, new { LuminanceParameters = luminance, NumberOfWindows = 1,
                    TargetedSystemDisplayMaximumLuminance = 0, SceneFrameIndex = f - first,
                    SceneId = i, SequenceFrameIndex = f });
            }
        }
        writer.WriteEndArray();
        writer.WritePropertyName("SceneInfoSummary"); JsonSerializer.Serialize(writer, new {
            SceneFirstFrameIndex = scenes.Select((s, i) => i == 0 ? 0 : s.Start + leading),
            SceneFrameNumbers = scenes.Select((s, i) => s.End - s.Start + 1 + (i == 0 ? leading : 0)) });
        writer.WritePropertyName("ToolInfo"); JsonSerializer.Serialize(writer, new { Tool = "DDVT HDR10+ Lab", Version = "1.0" });
        writer.WriteEndObject();
        await writer.FlushAsync(token);
    }
}

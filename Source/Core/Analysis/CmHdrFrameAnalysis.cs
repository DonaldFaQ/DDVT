using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

// CM's BDA output is a single MaxFALL per invocation. Analyze individual frames
// to obtain a time series; L1 values describe a different color space.
internal static class CmHdrFrameAnalysis
{
    internal static async Task<HdrFrameMeasurements> ReadAsync(string input, int? streamIndex,
        string work, ToolLocator tools, ProcessRunner runner, CancellationToken token)
    {
        string Need(string name) => tools.Find(name) ?? throw new FileNotFoundException(name);
        string probe = Need("ffprobe.exe"), cm = Need("cm_analyze.exe");
        var info = await runner.RunAsync(probe, ["-v", "error", "-select_streams",
            streamIndex?.ToString(CultureInfo.InvariantCulture) ?? "v:0", "-show_entries",
            "stream=width,height,color_transfer,avg_frame_rate,duration,nb_frames:format=duration", "-of", "json", input],
            cancellationToken: token);
        if (info.ExitCode != 0) throw new IOException(info.StandardError);
        using var json = JsonDocument.Parse(info.StandardOutput);
        var streams = json.RootElement.GetProperty("streams");
        if (streams.GetArrayLength() == 0) throw new InvalidDataException("No video stream.");
        var stream = streams[0];
        if (!stream.TryGetProperty("color_transfer", out var transfer) || transfer.GetString() != "smpte2084")
            throw new InvalidDataException("CM HDR analysis requires PQ input.");
        int width = stream.GetProperty("width").GetInt32(), height = stream.GetProperty("height").GetInt32();
        double duration = json.RootElement.TryGetProperty("format", out var format) &&
            format.TryGetProperty("duration", out var dur) &&
            double.TryParse(dur.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) ? seconds : 0;
        string[] rateParts = (stream.TryGetProperty("avg_frame_rate", out var rate) ? rate.GetString() : null)?.Split('/') ?? [];
        double fps = rateParts.Length > 0 && double.TryParse(rateParts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double num) ? num : 0;
        if (rateParts.Length == 2 && double.TryParse(rateParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double den) && den > 0) fps /= den;
        if (duration <= 0 || fps <= 0) throw new InvalidDataException("Video duration or frame rate is unavailable.");
        long estimatedBytes = checked((long)Math.Ceiling(width * (double)height * duration * fps * 1.5));
        if (DiskSpaceCheck.Insufficient(estimatedBytes, 0, []) is { } space)
            throw new IOException($"Insufficient temporary disk space: {space.Required} bytes required on {space.Path}.");

        string mov = Path.Combine(work, "cm-hdr-" + Guid.NewGuid().ToString("N") + ".mov");
        string xml = Path.Combine(work, "cm-hdr-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            List<string> encode = ["-nostdin", "-progress", "pipe:1", "-v", "error", "-i", input,
                "-map", streamIndex is int index ? "0:" + index.ToString(CultureInfo.InvariantCulture) : "0:v:0",
                "-an", "-sn", "-dn"];
            var colors = await VideoColorParameters.ReadAsync(probe, input, streamIndex, token);
            if (colors?.PqBt2020ConversionFilter() is string filter) encode.AddRange(["-vf", filter]);
            else if (colors?.Primaries != "bt2020" || colors.Matrix != "bt2020nc" || colors.Range != "tv")
                throw new InvalidDataException("The source color format cannot be converted safely.");
            encode.AddRange(["-fps_mode", "passthrough", "-strict", "experimental", "-c:v", "prores_ks",
                "-profile:v", "3", "-vendor", "apl0", "-qscale:v", "4", "-pix_fmt", "yuv422p10le", mov]);
            var prepared = await CmAnalyzeInput.PrepareAsync(encode, mov, input, null, tools, runner, token);
            if (prepared.Frames > int.MaxValue) throw new InvalidDataException("Too many video frames.");
            var frames = new HdrFrame[(int)prepared.Frames];
            int lastPercent = -1;
            for (int i = 0; i < frames.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var start = new ProcessStartInfo(cm) { UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true };
                string aspect = ((double)width / height).ToString("R", CultureInfo.InvariantCulture);
                foreach (string arg in new[] { "--bda", "--frames", i.ToString(CultureInfo.InvariantCulture),
                    "--source-format", prepared.SourceFormat, "--aspect-ratios", aspect, aspect,
                    "-r", prepared.Rate, mov, xml }) start.ArgumentList.Add(arg);
                using var process = Process.Start(start) ?? throw new IOException("CM Analyze could not start.");
                ProcessLifetimeRegistry.Register(process);
                using var cancel = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } });
                try
                {
                    var stdout = process.StandardOutput.ReadToEndAsync(token);
                    var stderr = process.StandardError.ReadToEndAsync(token);
                    await process.WaitForExitAsync(token);
                    await stdout;
                    string errors = await stderr;
                    if (process.ExitCode != 0) throw new IOException("CM Analyze failed: " + errors);
                    var doc = XDocument.Load(xml);
                    var level = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Level6")
                        ?? throw new InvalidDataException("CM Analyze did not return BDA metadata.");
                    string? raw = level.Elements().FirstOrDefault(e => e.Name.LocalName == "MaxFALL")?.Value;
                    if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double fall) ||
                        !double.IsFinite(fall) || fall < 0 || fall > 10000)
                        throw new InvalidDataException("Invalid CM Analyze MaxFALL.");
                    frames[i] = new(fall, fall, 0);
                }
                finally
                {
                    if (!process.HasExited) process.Kill(true);
                    ProcessLifetimeRegistry.Unregister(process);
                }
                File.Delete(xml);
                int percent = (int)((i + 1L) * 100 / frames.Length);
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    runner.Trace?.Invoke("CM ANALYZE", $"HDR BDA frames: {i + 1}/{frames.Length} ({percent}%)");
                }
            }
            return new HdrFrameMeasurements(frames) { Backend = HdrAnalysisBackend.CmAnalyze };
        }
        finally
        {
            if (File.Exists(xml)) File.Delete(xml);
            if (File.Exists(mov)) File.Delete(mov);
        }
    }
}

using System.Diagnostics;
using System.Globalization;
using System.Xml;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Indexes compressed video packets in presentation order for screenshot badges.</summary>
internal static class ScreenshotFrameBitrate
{
    private sealed record Key(string Path, long Length, long Modified, int? Stream, bool Raw);
    private sealed record Packet(double Time, double Duration, long Bytes);
    private static readonly object Gate = new();
    private static readonly Dictionary<Key, Task<double[]?>> Cache = new();

    internal static async Task<double?> GetAsync(string path, VideoAnalysisResult video, long frame, CancellationToken token)
    {
        try
        {
            var file = new FileInfo(Path.GetFullPath(path));
            if (!file.Exists || frame < 1) return null;
            string? probe = new ToolLocator().Find("ffprobe.exe");
            if (probe is null) return null;
            bool raw = Path.GetExtension(path).ToLowerInvariant() is ".hevc" or ".h265" or ".265" or ".h264" or ".264" or ".avc";
            var key = new Key(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks,
                video.SelectedVideoStreamIndex, raw);
            Task<double[]?> task;
            lock (Gate)
            {
                if (!Cache.TryGetValue(key, out task!))
                {
                    if (Cache.Count >= 4)
                    {
                        var old = Cache.FirstOrDefault(pair => pair.Value.IsCompleted);
                        if (old.Value is not null) Cache.Remove(old.Key);
                    }
                    task = Task.Run(() => ReadAsync(probe, key, video));
                    Cache[key] = task;
                }
            }
            double[]? rates;
            try { rates = await task.WaitAsync(token); }
            finally
            {
                if (task.IsFaulted || task.IsCanceled)
                    lock (Gate) { if (Cache.GetValueOrDefault(key) == task) Cache.Remove(key); }
            }
            if (rates is null)
            {
                lock (Gate) { if (Cache.GetValueOrDefault(key) == task) Cache.Remove(key); }
                return null;
            }
            return frame <= rates.Length && rates[frame - 1] > 0 ? rates[frame - 1] : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.ComponentModel.Win32Exception or InvalidOperationException or XmlException)
        { return null; }
    }

    private static async Task<double[]?> ReadAsync(string probe, Key key, VideoAnalysisResult video)
    {
        var start = new ProcessStartInfo(probe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in new[] { "-v", "error", "-select_streams",
            key.Stream?.ToString(CultureInfo.InvariantCulture) ?? "V:0" })
            start.ArgumentList.Add(arg);
        // Raw elementary streams have no container timestamps. FFprobe's decoded
        // frame order and packet size provide the best available mapping there.
        foreach (string arg in key.Raw
            ? new[] { "-show_frames", "-show_entries", "frame=pkt_size", "-of", "xml", key.Path }
            : new[] { "-show_packets", "-show_entries", "packet=pts_time,duration_time,size", "-of", "xml", key.Path })
            start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        ToolConsoleLog.Command(start.FileName, start.ArgumentList);
        if (!process.Start()) return null;
        ProcessLifetimeRegistry.Register(process);
        var stderr = process.StandardError.ReadToEndAsync();
        var packets = new List<Packet>();
        bool valid = true;
        try
        {
            using var reader = XmlReader.Create(process.StandardOutput, new XmlReaderSettings
            {
                Async = true, IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Prohibit
            });
            while (await reader.ReadAsync())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.Name != (key.Raw ? "frame" : "packet")) continue;
                if (!long.TryParse(reader.GetAttribute(key.Raw ? "pkt_size" : "size"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out long size) || size <= 0) { valid = false; continue; }
                bool hasPts = double.TryParse(reader.GetAttribute("pts_time"), NumberStyles.Float, CultureInfo.InvariantCulture, out double pts);
                double.TryParse(reader.GetAttribute("duration_time"), NumberStyles.Float, CultureInfo.InvariantCulture, out double duration);
                if (!key.Raw && (!hasPts || !double.IsFinite(pts))) valid = false;
                packets.Add(new Packet(pts, duration, size));
            }
            await process.WaitForExitAsync();
            ToolConsoleLog.Write("ffprobe", "ERR", await stderr);
            ToolConsoleLog.Write("ffprobe", "EXIT", process.ExitCode.ToString());
            if (process.ExitCode != 0 || !valid || packets.Count == 0) return null;
        }
        finally
        {
            if (!process.HasExited) { try { process.Kill(true); } catch { } }
        }
        if (long.TryParse(video.FrameCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out long expected) &&
            expected > 0 && expected != packets.Count) return null;
        if (!ActiveAreaPreviewService.TryFrameRate(video.FrameRate, out double fps) || fps <= 0) return null;
        if (!key.Raw) packets.Sort((a, b) => a.Time.CompareTo(b.Time));
        var rates = new double[packets.Count];
        for (int i = 0; i < packets.Count; i++)
        {
            double duration = key.Raw ? 1 / fps : packets[i].Duration;
            if (!key.Raw && i + 1 < packets.Count)
            {
                double delta = packets[i + 1].Time - packets[i].Time;
                if (delta <= 0 || !double.IsFinite(delta)) return null;
                duration = delta;
            }
            if (duration <= 0 || !double.IsFinite(duration)) duration = 1 / fps;
            rates[i] = packets[i].Bytes * 8.0 / duration / 1_000_000;
        }
        var file = new FileInfo(key.Path);
        return file.Exists && file.Length == key.Length && file.LastWriteTimeUtc.Ticks == key.Modified ? rates : null;
    }
}

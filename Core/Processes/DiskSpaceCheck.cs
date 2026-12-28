using System.Globalization;
using System.Runtime.InteropServices;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset.Core.Processes;

public static class DiskSpaceCheck
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDiskFreeSpaceEx(string directory, out ulong available, out ulong total, out ulong free);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumePathName(string path, System.Text.StringBuilder volume, uint length);

    public static long VideoBytes(string? path, VideoAnalysisResult? analysis)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return 0;
        long fileSize = new FileInfo(path).Length;
        if (analysis is null || !string.Equals(analysis.FileName, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
            return fileSize;
        long sum = 0;
        foreach (var track in analysis.VideoTracks)
        {
            long size = 0;
            if (track.Fields.TryGetValue("StreamSize", out var raw))
                long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out size);
            if (size <= 0 && analysis.VideoTracks.Count == 1 && analysis.DurationSeconds > 0 &&
                track.Fields.TryGetValue("BitRate", out var rate) &&
                double.TryParse(rate, NumberStyles.Float, CultureInfo.InvariantCulture, out var bits))
                size = (long)Math.Min(fileSize, bits * analysis.DurationSeconds / 8);
            if (size <= 0) return fileSize;
            sum = checked(sum + size);
        }
        return sum > 0 ? Math.Min(sum, fileSize) : fileSize;
    }

    public static (string Path, ulong Required, ulong Available)? Insufficient(long videoBytes, long outputBytes, IEnumerable<string> outputs)
        => InsufficientOutputs(videoBytes, outputs.Select(p => (p, outputBytes)));

    public static (string Path, ulong Required, ulong Available)? InsufficientOutputs(long videoBytes, IEnumerable<(string Path, long Bytes)> outputs)
    {
        ulong temp = (ulong)Math.Ceiling(Math.Max(0, videoBytes) * 1.10);
        var volumes = new Dictionary<string, (string Path, ulong Required, ulong Available)>(StringComparer.OrdinalIgnoreCase);
        void Add(string path, ulong required)
        {
            string directory = Path.GetFullPath(path);
            while (!Directory.Exists(directory))
                directory = Path.GetDirectoryName(directory) ?? throw new IOException(T("The free disk space could not be determined."));
            var volume = new System.Text.StringBuilder(1024);
            if (!GetVolumePathName(directory, volume, (uint)volume.Capacity) ||
                !GetDiskFreeSpaceEx(directory, out ulong available, out _, out _))
                throw new IOException(T("The free disk space could not be determined."));
            string key = volume.ToString();
            if (volumes.TryGetValue(key, out var entry)) volumes[key] = (entry.Path, checked(entry.Required + required), Math.Min(entry.Available, available));
            else volumes[key] = (directory, required, available);
        }
        Add(TempArtifactRegistry.Root, temp);
        foreach (var output in outputs) Add(Path.GetDirectoryName(Path.GetFullPath(output.Path))!, (ulong)Math.Max(0, output.Bytes));
        foreach (var entry in volumes.Values)
            if (entry.Available < entry.Required) return entry;
        return null;
    }
}

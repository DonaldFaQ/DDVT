using System.Buffers.Binary;
using DDVT.Toolset.Core.Processes;
using SevenZipExtractor;

namespace DDVT.Toolset.Core.Analysis;

internal sealed record BluRayClip(string Id, long InTicks, long OutTicks)
{
    internal long Duration => Math.Max(0, OutTicks - InTicks);
}
internal sealed record BluRayPlaylist(string Name, IReadOnlyList<BluRayClip> Clips)
{
    internal TimeSpan Duration => TimeSpan.FromSeconds(Clips.Sum(c => c.Duration) / 45000d);
    internal BluRayClip AnalysisClip => Clips.OrderByDescending(c => c.Duration).First();
    internal string MainClip => AnalysisClip.Id;
    internal double AnalysisDuration => AnalysisClip.Duration / 45000d;
}

/// <summary>Reads unencrypted Blu-ray playlists and resolves their main M2TS clip.</summary>
internal sealed class BluRayPlaylists : IDisposable
{
    private readonly string _source;
    private readonly string? _bdmv;
    private TempOperation? _temp;
    private string? _library;
    private bool _keep;
    private static readonly List<TempOperation> SessionFiles = new();
    private BluRayPlaylists(string source, string? bdmv) { _source = source; _bdmv = bdmv; }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> SelectedClips = new(StringComparer.OrdinalIgnoreCase);

    internal sealed record Selection(string Source, BluRayPlaylist Playlist)
    {
        internal int? VideoOrdinal { get; init; }
    }
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Selection> Selections = new(StringComparer.OrdinalIgnoreCase);
    internal static void MarkClip(string path, string source, BluRayPlaylist playlist)
    {
        SelectedClips.TryAdd(Path.GetFullPath(path), 0);
        string key = Path.GetFullPath(path);
        var previous = Selections.GetValueOrDefault(key);
        Selections[key] = previous is not null && string.Equals(previous.Source, source, StringComparison.OrdinalIgnoreCase) &&
            previous.Playlist == playlist ? previous : new(source, playlist);
    }
    internal static void SetVideoOrdinal(string path, int ordinal)
    {
        string key = Path.GetFullPath(path);
        if (Selections.TryGetValue(key, out var selection)) Selections[key] = selection with { VideoOrdinal = ordinal };
    }

    internal static Selection? GetSelection(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return Selections.GetValueOrDefault(Path.GetFullPath(path)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return null; }
    }

    internal static VideoAnalysisResult ApplyPlaylist(VideoAnalysisResult video, string path)
    {
        var selection = GetSelection(path);
        if (selection is null) return video;
        double seconds = selection.Playlist.Duration.TotalSeconds;
        var details = new Dictionary<string, string>(video.SourceDetails)
        {
            ["Duration"] = TimeSpan.FromSeconds(seconds).ToString("c", System.Globalization.CultureInfo.InvariantCulture)
        };
        return video with { DurationSeconds = seconds, SourceDetails = details };
    }

    internal static string SelectionIdentity(Selection selection)
    {
        var file = new FileInfo(selection.Source);
        string stamp = file.Exists ? file.Length + ":" + file.LastWriteTimeUtc.Ticks : "";
        return selection.Source + "|" + stamp + "|" + selection.Playlist.Name + "|" +
            string.Join(",", selection.Playlist.Clips.Select(c => $"{c.Id}:{c.InTicks}:{c.OutTicks}"));
    }

    internal static CropSample[] ResolvePlaylistPositions(Selection selection, IEnumerable<double> times)
    {
        var (disc, _) = Read(selection.Source);
        using (disc)
        {
            var clip = selection.Playlist.AnalysisClip;
            string path = disc.ResolveClip(clip.Id);
            double start = clip.InTicks / 45000d;
            double length = Math.Max(0, clip.Duration / 45000d - 0.001);
            return times.Select(seconds => new CropSample(path, start + Math.Clamp(seconds, 0, length))).ToArray();
        }
    }

    internal static IReadOnlyList<CropSample> PrepareCropSamples(Selection selection, int quality, CancellationToken token)
    {
        var (disc, _) = Read(selection.Source);
        using (disc)
        {
            int count = quality switch { 0 => 10, 2 => 60, _ => 30 };
            var clip = selection.Playlist.AnalysisClip;
            string path = disc.ResolveClip(clip.Id);
            double start = clip.InTicks / 45000d;
            double total = clip.Duration / 45000d;
            var samples = new List<CropSample>(count);
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                samples.Add(new(path, start + total * (0.10 + i * (0.80 / (count - 1)))));
            }
            return samples;
        }
    }

    internal static bool IsBluRayInput(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string full = Path.GetFullPath(path);
            if (SelectedClips.ContainsKey(full)) return true;
            if (File.Exists(full) && Path.GetExtension(full).Equals(".iso", StringComparison.OrdinalIgnoreCase)) return true;
            string? parent = Path.GetDirectoryName(full);
            if (parent is not null && Path.GetFileName(parent).Equals("STREAM", StringComparison.OrdinalIgnoreCase))
            {
                string? bdmv = Path.GetDirectoryName(parent);
                if (bdmv is not null && Directory.Exists(Path.Combine(bdmv, "PLAYLIST"))) return true;
            }
            return FindBdmv(full) is not null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { return false; }
    }

    internal static bool IsSource(string path) =>
        (File.Exists(path) && Path.GetExtension(path).Equals(".iso", StringComparison.OrdinalIgnoreCase)) ||
        FindBdmv(path) is not null;

    private static string? FindBdmv(string path)
    {
        if (File.Exists(path) && (Path.GetExtension(path).Equals(".mpls", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(path).Equals("index.bdmv", StringComparison.OrdinalIgnoreCase)))
            path = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (!Directory.Exists(path)) return null;
        string parent = Path.GetDirectoryName(path) ?? path;
        foreach (string dir in new[] { path, Path.Combine(path, "BDMV"), Path.Combine(path, "PRIVATE", "AVCHD", "BDMV"),
                     parent, Path.GetDirectoryName(parent) ?? parent })
            if (Directory.Exists(Path.Combine(dir, "PLAYLIST")) && Directory.Exists(Path.Combine(dir, "STREAM"))) return dir;
        return null;
    }

    private ArchiveFile OpenImage()
    {
        _temp ??= TempArtifactRegistry.BeginOperation();
        if (_library is null)
        {
            _library = Path.Combine(_temp.DirectoryPath, "7z.dll");
            using var embedded = typeof(BluRayPlaylists).Assembly.GetManifestResourceStream("DDVT.7z.dll")
                ?? throw new InvalidDataException("Archive library missing.");
            using var output = File.Create(_library);
            embedded.CopyTo(output);
        }
        // The ISO file stream is owned by ArchiveFile.
        var stream = File.OpenRead(_source);
        try { return new ArchiveFile(stream, SevenZipFormat.Udf, _library); }
        catch { stream.Dispose(); throw; }
    }

    internal static (BluRayPlaylists Disc, IReadOnlyList<BluRayPlaylist> Playlists) Read(string source)
    {
        string root = File.Exists(source) && Path.GetExtension(source).Equals(".iso", StringComparison.OrdinalIgnoreCase)
            ? BluRayIsoMounts.Mount(source) : source;
        var disc = new BluRayPlaylists(source, FindBdmv(root));
        if (root != source && disc._bdmv is null)
            throw new InvalidDataException(T("The Blu-ray playlist or video clip could not be read."));
        try
        {
            var lists = new List<BluRayPlaylist>();
            if (disc._bdmv is not null)
            {
                foreach (string file in Directory.EnumerateFiles(Path.Combine(disc._bdmv, "PLAYLIST")))
                    if (Path.GetExtension(file).Equals(".mpls", StringComparison.OrdinalIgnoreCase))
                        Add(lists, Path.GetFileName(file), File.ReadAllBytes(file));
            }
            else
            {
                using var archive = disc.OpenImage();
                foreach (var entry in archive.Entries)
                {
                    string name = entry.FileName.Replace('\\', '/');
                    if (entry.IsFolder || !name.Contains("/PLAYLIST/", StringComparison.OrdinalIgnoreCase) ||
                        !name.EndsWith(".mpls", StringComparison.OrdinalIgnoreCase) || entry.Size > 16 * 1024 * 1024) continue;
                    using var data = new MemoryStream();
                    entry.Extract(data, null);
                    Add(lists, Path.GetFileName(name), data.ToArray());
                }
            }
            return (disc, lists.OrderByDescending(p => p.Duration).ThenBy(p => p.Name, StringComparer.Ordinal).ToArray());
        }
        catch { disc.Dispose(); throw; }
    }

    private static void Add(List<BluRayPlaylist> lists, string name, byte[] bytes)
    {
        try
        {
            if (bytes.Length < 20 || !bytes.AsSpan(0, 4).SequenceEqual("MPLS"u8)) return;
            int pos = checked((int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(8, 4)));
            int count = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(checked(pos + 6), 2));
            pos = checked(pos + 10);
            var clips = new List<BluRayClip>();
            for (int i = 0; i < count; i++)
            {
                int length = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos, 2));
                pos += 2;
                if (length < 20 || pos > bytes.Length - length) return;
                string clip = System.Text.Encoding.ASCII.GetString(bytes, pos, 5);
                long start = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos + 12, 4));
                long end = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos + 16, 4));
                if (clip.All(char.IsAsciiDigit) && end > start) clips.Add(new(clip, start, end));
                pos += length;
            }
            if (clips.Count > 0) lists.Add(new(name, clips));
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException) { }
    }

    internal string Resolve(BluRayPlaylist playlist) => ResolveClip(playlist.MainClip);

    internal string ResolveClip(string clipId)
    {
        string filename = clipId + ".m2ts";
        if (_bdmv is not null)
        {
            string? found = Directory.EnumerateFiles(Path.Combine(_bdmv, "STREAM"))
                .FirstOrDefault(f => Path.GetFileName(f).Equals(filename, StringComparison.OrdinalIgnoreCase));
            return found ?? throw new FileNotFoundException("Blu-ray clip not found.");
        }
        using var archive = OpenImage();
        var entry = archive.Entries.FirstOrDefault(e =>
        {
            string name = e.FileName.Replace('\\', '/');
            return !e.IsFolder && name.Contains("/STREAM/", StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith("/" + filename, StringComparison.OrdinalIgnoreCase);
        }) ?? throw new FileNotFoundException("Blu-ray clip not found.");
        string output = Path.Combine(_temp!.DirectoryPath, filename);
        if (!File.Exists(output))
        {
            var drive = new DriveInfo(Path.GetPathRoot(output)!);
            if ((ulong)drive.AvailableFreeSpace < entry.Size + entry.Size / 10)
                throw new IOException("Insufficient space for Blu-ray clip extraction.");
            try
            {
                using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
                entry.Extract(stream, null);
            }
            catch { if (File.Exists(output)) File.Delete(output); throw; }
        }
        _keep = true;
        lock (SessionFiles) { if (!SessionFiles.Contains(_temp)) SessionFiles.Add(_temp); }
        return output;
    }

    public void Dispose()
    {
        if (!_keep) _temp?.Dispose();
        _temp = null;
    }
}
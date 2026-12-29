using System.Collections.Concurrent;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Session-only cache of completed, immutable extraction results.</summary>
internal static class SessionExtractionCache
{
    internal const long GB = 1_000_000_000L;
    private sealed record Entry(TempOperation Operation, string Path, long Size, DateTime Created);
    private static readonly object Gate = new();
    private static readonly Timer CleanupTimer = new(_ =>
    {
        try { lock (Gate) Trim(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }, null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.Ordinal);
    private static readonly HashSet<Entry> InUse = [];
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.Ordinal);

    internal static (long Total, long Available)? DiskSpace()
    {
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(TempArtifactRegistry.Root))!;
            var drive = new DriveInfo(root);
            return (drive.TotalSize, drive.AvailableFreeSpace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static long Reserve(long total) => Math.Min(20 * GB, Math.Max(5 * GB, total / 50));

    internal static int MaximumGb()
    {
        var disk = DiskSpace();
        return disk is null ? 0 : (int)Math.Clamp(disk.Value.Total / GB, 0, 1000);
    }

    private static void Trim(long incoming = 0)
    {
        long limit = ProcessingSettings.TempCacheEnabled ? ProcessingSettings.TempCacheGb * GB : 0;
        var disk = DiskSpace();
        long needed = disk is null ? 0 : Reserve(disk.Value.Total) + incoming;
        long size = Entries.Values.Sum(e => e.Size);
        foreach (var item in Entries.OrderBy(p => p.Value.Created).ToArray())
        {
            bool pressure = disk is not null && disk.Value.Available < needed;
            if (size + incoming <= limit && !pressure) break;
            if (InUse.Contains(item.Value)) continue;
            Entries.Remove(item.Key);
            item.Value.Operation.Dispose();
            size -= item.Value.Size;
            disk = DiskSpace();
        }
    }

    internal static void ApplySettings()
    {
        lock (Gate) Trim();
    }

    internal static async Task CopyOrCreateAsync(string source, string variant, string output,
        Func<string, CancellationToken, Task> create, CancellationToken token, bool large = false)
    {
        if (!ProcessingSettings.TempCacheEnabled)
        {
            await create(output, token);
            return;
        }
        var identity = await new MediaFileIdentityProvider().CreateAsync(source, token);
        string key = identity.FullPath.ToUpperInvariant() + "|" + identity.Length + "|" +
            identity.LastWriteTimeUtc.Ticks + "|" + identity.SampleHash + "|" + variant;
        var mutex = Locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await mutex.WaitAsync(token);
        Entry? entry = null;
        try
        {
            lock (Gate)
            {
                Trim();
                if (Entries.TryGetValue(key, out var existing) && File.Exists(existing.Path))
                { entry = existing; InUse.Add(existing); }
                else Entries.Remove(key);
            }
            if (entry is null)
            {
                long estimate = large ? identity.Length : 0;
                var disk = DiskSpace();
                lock (Gate) Trim(estimate);
                disk = DiskSpace();
                // If caching would exceed the budget or free space, use the normal operation path.
                if (estimate > ProcessingSettings.TempCacheGb * GB ||
                    disk is not null && disk.Value.Available < Reserve(disk.Value.Total) + estimate)
                {
                    await create(output, token);
                    return;
                }
                var operation = TempArtifactRegistry.BeginOperation();
                string cached = Path.Combine(operation.DirectoryPath, "artifact" + Path.GetExtension(output));
                try
                {
                    await create(cached, token);
                    token.ThrowIfCancellationRequested();
                    if (identity != await new MediaFileIdentityProvider().CreateAsync(source, token))
                        throw new IOException(T("The media file changed during analysis."));
                    long size = new FileInfo(cached).Length;
                    if (size == 0) throw new IOException("Empty extraction output.");
                    entry = new(operation, cached, size, DateTime.UtcNow);
                    lock (Gate) { Entries[key] = entry; InUse.Add(entry); }
                }
                catch { operation.Dispose(); throw; }
            }
            // Consumers own their output and may move or modify it.
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            await using var from = new FileStream(entry.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using var to = new FileStream(output, FileMode.Create, FileAccess.Write, FileShare.None,
                1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            try { await from.CopyToAsync(to, token); }
            catch { to.Close(); TempArtifactRegistry.DeleteFile(output); throw; }
        }
        finally
        {
            lock (Gate) { if (entry is not null) InUse.Remove(entry); Trim(); }
            mutex.Release();
        }
    }
}

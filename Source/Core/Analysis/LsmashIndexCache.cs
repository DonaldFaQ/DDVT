using DDVT.Toolset.Core.Processes;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Session-owned L-SMASH index directories, isolated by source and stream.</summary>
internal static class LsmashIndexCache
{
    private sealed class Entry(TempOperation temp)
    {
        internal TempOperation Temp { get; } = temp;
        internal int Users;
        internal bool RemoveWhenUnused;
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);

    internal static string SourceKey(string source)
    {
        var file = new FileInfo(source);
        return file.FullName + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks;
    }

    internal static Lease Acquire(string source, int? stream, string purpose)
    {
        string key = SourceKey(source) + "|" + stream + "|" + purpose;
        lock (Gate)
        {
            if (!Entries.TryGetValue(key, out var entry))
                Entries[key] = entry = new Entry(TempArtifactRegistry.BeginOperation());
            entry.Users++;
            return new Lease(key, Path.Combine(entry.Temp.DirectoryPath, "source.lwi"));
        }
    }

    internal static void Invalidate(string sourceKey)
    {
        lock (Gate)
        {
            foreach (string key in Entries.Keys.Where(k => k.StartsWith(sourceKey + "|", StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                var entry = Entries[key];
                entry.RemoveWhenUnused = true;
                if (entry.Users == 0)
                {
                    Entries.Remove(key);
                    entry.Temp.Dispose();
                }
            }
        }
    }

    internal sealed class Lease(string key, string path) : IDisposable
    {
        private bool _released;
        internal string Path { get; } = path;
        internal void Release(bool sourceChanged)
        {
            lock (Gate)
            {
                if (_released) return;
                _released = true;
                if (!Entries.TryGetValue(key, out var entry)) return;
                entry.RemoveWhenUnused |= sourceChanged;
                if (--entry.Users == 0 && entry.RemoveWhenUnused)
                {
                    Entries.Remove(key);
                    entry.Temp.Dispose();
                }
            }
        }
        public void Dispose() => Release(false);
    }
}


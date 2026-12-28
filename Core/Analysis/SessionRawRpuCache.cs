using DDVT.Toolset.Core.Processes;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Keeps extracted raw HEVC RPUs available until DDVT exits.</summary>
internal static class SessionRawRpuCache
{
    internal sealed record Entry(string? Path, string Error);
    private sealed record Work(MediaFileIdentity Source, Task<Entry> Task);
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Work> WorkByPath = new(StringComparer.OrdinalIgnoreCase);
    private static readonly MediaFileIdentityProvider Identity = new();

    internal static async Task<Entry> GetOrExtractAsync(string path, string dovi, ProcessRunner runner, CancellationToken token)
    {
        var source = await Identity.CreateAsync(path, token);
        Task<Entry> task;
        lock (Gate)
        {
            if (WorkByPath.TryGetValue(source.FullPath, out var work) && work.Source == source)
                task = work.Task;
            else
            {
                task = ExtractAsync(source, dovi, runner);
                WorkByPath[source.FullPath] = new(source, task);
            }
        }
        try
        {
            var entry = await task.WaitAsync(token);
            if (entry.Path is null) RemoveFailed(source, task);
            return entry;
        }
        catch when (task.IsFaulted || task.IsCanceled)
        {
            RemoveFailed(source, task);
            throw;
        }
    }

    private static void RemoveFailed(MediaFileIdentity source, Task<Entry> task)
    {
        lock (Gate)
            if (WorkByPath.TryGetValue(source.FullPath, out var work) && work.Task == task)
                WorkByPath.Remove(source.FullPath);
    }

    private static async Task<Entry> ExtractAsync(MediaFileIdentity source, string dovi, ProcessRunner runner)
    {
        // RAW HEVC has no reliable Dolby Vision tag. A missing RPU is expected during this probe.
        using var quietProbe = runner.SuppressLogging(includeDebug: true);
        var operation = TempArtifactRegistry.BeginOperation();
        string output = Path.Combine(operation.DirectoryPath, "source-rpu.bin");
        try
        {
            var result = await runner.RunAsync(dovi, ["extract-rpu", "-o", output, source.FullPath],
                operation.DirectoryPath, CancellationToken.None, captureTerminal: true);
            if (result.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
            {
                operation.Dispose();
                return new(null, result.StandardError);
            }
            if (source != await Identity.CreateAsync(source.FullPath))
                throw new IOException(T("Source changed during analysis."));
            // The registered directory is removed by CleanupAll on application exit.
            return new(output, string.Empty);
        }
        catch { operation.Dispose(); throw; }
    }

    internal static async Task<string?> FindAsync(string path, CancellationToken token)
    {
        string fullPath = Path.GetFullPath(path);
        Work? work;
        lock (Gate) WorkByPath.TryGetValue(fullPath, out work);
        if (work is null || await Identity.CreateAsync(fullPath, token) != work.Source) return null;
        var entry = await work.Task.WaitAsync(token);
        return entry.Path is { } cached && File.Exists(cached) && new FileInfo(cached).Length > 0 ? cached : null;
    }
}
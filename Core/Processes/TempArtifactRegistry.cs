using System.Collections.Concurrent;
using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset.Core.Processes;

public static class TempArtifactRegistry
{
    private static readonly ConcurrentDictionary<string, byte> Paths = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string ExecutableDirectory =
        Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty) is { Length: > 0 } directory
            ? Path.GetFullPath(directory)
            : AppContext.BaseDirectory;
        public static string Root
    {
        get
        {
            string? configured = AppSettings.LoadModule("Options")["Temp"]?.ToString();
            try
            {
                if (!string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured))
                    return Path.GetFullPath(configured);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
            return Path.Combine(ExecutableDirectory, "temp");
        }
    }
    private static readonly long StartTicks = Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryW(string path, IntPtr securityAttributes);

    public static void Initialize()
    {
        Directory.CreateDirectory(Root);
        foreach (var dir in Directory.EnumerateDirectories(Root, "DDVT-tmp-*"))
        {
            if (!Regex.IsMatch(Path.GetFileName(dir), @"^DDVT-tmp-(?:[A-Za-z0-9]{8}|[A-Fa-f0-9]{32})$") ||
                (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
            try
            {
                var owner = JsonSerializer.Deserialize<long[]>(File.ReadAllText(Path.Combine(dir, ".owner")));
                if (owner is not { Length: 2 }) continue;
                bool alive;
                try { using var process = Process.GetProcessById((int)owner[0]); alive = process.StartTime.ToUniversalTime().Ticks == owner[1]; }
                catch (ArgumentException) { alive = false; }
                catch (InvalidOperationException) { alive = false; }
                if (!alive) DeleteDirectory(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
    }

    public static TempOperation BeginOperation()
    {
        Directory.CreateDirectory(Root);
        string dir;
        while (true)
        {
            dir = Path.Combine(Root, "DDVT-tmp-" + Guid.NewGuid().ToString("N"));
            // Reserve the directory atomically, even across simultaneous processes.
            if (CreateDirectoryW(dir, IntPtr.Zero)) break;
            int error = Marshal.GetLastWin32Error();
            if (error is 80 or 183) continue;
            throw new IOException(new Win32Exception(error).Message);
        }
        Track(dir);
        try { File.WriteAllText(Path.Combine(dir, ".owner"), JsonSerializer.Serialize(new long[] { Environment.ProcessId, StartTicks })); }
        catch { DeleteDirectory(dir); throw; }
        return new TempOperation(dir);
    }

    internal static void PreserveDirectory(string path)
    {
        string owner = Path.Combine(path, ".owner");
        if (File.Exists(owner)) File.Move(owner, Path.Combine(path, ".preserved"));
        Paths.TryRemove(path, out _);
    }

    public static string Track(string path) { Paths[Path.GetFullPath(path)] = 0; return path; }
    public static void DeleteFile(string? path)
    {
        if (path is null) return;
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                Paths.TryRemove(Path.GetFullPath(path), out _);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < 9) Thread.Sleep(100);
            }
        }
    }
    internal static void DeleteDirectory(string path)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (!Directory.Exists(path)) { Paths.TryRemove(path, out _); return; }
                // Keep the ownership marker until all other entries are gone.
                // A failed recursive delete must remain recoverable on the next launch.
                string owner = Path.Combine(path, ".owner");
                foreach (string entry in Directory.EnumerateFileSystemEntries(path))
                {
                    if (string.Equals(entry, owner, StringComparison.OrdinalIgnoreCase)) continue;
                    DeleteEntryWithoutFollowingLinks(entry);
                }
                string? ownerData = File.Exists(owner) ? File.ReadAllText(owner) : null;
                if (ownerData is not null) File.Delete(owner);
                try { Directory.Delete(path, false); }
                catch
                {
                    if (ownerData is not null && Directory.Exists(path))
                        try { File.WriteAllText(owner, ownerData); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    throw;
                }
                Paths.TryRemove(path, out _);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < 9) Thread.Sleep(100);
                else System.Diagnostics.Debug.WriteLine("Temp cleanup deferred: " + path + " · " + ex.Message);
            }
        }
    }

    private static void DeleteEntryWithoutFollowingLinks(string path)
    {
        var attributes = File.GetAttributes(path);
        bool directory = (attributes & FileAttributes.Directory) != 0;
        if (directory)
        {
            if ((attributes & FileAttributes.ReparsePoint) == 0)
                foreach (string child in Directory.EnumerateFileSystemEntries(path))
                    DeleteEntryWithoutFollowingLinks(child);
            Directory.Delete(path, false);
        }
        else
        {
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            File.Delete(path);
        }
    }
    public static void CleanupAll()
    {
        foreach (var path in Paths.Keys.OrderByDescending(x => x.Length))
        {
            if (Directory.Exists(path)) DeleteDirectory(path);
            else DeleteFile(path);
        }
        // Failed deletions stay registered and retain their owner marker for recovery.
    }
}

public sealed class TempOperation(string directoryPath) : IDisposable
{
    public string DirectoryPath { get; } = directoryPath;
    private bool _preserved;
    public void Preserve() { TempArtifactRegistry.PreserveDirectory(DirectoryPath); _preserved = true; }
    public void Dispose() { if (!_preserved) TempArtifactRegistry.DeleteDirectory(DirectoryPath); }
}

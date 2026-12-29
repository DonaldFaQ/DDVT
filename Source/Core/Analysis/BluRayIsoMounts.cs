using System.Diagnostics;
using System.Text;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Owns only the read-only ISO mounts created by this process.</summary>
internal static class BluRayIsoMounts
{
    private static readonly object Gate = new();
    private static CancellationTokenSource MountCancellation = new();
    private static readonly Dictionary<string, int> Users = new(StringComparer.OrdinalIgnoreCase);
    internal sealed class Lease(string path, Action? release = null) : IDisposable
    {
        private Action? _release = release;
        internal string Path { get; } = path;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
    internal static bool IsRememberedIso(string path) =>
        BluRayPlaylists.GetSelection(path) is { } selection &&
        System.IO.Path.GetExtension(selection.Source).Equals(".iso", StringComparison.OrdinalIgnoreCase) && File.Exists(selection.Source);
    internal static bool CanAccess(string path) => File.Exists(path) || IsRememberedIso(path);
    internal static bool IsOwnedMountFor(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string source = BluRayPlaylists.GetSelection(path)?.Source ?? path.Trim().Trim('"');
        if (!System.IO.Path.GetExtension(source).Equals(".iso", StringComparison.OrdinalIgnoreCase)) return false;
        string fullPath;
        try { fullPath = System.IO.Path.GetFullPath(source); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
        lock (Gate) return Mounts.TryGetValue(fullPath, out var mount) && mount.Owned;
    }
    internal static bool IsMissingIso(string path) =>
        BluRayPlaylists.GetSelection(path) is { } selection &&
        System.IO.Path.GetExtension(selection.Source).Equals(".iso", StringComparison.OrdinalIgnoreCase) && !File.Exists(selection.Source);
    internal static Lease Acquire(string path)
    {
        var selection = BluRayPlaylists.GetSelection(path);
        if (selection is not null && System.IO.Path.GetExtension(selection.Source).Equals(".iso", StringComparison.OrdinalIgnoreCase))
        {
            var lease = AcquireIso(selection.Source);
            try
            {
                string clip = System.IO.Path.Combine(lease.Path, "BDMV", "STREAM", System.IO.Path.GetFileName(path));
                if (!File.Exists(clip)) throw new FileNotFoundException(T("The Blu-ray playlist or video clip could not be read."), clip);
                BluRayPlaylists.MarkClip(clip, selection.Source, selection.Playlist);
                return new Lease(clip, lease.Dispose);
            }
            catch { lease.Dispose(); throw; }
        }
        return new Lease(path);
    }
    internal static Lease AcquireIso(string source)
    {
        if (!System.IO.Path.GetExtension(source).Equals(".iso", StringComparison.OrdinalIgnoreCase)) return new Lease(source);
        source = System.IO.Path.GetFullPath(source);
        lock (Gate)
        {
            string root = Mount(source);
            Users[source] = Users.GetValueOrDefault(source) + 1;
            return new Lease(root, () => Release(source));
        }
    }
    private static void Release(string source)
    {
        lock (Gate)
        {
            if (!Users.TryGetValue(source, out int count)) return;
            if (count > 1) { Users[source] = count - 1; return; }
            Users.Remove(source);
            ScheduleRelease(source);
        }
    }
    private static void ScheduleRelease(string source)
    {
        _ = Task.Run(async () =>
        {
            // Allow the playlist selection to hand the mount to the initial analysis.
            await Task.Delay(500);
            lock (Gate)
            {
                if (Users.ContainsKey(source) || !Mounts.TryGetValue(source, out var mount)) return;
                if (mount.Owned)
                {
                    try { Run(DismountScript, source); }
                    catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { return; }
                }
                Mounts.Remove(source);
                Changed?.Invoke();
            }
        });
    }
    internal static event Action? Changed;
    internal static bool HasOwnedMounts { get { lock (Gate) return Mounts.Values.Any(m => m.Owned); } }
    internal static CancellationToken TokenForArguments(IEnumerable<string> arguments)
    {
        lock (Gate)
            return Mounts.Values.Any(m => m.Owned && arguments.Any(a => a.Contains(m.Root, StringComparison.OrdinalIgnoreCase)))
                ? MountCancellation.Token : CancellationToken.None;
    }
    private static readonly Dictionary<string, (string Root, bool Owned)> Mounts = new(StringComparer.OrdinalIgnoreCase);
    private const string MountScript = """
        $ErrorActionPreference = 'Stop'
        $image = Get-DiskImage -ImagePath $env:DDVT_ISO
        $owned = $false
        if (!$image.Attached) {
            $image = Mount-DiskImage -ImagePath $env:DDVT_ISO -NoDriveLetter -PassThru
            $owned = $true
        }
        try {
            $volume = $null
            for ($i = 0; $i -lt 20 -and !$volume; $i++) {
                $volume = Get-Volume -DiskImage $image -ErrorAction SilentlyContinue | Where-Object { $_.Path } | Select-Object -First 1
                if (!$volume) { Start-Sleep -Milliseconds 250 }
            }
            if (!$volume) { throw 'No volume path was found for the ISO.' }
            [Console]::WriteLine(('{0}|{1}' -f [int]$owned, $volume.Path))
        } catch {
            if ($owned) { Dismount-DiskImage -ImagePath $env:DDVT_ISO -ErrorAction SilentlyContinue }
            throw
        }
        """;
    private const string DismountScript = """
        $ErrorActionPreference = 'Stop'
        Dismount-DiskImage -ImagePath $env:DDVT_ISO | Out-Null
        """;

    private static string Run(string script, string path)
    {
        string exe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-EncodedCommand");
        start.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
        start.Environment["DDVT_ISO"] = path;
        using var process = Process.Start(start) ?? throw new IOException(T("The Blu-ray playlist or video clip could not be read."));
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        string result = output.GetAwaiter().GetResult();
        string detail = error.GetAwaiter().GetResult();
        if (process.ExitCode != 0) throw new IOException(T("The Blu-ray playlist or video clip could not be read.") + " " + detail.Trim());
        return result.Trim();
    }

    internal static string Mount(string path)
    {
        path = Path.GetFullPath(path);
        lock (Gate)
        {
            if (Mounts.TryGetValue(path, out var existing) && Directory.Exists(existing.Root)) return existing.Root;
            string[] parts = Run(MountScript, path).Split('|');
            if (parts.Length != 2 || !parts[1].StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase) ||
                !parts[1].EndsWith(@"\", StringComparison.Ordinal))
                throw new IOException(T("The Blu-ray playlist or video clip could not be read."));
            string root = parts[1];
            Mounts[path] = (root, parts[0] == "1");
            Changed?.Invoke();
            ScheduleRelease(path);
            return root;
        }
    }

    internal static void Shutdown()
    {
        lock (Gate)
        {
            MountCancellation.Cancel();
            foreach (var (path, mount) in Mounts)
            {
                if (!mount.Owned) continue;
                try { Run(DismountScript, path); }
                catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
            Mounts.Clear();
            Users.Clear();
            MountCancellation.Dispose();
            MountCancellation = new();
            Changed?.Invoke();
        }
    }
}

using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

internal static class DdvtReleaseUpdater
{
    internal sealed record Release(Version Version, Uri Archive, string Sha256);
    internal const string Repository = "DonaldFaQ/DDVT";
    private static readonly HttpClient Http = CreateClient();
    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DDVT-Toolset/" + DdvtVersion.Display);
        return client;
    }

    internal static async Task<Release?> CheckAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var release = await GitHubReleasePage.LatestAsync(Http, Repository, timeout.Token);
        if (!Version.TryParse(release.Tag.TrimStart('v', 'V'), out var version)) return null;
        var current = DdvtVersion.Value;
        static Version Normal(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        if (Normal(version) <= Normal(current)) return null;
        foreach (var asset in release.Assets)
        {
            if (!Regex.IsMatch(asset.Name, @"^DDVT-Toolset-[0-9.]+-win-x64\.zip$", RegexOptions.IgnoreCase)) continue;
            if (asset.Sha256 is not string hash || !Regex.IsMatch(hash, @"^[a-fA-F0-9]{64}$")) continue;
            return new(version, asset.Url, hash);
        }
        return null;
    }
    internal static async Task<string> StageAsync(Release release, IProgress<UpdateProgress> progress)
    {
        string stage = Path.Combine(Path.GetTempPath(), "DDVT-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            string zip = Path.Combine(stage, "release.zip");
            await UpdateTransfer.DownloadAsync(Http, release.Archive, zip, progress, CancellationToken.None);
            progress.Report(new(true));
            await using (var stream = File.OpenRead(zip))
                if (!Convert.ToHexString(await SHA256.HashDataAsync(stream)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Release checksum mismatch.");
            string payload = Path.Combine(stage, "payload");
            using (var archive = ZipFile.OpenRead(zip))
            {
                long total = 0;
                foreach (var entry in archive.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    if (name.StartsWith('/') || name.Split('/').Any(p => p == ".." || p.Contains(':')) ||
                        ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                        throw new InvalidDataException("Invalid release path.");
                    total = checked(total + entry.Length);
                    if (total > 20L * 1024 * 1024 * 1024) throw new InvalidDataException("Release is too large.");
                }
            }
            payload = await EmbeddedArchive.ExtractWithFallbackAsync(zip, stage, payload,
                CancellationToken.None, SevenZipExtractor.SevenZipFormat.Zip, progress);
            string[] executables = Directory.GetFiles(payload, "DDVT-Toolset.exe", SearchOption.AllDirectories);
            if (executables.Length != 1) throw new InvalidDataException("Release executable missing or ambiguous.");
            string source = Path.GetDirectoryName(executables[0])!;
            if (!Directory.Exists(Path.Combine(source, "languages")))
                throw new InvalidDataException("Release language files missing.");
            using (var file = File.OpenRead(executables[0]))
                if (file.ReadByte() != 'M' || file.ReadByte() != 'Z') throw new InvalidDataException("Invalid executable.");
            using var script = Assembly.GetExecutingAssembly().GetManifestResourceStream("DDVT.ApplyUpdate.ps1")
                ?? throw new IOException("Update helper missing.");
            using (var output = File.Create(Path.Combine(stage, "ApplyUpdate.ps1"))) await script.CopyToAsync(output);
            File.WriteAllText(Path.Combine(stage, "manifest.json"), JsonSerializer.Serialize(new
            {
                Source = source, Target = Path.GetDirectoryName(Environment.ProcessPath)!,
                Pid = Environment.ProcessId, Version = release.Version.ToString()
            }));
            return stage;
        }
        catch
        {
            try { Directory.Delete(stage, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    internal static void LaunchHelper(string stage)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        { UseShellExecute = false, CreateNoWindow = true };
        foreach (string arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(stage, "ApplyUpdate.ps1") })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Update helper could not be started.");
    }
}

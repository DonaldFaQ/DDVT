using DDVT.Toolset.Core.Processes;
using System.IO;
using System.Net.Http;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DDVT.Toolset.Core.Tools;

public static class MkvToolNixUpdater
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly Uri Downloads = new("https://mkvtoolnix.download/downloads.html");

    public sealed record Release(Version Version, Uri Archive, string Sha256);

    public static string TargetDirectory(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured))
            return Path.GetFullPath(configured);
        return new ToolLocator().ToolsRoot;
    }

    public static Version? InstalledVersion(string directory)
    {
        try
        {
            string file = Path.Combine(directory, "mkvmerge.exe");
            if (!File.Exists(file) || !File.Exists(Path.Combine(directory, "mkvextract.exe"))) return null;
            var info = FileVersionInfo.GetVersionInfo(file);
            return ParseVersion(info.ProductVersion) ?? ParseVersion(info.FileVersion);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static Version? ParseVersion(string? text)
    {
        var match = Regex.Match(text ?? "", @"\d+\.\d+(?:\.\d+)?");
        return match.Success && Version.TryParse(match.Value, out var version) ? version : null;
    }

    private static Version Comparable(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static bool IsNewer(Version remote, Version local) => Comparable(remote) > Comparable(local);

    public static async Task<Release> CheckAsync(CancellationToken token)
    {
        string html = await Http.GetStringAsync(Downloads, token);
        var match = Regex.Match(html, @"href=""(?<path>windows/releases/(?<version>\d+\.\d+(?:\.\d+)?)/mkvtoolnix-64-bit-\k<version>\.7z)""[\s\S]{0,1800}?data-checksum=""(?<hash>[a-fA-F0-9]{64})""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        if (!match.Success || !Version.TryParse(match.Groups["version"].Value, out var version))
            throw new InvalidDataException("Official portable release information could not be read.");
        return new Release(version, new Uri(Downloads, match.Groups["path"].Value), match.Groups["hash"].Value);
    }

    public static async Task InstallAsync(Release release, string target, bool toolsOnly, CancellationToken token, IProgress<UpdateProgress>? progress = null)
    {
        using var tempOperation = TempArtifactRegistry.BeginOperation();
        string work = tempOperation.DirectoryPath;
        bool keepBackup = false;
        try
        {
            string archive = Path.Combine(work, "release.7z");
            await UpdateTransfer.DownloadAsync(Http, release.Archive, archive, progress, token, response =>
            {
                if (response.RequestMessage?.RequestUri?.Host != Downloads.Host)
                    throw new IOException("Unexpected download location.");
            });
            progress?.Report(new(true));
            await using (var input = File.OpenRead(archive))
            {
                string hash = Convert.ToHexString(await SHA256.HashDataAsync(input, token));
                if (!hash.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Download checksum does not match.");
            }
            string extracted = await EmbeddedArchive.ExtractWithFallbackAsync(archive, work,
                Path.Combine(work, "extracted"), token, SevenZipExtractor.SevenZipFormat.SevenZip, progress);
            string root = Path.Combine(extracted, "mkvtoolnix");
            foreach (string required in new[] { "mkvmerge.exe", "mkvextract.exe" })
                if (!File.Exists(Path.Combine(root, required))) throw new InvalidDataException("Required tool missing.");
            var files = toolsOnly
                ? new[] { Path.Combine(root, "mkvmerge.exe"), Path.Combine(root, "mkvextract.exe") }
                : Directory.GetFiles(root, "*", SearchOption.AllDirectories);
            Directory.CreateDirectory(target);
            ToolBackup.Install("MKVToolNix", files.Select(file =>
                (file, Path.Combine(target, Path.GetRelativePath(root, file)))));
        }
        finally
        {
            try { if (!keepBackup) Directory.Delete(work, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

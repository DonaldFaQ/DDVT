using System.Diagnostics;
using System.Net.Http;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Media;

namespace DDVT.Toolset.Core.Tools;

internal static class MediaInfoToolUpdates
{
    private static readonly Uri DownloadPage = new("https://mediaarea.net/en/MediaInfo/Download/Windows");

    internal static string? InstalledVersion(string? path)
    {
        if (path is null || !File.Exists(path)) return null;
        try
        {
            var version = FileVersionInfo.GetVersionInfo(path);
            return version.FileMajorPart > 0
                ? $"{version.FileMajorPart}.{version.FileMinorPart}.{version.FileBuildPart}"
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static async Task<ToolUpdates.Release> CheckAsync(HttpClient client, CancellationToken token)
    {
        string page = await client.GetStringAsync(DownloadPage, token);
        var match = Regex.Match(page,
            @"(?:https:)?//mediaarea\.net/download/binary/libmediainfo0/(?<v>\d+\.\d+(?:\.\d+)?)/MediaInfo_DLL_\k<v>_Windows_x64_WithoutInstaller\.zip",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        if (!match.Success) throw new InvalidDataException("Official x64 MediaInfo DLL release not found.");
        return new(match.Groups["v"].Value, new Uri("https:" + match.Value.Replace("https:", "", StringComparison.OrdinalIgnoreCase)),
            null, ".zip");
    }

    internal static async Task InstallAsync(HttpClient client, ToolUpdates.Release release, string target,
        CancellationToken token, IProgress<UpdateProgress>? progress)
    {
        if (release.Archive.Scheme != Uri.UriSchemeHttps || release.Archive.Host != "mediaarea.net")
            throw new InvalidDataException("Unexpected MediaInfo download location.");
        using var temp = TempArtifactRegistry.BeginOperation();
        string archive = Path.Combine(temp.DirectoryPath, "release.zip");
        await UpdateTransfer.DownloadAsync(client, release.Archive, archive, progress, token, response =>
        {
            if (response.RequestMessage?.RequestUri?.Host != "mediaarea.net")
                throw new IOException("Unexpected MediaInfo download location.");
        });
        progress?.Report(new(true));
        string extracted = await EmbeddedArchive.ExtractWithFallbackAsync(archive, temp.DirectoryPath,
            Path.Combine(temp.DirectoryPath, "extracted"), token, progress: progress);
        string[] candidates = Directory.GetFiles(extracted, "MediaInfo.dll", SearchOption.AllDirectories);
        if (candidates.Length != 1) throw new InvalidDataException("MediaInfo DLL missing or ambiguous.");
        string dll = candidates[0];
        using (var stream = File.OpenRead(dll))
        using (var pe = new PEReader(stream))
            if (pe.PEHeaders.CoffHeader.Machine != Machine.Amd64)
                throw new InvalidDataException("MediaInfo DLL is not x64.");
        string? installed = InstalledVersion(dll);
        if (installed is null || ToolUpdates.Newer(release.Version, installed) || ToolUpdates.Newer(installed, release.Version))
            throw new InvalidDataException("MediaInfo DLL version does not match the release.");
        ToolBackup.Install("MediaInfo", [(dll, Path.Combine(target, "MediaInfo.dll"))]);
        if (MediaInfoReportLanguage.SelectedCode is { } language)
        {
            try { await MediaInfoReportLanguage.EnsureAsync(language, release.Version, token); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
            {
                // Retry the selected translation when the report is next opened.
            }
        }
    }
}

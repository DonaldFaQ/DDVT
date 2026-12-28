using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Settings;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DDVT.Toolset.Core.Tools;

internal static class ToolUpdates
{
    internal sealed record Tool(string Name, string Exe, string[] Files);
    internal sealed record Release(string Version, Uri Archive, string? Sha256, string Extension, string? GitBlob = null);
    internal static readonly Tool[] All =
    [
        new("MediaInfo", "MediaInfo.dll", ["MediaInfo.dll"]),
        new(AviSynthToolUpdates.Avi, "AviSynth.dll", ["AviSynth.dll"]),
        new(AviSynthToolUpdates.Lsmash, "LSMASHSource.dll", ["LSMASHSource.dll"]),
        new("dovi_tool", "dovi_tool.exe", ["dovi_tool.exe"]),
        new("hdr10plus_tool", "hdr10plus_tool.exe", ["hdr10plus_tool.exe"]),
        new("HDR-Analyze", "hdr_analyzer_mvp.exe", ["hdr_analyzer_mvp.exe"]),
        new("FFmpeg", "ffmpeg.exe", ["ffmpeg.exe", "ffprobe.exe"]),
        new("CM Analyze", "cm_analyze.exe", ["cm_analyze.exe"]),
        new("Metafier", "metafier.exe", ["metafier.exe"]),
        new("MP4Muxer", "mp4muxer.exe", ["mp4muxer.exe"]),
        new("MP4Box", "MP4Box.exe", ["MP4Box.exe"])
    ];
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Mp4MuxerVersions = new();
    private static readonly HttpClient Http = CreateClient();
    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DDVT-Toolset/" + DDVT.Toolset.DdvtVersion.Display);
        return client;
    }

    internal static async Task<string?> InstalledAsync(string? path, string name, CancellationToken token)
    {
        if (name == "MediaInfo") return MediaInfoToolUpdates.InstalledVersion(path);
        if (AviSynthToolUpdates.IsLibrary(name)) return AviSynthToolUpdates.InstalledVersion(name, path);
        if (path is null) return null;
        if (name == "FFmpeg" && !File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "ffprobe.exe"))) return null;
        try
        {
            var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(name == "MP4Box" ? "-version" : name == "MP4Muxer" ? "--version" : name == "FFmpeg" ? "-version" : name is "CM Analyze" or "Metafier" ? "-v" : "--version");
            using var process = Process.Start(start);
            if (process is null) return null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { if (!process.HasExited) process.Kill(); throw; }
            string text = (await stdout) + " " + (await stderr);
            var match = name == "Metafier"
                ? Regex.Match(text, @"Metafier application version\s+(?<v>\d+\.\d+\.\d+)", RegexOptions.IgnoreCase)
                : name == "CM Analyze"
                ? Regex.Match(text, @"cm_analyze\s+(?:version:\s*)?(?<v>\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)", RegexOptions.IgnoreCase)
                : Regex.Match(text, @"\d+\.\d+(?:\.\d+)?");
            if (name is "CM Analyze" or "Metafier" && match.Success) return match.Groups["v"].Value;
            return match.Success ? match.Value : null;
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }

    internal static string Mp4BoxMode => AppSettings.LoadModule("Options")["Mp4BoxBuildMode"]?.ToString() == "Static" ? "Static" : "Package";
    internal static string InstalledMp4BoxMode => AppSettings.LoadModule("Options")["Mp4BoxInstalledMode"]?.ToString() == "Static" ? "Static" : "Package";
    internal static string? DetectMp4BoxMode(string? path)
    {
        if (path is null) return null;
        try
        {
            using var stream = File.OpenRead(path);
            using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
            var directory = pe.PEHeaders.PEHeader?.ImportTableDirectory;
            if (directory is null || directory.Value.RelativeVirtualAddress == 0) return null;
            var imports = pe.GetSectionData(directory.Value.RelativeVirtualAddress).GetReader();
            while (imports.RemainingBytes >= 20)
            {
                int original = imports.ReadInt32();
                int time = imports.ReadInt32();
                int forward = imports.ReadInt32();
                int nameRva = imports.ReadInt32();
                int thunk = imports.ReadInt32();
                if (original == 0 && time == 0 && forward == 0 && nameRva == 0 && thunk == 0) break;
                if (nameRva <= 0) return null;
                var nameReader = pe.GetSectionData(nameRva).GetReader();
                var name = new System.Text.StringBuilder();
                while (nameReader.RemainingBytes > 0 && name.Length < 260)
                {
                    byte b = nameReader.ReadByte();
                    if (b == 0) break;
                    name.Append((char)b);
                }
                if (name.ToString().Contains("gpac", StringComparison.OrdinalIgnoreCase) &&
                    name.ToString().EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return "Package";
            }
            return "Static";
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or ArgumentOutOfRangeException or UnauthorizedAccessException)
        { return null; }
    }
    internal static async Task<Release> CheckAsync(string name, CancellationToken token)
    {
        if (name == "MediaInfo") return await MediaInfoToolUpdates.CheckAsync(Http, token);
        if (AviSynthToolUpdates.IsLibrary(name)) return await AviSynthToolUpdates.CheckAsync(Http, name, token);
        if (name == "MP4Box" && Mp4BoxMode == "Package")
        {
            string html = await Http.GetStringAsync("https://gpac.io/downloads/gpac-nightly-builds/", token);
            var match = Regex.Match(html, @"https://download\.tsi\.telecom-paristech\.fr/gpac/release/(?<v>\d+\.\d+(?:\.\d+)?)/gpac-[A-Za-z0-9.-]+-master-x64\.exe", RegexOptions.IgnoreCase);
            if (!match.Success) throw new InvalidDataException("GPAC stable Windows release not found.");
            return new(match.Groups["v"].Value, new Uri(match.Value), null, ".gpac-nsis");
        }
        if (name == "MP4Box")
        {
            using var response = await Http.GetAsync("https://github.com/gpac/gpac/releases/latest", HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            string tag = response.RequestMessage?.RequestUri?.Segments.Last().Trim('/') ?? "";
            var match = Regex.Match(tag, @"^v(?<v>\d+\.\d+)(?:\.\d+)?$");
            if (!match.Success) throw new InvalidDataException("GPAC stable release not found.");
            return new(match.Groups["v"].Value, new Uri($"https://github.com/gpac/gpac/archive/refs/tags/{tag}.zip"), null, ".gpac-src");
        }
        if (name == "MP4Muxer")
        {
            using var response = await Http.GetAsync("https://api.github.com/repos/DolbyLaboratories/dlb_mp4base/contents/bin/mp4muxer.exe", token);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            var root = json.RootElement;
            string sha = root.GetProperty("sha").GetString()!;
            if (!Regex.IsMatch(sha, "^[a-f0-9]{40}$")) throw new InvalidDataException();
            var url = new Uri("https://raw.githubusercontent.com/DolbyLaboratories/dlb_mp4base/master/bin/mp4muxer.exe");
            if (!Mp4MuxerVersions.TryGetValue(sha, out string? version))
            {
                byte[] bytes = await Http.GetByteArrayAsync(url, token);
                byte[] header = System.Text.Encoding.ASCII.GetBytes("blob " + bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\0");
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
                hash.AppendData(header);
                hash.AppendData(bytes);
                if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(sha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Checksum mismatch.");
                var matches = Regex.Matches(System.Text.Encoding.ASCII.GetString(bytes), @"(?<![A-Za-z0-9])v(\d+\.\d+\.\d+)(?!\d)");
                var versions = matches.Select(m => m.Groups[1].Value).Distinct().ToArray();
                if (versions.Length != 1) throw new InvalidDataException("MP4Muxer version could not be determined.");
                version = versions[0];
                Mp4MuxerVersions[sha] = version;
            }
            return new(version, url, null, ".exe", sha);
        }
        if (name == "HDR-Analyze")
        {
            var release = await GitHubReleasePage.LatestAsync(Http, "tinof/hdr-analyze", token);
            var version = Regex.Match(release.Tag, @"^v?(?<v>\d+\.\d+\.\d+)$");
            var asset = release.Assets.FirstOrDefault(a => a.Name.Contains("x86_64-pc-windows-msvc", StringComparison.OrdinalIgnoreCase)
                && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            if (!version.Success || asset is null) throw new InvalidDataException("Windows release asset missing.");
            return new(version.Groups["v"].Value, asset.Url, asset.Sha256, ".zip");
        }
        if (name is "dovi_tool" or "hdr10plus_tool")
        {
            var release = await GitHubReleasePage.LatestAsync(Http, "quietvoid/" + name, token);
            string version = release.Tag.TrimStart('v');
            var asset = release.Assets.FirstOrDefault(a => a.Name.StartsWith(name + "-", StringComparison.OrdinalIgnoreCase) && a.Name.Contains("x86_64-pc-windows-msvc", StringComparison.OrdinalIgnoreCase)
                && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException("Windows release asset missing.");
            return new(version, asset.Url, asset.Sha256, ".zip");
        }
        if (name == "FFmpeg")
        {
            const string baseUrl = "https://www.gyan.dev/ffmpeg/builds/";
            string version = (await Http.GetStringAsync(baseUrl + "release-version", token)).Trim();
            if (!Regex.IsMatch(version, @"^\d+\.\d+(?:\.\d+)?$")) throw new InvalidDataException();
            string hash = (await Http.GetStringAsync(baseUrl + "ffmpeg-release-full.7z.sha256", token)).Trim().Split(' ')[0];
            if (!Regex.IsMatch(hash, @"^[a-fA-F0-9]{64}$")) throw new InvalidDataException();
            return new(version, new Uri(baseUrl + "ffmpeg-release-full.7z"), hash, ".7z");
        }
        throw new InvalidDataException("No automatic release source is configured for this tool.");

    }

    internal static bool Mp4MuxerChanged(string path, string remoteBlob)
    {
        using var file = File.OpenRead(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(System.Text.Encoding.ASCII.GetBytes("blob " + file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\0"));
        byte[] buffer = new byte[81920];
        int count;
        while ((count = file.Read(buffer, 0, buffer.Length)) > 0) hash.AppendData(buffer, 0, count);
        return !Convert.ToHexString(hash.GetHashAndReset()).Equals(remoteBlob, StringComparison.OrdinalIgnoreCase);
    }
    internal static bool Newer(string remote, string local)
    {
        static Version Parse(string value) => Version.TryParse(value, out var v) ? v : new Version(0, 0);
        var a = Parse(remote); var b = Parse(local);
        return (a.Major, a.Minor, Math.Max(0,a.Build), Math.Max(0,a.Revision)).CompareTo((b.Major,b.Minor,Math.Max(0,b.Build), Math.Max(0,b.Revision))) > 0;
    }

    internal static async Task InstallAsync(Tool tool, Release release, string target, CancellationToken token, IProgress<UpdateProgress>? progress = null)
    {
        if (tool.Name == "MediaInfo")
        {
            await MediaInfoToolUpdates.InstallAsync(Http, release, target, token, progress);
            return;
        }
        if (AviSynthToolUpdates.IsLibrary(tool.Name))
        {
            await AviSynthToolUpdates.InstallAsync(Http, tool.Name, release, new ToolLocator().ToolsRoot, token, progress);
            return;
        }
        using var temp = TempArtifactRegistry.BeginOperation();
        string work = temp.DirectoryPath;
        string archive = Path.Combine(work, "release" + release.Extension);
        await UpdateTransfer.DownloadAsync(Http, release.Archive, archive, progress, token);
        progress?.Report(new(true));
        if (release.Sha256 is not null)
        {
            await using var input = File.OpenRead(archive);
            if (!Convert.ToHexString(await SHA256.HashDataAsync(input, token)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Checksum mismatch.");
        }
        string extracted = Path.Combine(work, "extracted");
        Directory.CreateDirectory(extracted);
        if (release.Extension == ".gpac-src" && tool.Name == "MP4Box")
        {
            extracted = await EmbeddedArchive.ExtractWithFallbackAsync(archive, work, extracted, token, progress: progress);
            string sourceRoot = Directory.GetDirectories(extracted).Single();
            await Mp4BoxBuilder.BuildAsync(sourceRoot, Path.Combine(extracted, tool.Exe), work, token, progress);
        }
        else if (release.Extension == ".gpac-nsis" && tool.Name == "MP4Box")
        {
            extracted = await EmbeddedArchive.ExtractWithFallbackAsync(archive, work, extracted, token,
                SevenZipExtractor.SevenZipFormat.Nsis, progress);
        }
        else if (release.Extension == ".exe" && tool.Name == "MP4Muxer")
            File.Copy(archive, Path.Combine(extracted, tool.Exe));
        else
        {
            extracted = await EmbeddedArchive.ExtractWithFallbackAsync(archive, work, extracted, token, progress: progress);
        }
        string primary = Directory.GetFiles(extracted, tool.Exe, SearchOption.AllDirectories).FirstOrDefault()
            ?? throw new InvalidDataException("Required executable missing.");
        if (tool.Name == "MP4Muxer" && (release.GitBlob is null || Mp4MuxerChanged(primary, release.GitBlob))) throw new InvalidDataException("Checksum mismatch.");
        string source = Path.GetDirectoryName(primary)!;
        foreach (string name in tool.Files.Where(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            if (!File.Exists(Path.Combine(source, name))) throw new InvalidDataException("Required executable missing.");
        Directory.CreateDirectory(target);
        var files = tool.Name == "HDR-Analyze"
            ? tool.Files.Concat(Directory.GetFiles(source).Where(f => Path.GetExtension(f).Equals(".dll", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(f).Contains("LICENSE", StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileName)!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : tool.Name == "MP4Box" && release.Extension == ".gpac-nsis"
            ? tool.Files.Concat(Directory.GetFiles(source, "*.dll").Select(Path.GetFileName)!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() : tool.Files;
        ToolBackup.Install(tool.Name, files.Where(name => File.Exists(Path.Combine(source, name!)))
            .Select(name => (Path.Combine(source, name!), Path.Combine(target, name!))));
    }
}

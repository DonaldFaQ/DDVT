using System.Diagnostics;
using System.IO;
using DDVT.Toolset.Core.Processes;
using System.Net.Http;
using System.Security.Cryptography;

namespace DDVT.Toolset.Core.Tools;

/// <summary>Portable x64 AviSynth libraries used by RAW timing analysis.</summary>
internal static class AviSynthToolUpdates
{
    internal const string Avi = "AviSynth+";
    internal const string Lsmash = "L-SMASH Works";
    internal static bool IsLibrary(string name) => name is Avi or Lsmash;
    internal static string RelativePath(string name) => name == Avi ? "AviSynth.dll" : Path.Combine("AviSynth", "LSMASHSource.dll");

    internal static string? InstalledVersion(string name, string? path)
    {
        if (path is null || !File.Exists(path)) return null;
        string sidecar = path + ".version";
        if (File.Exists(sidecar))
        {
            string version = File.ReadAllText(sidecar).Trim();
            if (Version.TryParse(version, out _)) return version;
        }
        // The original portable L-SMASH build has no reliable Windows version resource.
        using var stream = File.OpenRead(path);
        string hash = Convert.ToHexString(SHA256.HashData(stream));
        if (name == Lsmash && hash == "0ABAC09524E56413EEB8B52119D8575FC14753492CE53E2133943B91E08452D6") return "1310.0.0.0";
        if (name == Avi && hash == "F319FC6893B3E658E3DEF976F52AD8CF6360DCCDD06FD14F121114E17B9F9CBE") return "3.7.6";
        if (name == Avi)
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            if (info.FileMajorPart > 0) return $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}";
        }
        return null;
    }

    internal static async Task<ToolUpdates.Release> CheckAsync(HttpClient client, string name, CancellationToken token)
    {
        string repo = name == Avi ? "AviSynth/AviSynthPlus" : "HomeOfAviSynthPlusEvolution/L-SMASH-Works";
        var release = await GitHubReleasePage.LatestAsync(client, repo, token);
        string version = release.Tag.TrimStart('v', 'V');
        if (!Version.TryParse(version, out _)) throw new InvalidDataException("Invalid library release version.");
        var asset = release.Assets.FirstOrDefault(a => name == Avi
            ? a.Name.StartsWith("AviSynthPlus_", StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith("-filesonly.7z", StringComparison.OrdinalIgnoreCase)
            : a.Name.StartsWith("L-SMASH-Works-r", StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase));
        if (asset?.Sha256 is null) throw new InvalidDataException("Verified library release asset missing.");
        return new(version, asset.Url, asset.Sha256, ".library.7z");
    }

    internal static async Task InstallAsync(HttpClient client, string name, ToolUpdates.Release release, string root,
        CancellationToken token, IProgress<UpdateProgress>? progress)
    {
        using var temp = TempArtifactRegistry.BeginOperation();
        string archive = Path.Combine(temp.DirectoryPath, "release.7z");
        await UpdateTransfer.DownloadAsync(client, release.Archive, archive, progress, token);
        using (var stream = File.OpenRead(archive))
            if (!Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Checksum mismatch.");
        progress?.Report(new(true));
        string extracted = await EmbeddedArchive.ExtractWithFallbackAsync(archive, temp.DirectoryPath,
            Path.Combine(temp.DirectoryPath, "extracted"), token, SevenZipExtractor.SevenZipFormat.SevenZip, progress);
        var candidates = Directory.GetFiles(extracted, name == Avi ? "AviSynth.dll" : "LSMASHSource.dll",
            SearchOption.AllDirectories).Where(file => Path.GetFileName(Path.GetDirectoryName(file))
                ?.Equals("x64", StringComparison.OrdinalIgnoreCase) == true).ToArray();
        if (candidates.Length != 1) throw new InvalidDataException("Required x64 library missing or ambiguous.");
        string dll = candidates[0];
        using (var file = File.OpenRead(dll))
            if (file.ReadByte() != 'M' || file.ReadByte() != 'Z') throw new InvalidDataException("Invalid library binary.");
        string versionFile = dll + ".version";
        await File.WriteAllTextAsync(versionFile, release.Version, token);
        string target = Path.Combine(root, RelativePath(name));
        ToolBackup.Install(name, [(dll, target), (versionFile, target + ".version")]);
    }
}

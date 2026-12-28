using System.IO;
using System.Text.Json;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset.Core.Tools;

internal static class ToolBackup
{
    private sealed record FileEntry(string Target, string? Copy);
    private sealed record Manifest(List<FileEntry> Files);
    private static string Root => Path.Combine(AppSettings.ExecutableDirectory, "backups", "Tools");
    private static string Folder(string tool) => Path.Combine(Root, string.Concat(tool.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_')));
    private static string Index(string tool) => Path.Combine(Folder(tool), "current.json");

    private static Manifest? Read(string tool)
    {
        try
        {
            if (!File.Exists(Index(tool))) return null;
            var id = File.ReadAllText(Index(tool)).Trim();
            if (!Guid.TryParseExact(id, "N", out _)) return null;
            return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(Path.Combine(Folder(tool), id, "manifest.json")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static bool Available(string tool)
    {
        var manifest = Read(tool);
        return manifest is not null && manifest.Files.All(f => f.Copy is null || File.Exists(f.Copy));
    }

    private static void CopyAtomic(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.Copy(source, staged); File.Move(staged, target, true); }
        finally { if (File.Exists(staged)) File.Delete(staged); }
    }

    internal static void Install(string tool, IEnumerable<(string Source, string Target)> files)
    {
        var pairs = files.Select(p => (p.Source, Target: Path.GetFullPath(p.Target))).ToList();
        if (pairs.Count == 0 || pairs.Select(p => p.Target).Distinct(StringComparer.OrdinalIgnoreCase).Count() != pairs.Count)
            throw new IOException("Invalid update file list.");
        string id = Guid.NewGuid().ToString("N");
        string snapshot = Path.Combine(Folder(tool), id);
        Directory.CreateDirectory(snapshot);
        var entries = new List<FileEntry>();
        foreach (var pair in pairs)
        {
            string? copy = null;
            if (File.Exists(pair.Target))
            {
                copy = Path.Combine(snapshot, entries.Count.ToString("D6") + Path.GetExtension(pair.Target));
                File.Copy(pair.Target, copy);
            }
            entries.Add(new(pair.Target, copy));
        }
        File.WriteAllText(Path.Combine(snapshot, "manifest.json"), JsonSerializer.Serialize(new Manifest(entries)));
        int attempted = 0;
        try
        {
            foreach (var pair in pairs) { attempted++; CopyAtomic(pair.Source, pair.Target); }
            string staged = Index(tool) + "." + id + ".tmp";
            File.WriteAllText(staged, id);
            File.Move(staged, Index(tool), true);
        }
        catch
        {
            foreach (var entry in entries.Take(attempted).Reverse())
            {
                if (entry.Copy is not null) CopyAtomic(entry.Copy, entry.Target);
                else if (File.Exists(entry.Target)) File.Delete(entry.Target);
            }
            throw;
        }
    }

    internal static void Rollback(string tool)
    {
        var manifest = Read(tool) ?? throw new IOException("Tool backup missing.");
        if (manifest.Files.Any(f => f.Copy is not null && !File.Exists(f.Copy)))
            throw new IOException("Tool backup missing.");
        foreach (var entry in manifest.Files.AsEnumerable().Reverse())
        {
            if (entry.Copy is not null) CopyAtomic(entry.Copy, entry.Target);
            else if (File.Exists(entry.Target)) File.Delete(entry.Target);
        }
        File.Delete(Index(tool));
    }

    // Restore snapshots created by versions predating the shared tool backup format.
    private sealed record LegacyEntry(string Target, string Backup);
    private static string? LegacyManifest(string tool) => tool switch
    {
        "CM Analyze" => Path.Combine(AppSettings.ExecutableDirectory, "backups", "cm_analyze", "rollback.json"),
        "Metafier" => Path.Combine(AppSettings.ExecutableDirectory, "backups", "metafier", "rollback.json"),
        _ => null
    };

    private static LegacyEntry? ReadLegacy(string tool)
    {
        string? path = LegacyManifest(tool);
        if (path is null || !File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<LegacyEntry>(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static bool LegacyAvailable(string tool) => ReadLegacy(tool) is { } entry && File.Exists(entry.Backup);

    internal static void RollbackLegacy(string tool)
    {
        var entry = ReadLegacy(tool) ?? throw new IOException("Tool backup missing.");
        if (!File.Exists(entry.Backup)) throw new IOException("Tool backup missing.");
        CopyAtomic(entry.Backup, entry.Target);
        File.Delete(LegacyManifest(tool)!);
        try { File.Delete(entry.Backup); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}


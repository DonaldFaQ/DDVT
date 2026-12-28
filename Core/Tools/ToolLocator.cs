using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset.Core.Tools;

/// <summary>Resolves external DDVT utilities from the independently updateable tools directory.</summary>
public sealed class ToolLocator
{
    private static readonly HashSet<string> ExcludedExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "cecho.exe", "sfk.exe"
    };

    private readonly string _toolsRoot;

    public ToolLocator(string? toolsRoot = null)
    {
        _toolsRoot = ResolveToolsRoot(toolsRoot);
    }

    public string ToolsRoot => _toolsRoot;
    public bool Exists => Directory.Exists(_toolsRoot);

    public string? Find(string executableName)
    {
        var name = Path.GetFileName(executableName);
        if (ExcludedExecutables.Contains(name)) return null;
        if (name.Equals("mkvmerge.exe", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("mkvextract.exe", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("mkvpropedit.exe", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("mkvinfo.exe", StringComparison.OrdinalIgnoreCase))
        {
            string? configured = AppSettings.LoadModule("Options")["Mkv"]?.ToString();
            if (!string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured))
            {
                string candidate = Path.Combine(configured, name);
                if (File.Exists(candidate)) return candidate;
            }
        }
        if (!Exists) return null;
        if (name.Equals("LSMASHSource.dll", StringComparison.OrdinalIgnoreCase))
        {
            string plugin = Path.Combine(_toolsRoot, "AviSynth", name);
            return File.Exists(plugin) ? plugin : null;
        }

        if (name.Equals("MP4Box.exe", StringComparison.OrdinalIgnoreCase))
        {
            string gpac = Path.Combine(_toolsRoot, "GPAC", name);
            if (File.Exists(gpac)) return gpac;
        }
        // First check the expected root-level location.
        var preferred = Path.Combine(_toolsRoot, name);
        if (File.Exists(preferred)) return preferred;

        // Search recursively on every miss. This avoids a stale index if tools are
        // copied/updated after the application has started and handles nested folders.
        try
        {
            foreach (var path in Directory.EnumerateFiles(_toolsRoot, "*", SearchOption.AllDirectories))
            {
                if (!string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase))
                    return path;
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (DirectoryNotFoundException) { }
        catch (IOException) { }

        return null;
    }

    public IReadOnlyDictionary<string, string> FindMany(IEnumerable<string> executableNames) =>
        executableNames.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => !ExcludedExecutables.Contains(Path.GetFileName(name)))
            .Select(name => (Name: Path.GetFileName(name), Path: Find(name)))
            .Where(x => x.Path is not null)
            .ToDictionary(x => x.Name, x => x.Path!, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> FindMissing(IEnumerable<string> requiredNames) =>
        requiredNames.Where(name => Find(name) is null).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static string ResolveToolsRoot(string? explicitRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
            return Path.GetFullPath(explicitRoot);

        // Portable tools belong beside the running application. Installation creates
        // the directory on demand, even when it does not yet exist.
        return Path.GetFullPath(Path.Combine(AppSettings.ExecutableDirectory, "tools"));
    }
}

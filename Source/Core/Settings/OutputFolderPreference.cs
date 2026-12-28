namespace DDVT.Toolset.Core.Settings;

/// <summary>Persists the user's preferred folder for save dialogs, with source-folder fallback.</summary>
public static class OutputFolderPreference
{
    private static string? _sessionDirectory;
    private static bool _useSourceDirectory;

    public static bool RememberLastDirectory =>
        !bool.TryParse(AppSettings.LoadModule("Options")["RememberLastOutputFolder"]?.ToString(), out bool enabled) || enabled;

    public static void ResetSession()
    {
        _sessionDirectory = null;
        _useSourceDirectory = false;
    }

    public static string GetInitialDirectory(string sourceFile)
    {
        if (RememberLastDirectory)
        {
            if (_useSourceDirectory) return GetSourceDirectory(sourceFile);
            if (_sessionDirectory is { } session && Directory.Exists(session)) return session;
        }
        string? preferred = AppSettings.LoadModule("Options")["Output"]?.ToString();
        if (!string.IsNullOrWhiteSpace(preferred) && Path.IsPathFullyQualified(preferred) && Directory.Exists(preferred))
            return Path.TrimEndingDirectorySeparator(preferred);
        string source = GetSourceDirectory(sourceFile);
        return Directory.Exists(source) ? source : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    }

    public static bool RememberSelectedPath(string selectedPath, string sourceFile) =>
        RememberSelectedDirectory(Path.GetDirectoryName(Path.GetFullPath(selectedPath))!, sourceFile);

    // Only call after a manual selection. Opening a file in the pinned folder is not a reset.
    public static bool RememberSelectedDirectory(string directory, string sourceFile)
    {
        if (!RememberLastDirectory) return true;
        string selected = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        string source = Path.TrimEndingDirectorySeparator(GetSourceDirectory(sourceFile));
        _useSourceDirectory = string.Equals(selected, source, StringComparison.OrdinalIgnoreCase);
        _sessionDirectory = _useSourceDirectory ? null : selected;
        return true;
    }

    public static string GetDialogDirectory(string? currentPath, string sourceFile)
    {
        if (!RememberLastDirectory) return GetInitialDirectory(sourceFile);
        // A session selection takes precedence over an older module-specific destination.
        if (_sessionDirectory is not null || _useSourceDirectory) return GetInitialDirectory(sourceFile);
        string? directory = string.IsNullOrWhiteSpace(currentPath) ? null :
            Directory.Exists(currentPath) ? currentPath : Path.GetDirectoryName(currentPath);
        return directory is not null && Directory.Exists(directory) ? directory : GetInitialDirectory(sourceFile);
    }

    private static string GetSourceDirectory(string sourceFile)
    {
        try
        {
            if (Directory.Exists(sourceFile)) return Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceFile));
            return Path.GetDirectoryName(Path.GetFullPath(sourceFile))
                ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        }
        catch (ArgumentException)
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        }
    }
}

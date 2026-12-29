using DDVT.Toolset.Core.Settings;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

internal static class StartupToolCheck
{
    internal static IReadOnlyList<string> FindMissing()
    {
        var locator = new ToolLocator();
        var options = AppSettings.LoadModule("Options");
        var missing = new List<string>();
        foreach (string name in new[] { "dovi_tool.exe", "hdr10plus_tool.exe", "ffmpeg.exe",
                     "ffprobe.exe", "mp4box.exe" })
            if (locator.Find(name) is null) missing.Add(name);

        string mkvDirectory = MkvToolNixUpdater.TargetDirectory(options["Mkv"]?.ToString());
        foreach (string name in new[] { "mkvmerge.exe", "mkvextract.exe" })
            if (!File.Exists(Path.Combine(mkvDirectory, name))) missing.Add(name);

        return missing;
    }
}

public partial class MainWindow
{
    private void OpenMissingToolOptions(IEnumerable<string> missing)
    {
        bool onlyMkv = missing.All(name => name.Equals("mkvmerge.exe", StringComparison.OrdinalIgnoreCase) ||
                                           name.Equals("mkvextract.exe", StringComparison.OrdinalIgnoreCase));
        OpenOptionsCategory(onlyMkv ? "Folders" : "Tools");
        if (!onlyMkv)
            _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                new Action(() => _toolsOptionsGroup?.BringIntoView()));
    }

    private async Task CheckStartupToolsAsync()
    {
        _ = RefreshMissingToolIndicatorsAsync();
        var missing = await Task.Run(StartupToolCheck.FindMissing);
        if (!IsLoaded || missing.Count == 0) return;
        _missingToolNoticeOpen = true;
        try
        {
            ToolMessageDialog.Show(this,
                T("Some DDVT functions are unavailable because required tools are missing.") +
                Environment.NewLine + Environment.NewLine +
                T("Missing tools: {0}", string.Join(", ", missing.Select(name => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(name) : name))) +
                Environment.NewLine + Environment.NewLine +
                T("Please install or download the missing tools in Options. Press OK to open Options."),
                T("Required tools missing"), ToolMessageKind.Warning);
            OpenMissingToolOptions(missing);
        }
        finally { _missingToolNoticeOpen = false; }
    }
}

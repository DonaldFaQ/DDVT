using System.Windows;
using DDVT.Toolset.Core.Analysis;
using System.Windows.Controls;
using System.Windows.Threading;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private StackPanel? _toolsOptionsGroup;
    private bool _missingToolNoticeOpen;

    private static readonly Dictionary<string, string[]> ModuleTools = new()
    {
        ["Hybrid"] = ["ffprobe.exe", "ffmpeg.exe", "dovi_tool.exe", "hdr10plus_tool.exe"],
        ["Demuxer"] = ["ffprobe.exe", "ffmpeg.exe", "dovi_tool.exe", "mkvextract.exe"],
        ["Injector"] = ["ffprobe.exe", "ffmpeg.exe", "dovi_tool.exe", "hdr10plus_tool.exe"],
        ["Generator"] = ["ffprobe.exe", "ffmpeg.exe", "dovi_tool.exe"],

        ["Remover"] = ["ffprobe.exe", "ffmpeg.exe", "dovi_tool.exe"],
        ["MediaInfo"] = ["ffprobe.exe", "ffmpeg.exe", "dovi_tool.exe", "hdr10plus_tool.exe"],
        ["MKVtoMP4"] = ["ffprobe.exe", "ffmpeg.exe", "mkvextract.exe"]
    };

    internal static string[] FindMissingModuleTools(string key, bool generatorHdrMode = false)
    {
        if (!ModuleTools.TryGetValue(key, out var required)) return [];
        if (key == "Generator" && generatorHdrMode) required = ["ffprobe.exe", "ffmpeg.exe", "hdr_analyzer_mvp.exe"];
        var locator = new ToolLocator();
        return required.Where(name => locator.Find(name) is null).ToArray();
    }

    private void NavigateToModule(string key, Action? afterNavigation = null)
    {
        if (_missingToolNoticeOpen) return;
        SaveModulePositions();
        var missing = FindMissingModuleTools(key, GeneratorHdrMode);
        if (missing.Length > 0)
        {
                _missingToolNoticeOpen = true;
                try
                {
                    ToolMessageDialog.Show(this,
                        T("DDVT cannot run the selected module without the required tools.") +
                        Environment.NewLine + Environment.NewLine +
                        T("Missing tools: {0}", string.Join(", ", missing.Select(Path.GetFileNameWithoutExtension))) +
                        Environment.NewLine + Environment.NewLine +
                        T("Please install or download the missing tools in Options. Press OK to open Options."),
                        T("Required tools missing"), ToolMessageKind.Warning);
                    OpenOptionsCategory("Tools");
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => _toolsOptionsGroup?.BringIntoView()));
                }
                finally { _missingToolNoticeOpen = false; }
                return;
        }
        TransitionStatusContent(() =>
        {
        if (key == "Generator" && _currentModule != "Generator") RestoreGeneratorMode();
        if (key == "MediaInfo") ShowMediaInfo(resetResults: false);
        else ShowModule(key);
        RestoreModulePositions();
        afterNavigation?.Invoke();
        string source = InputPath.Text.Trim();
        if (source.Length > 0 && !FileInputRules.IsSource(source, key) && !Directory.Exists(source)) QueueSourceValidation(source);
        });
    }
}

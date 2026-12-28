using DDVT.Toolset.Core.Analysis;
namespace DDVT.Toolset;

internal sealed record CommandLineOptions(bool Help, bool MediaInfo, string? Source, string? Error, string? Module = null, bool ActiveArea = false, bool SceneCuts = false)
{
    // Keep command names separate from module identifiers for future command extensions.
    private static readonly IReadOnlyDictionary<string, string> ModuleSwitches =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["-inject"] = "Injector",
            ["-demux"] = "Demuxer",
            ["-remove"] = "Remover",
            ["-hybrid"] = "Hybrid",
            ["-mkvtomp4"] = "MKVtoMP4",
            ["-generate"] = "Generator"
        };

    internal static string HelpText()
    {
        string[] lines =
        [
            T("DDVT-Toolset command-line options"), "",
            "/?  —  " + T("Show command-line help."), "",
            T("Module switches"), "",
            "-mediainfo [-i file]",
            "  " + T("Open the compact MediaInfo view with the optional source file."),
            "  ├─ --activearea",
            "  │    " + T("Analyze Active Area after MediaInfo validation."),
            "  └─ --scenecuts",
            "       " + T("Analyze scene cuts after MediaInfo validation."),
            "",
            "-inject [-i file]  —  " + T("Open the {0} module.", "Injector"),
            "-demux [-i file]  —  " + T("Open the {0} module.", "Demuxer"),
            "-remove [-i file or folder]  —  " + T("Open the {0} module.", "Remover"),
            "-hybrid [-i file or folder]  —  " + T("Open the {0} module.", "Hybrid"),
            "-mkvtomp4 [-i file or folder]  —  " + T("Open the {0} module.", "MKV to MP4"),
            "-generate [-i file]  —  " + T("Open the {0} module.", "Generator"),
            "", T("Example"), "DDVT-Toolset.exe -mediainfo --activearea --scenecuts -i \"video.mkv\""
        ];
        return string.Join(Environment.NewLine, lines) + Environment.NewLine + Environment.NewLine + ConsoleMode.Help();
    }
    internal static CommandLineOptions Parse(string[] args)
    {
        bool help = false, mediaInfo = false, activeArea = false, sceneCuts = false;
        string? source = null, error = null, module = null;
        bool mediaInfoRequested = args.Any(a => a.Equals("-mediainfo", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--mediainfo", StringComparison.OrdinalIgnoreCase));
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "/?") help = true;
            else if (arg.Equals("-i", StringComparison.OrdinalIgnoreCase))
            {
                if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith('-'))
                    error ??= T("Missing value for {0}.", "-i");
                else if (source is null) source = args[i];
                else error ??= T("Only one source file can be specified.");
            }
            else if (arg.Equals("-mediainfo", StringComparison.OrdinalIgnoreCase) || arg.Equals("--mediainfo", StringComparison.OrdinalIgnoreCase))
            {
                if (module is not null) error ??= T("Only one module can be selected.");
                mediaInfo = true;
            }
            else if (arg.Equals("--activearea", StringComparison.OrdinalIgnoreCase)) activeArea = true;
            else if (arg.Equals("--scenecuts", StringComparison.OrdinalIgnoreCase)) sceneCuts = true;
            else if (ModuleSwitches.TryGetValue(arg, out string? selected))
            {
                if (mediaInfo || (module is not null && module != selected)) error ??= T("Only one module can be selected.");
                module = selected;
            }
            else if (arg.StartsWith('/') || arg.StartsWith('-')) error ??= T("Unknown command-line option: {0}", arg);
            // Explorer SendTo passes an absolute file or folder path as a positional argument.
            else if (source is null && !string.IsNullOrWhiteSpace(arg) &&
                (mediaInfoRequested || Path.IsPathFullyQualified(arg))) source = arg;
            else error ??= T("Use -i before each input file.");
        }
        if ((activeArea || sceneCuts) && !mediaInfo) error ??= T("The analysis switches require -mediainfo.");
        if ((activeArea || sceneCuts) && source is null && !help) error ??= T("The analysis switches require a source file.");
        return new(help, mediaInfo, source, error, module, activeArea, sceneCuts);
    }
}

public partial class MainWindow
{
    internal void HandlePreparedMediaInfoLaunch(CommandLineOptions options) =>
        ApplyCommandLineStartup(options, forwarded: true);

    private bool _commandLineMediaInfoPending;
    private bool _commandLineExitOnInvalidMediaInfo = true;
    private string? _commandLineAnalysisPath;
    private bool _commandLineActiveArea, _commandLineSceneCuts;

    private void ShowCommandLineInvalidMediaInfoAndExit(bool exit = true)
    {
        _commandLineMediaInfoPending = false;
        ToolMessageDialog.Show(this, "⚠ " + T("This file is not supported by DDVT and is not a valid video file."),
            T("MediaInfo"), ToolMessageKind.Warning);
        if (exit) System.Windows.Application.Current.Shutdown();
    }

    internal void HandleExternalLaunch(string[] arguments)
    {
        var options = CommandLineOptions.Parse(arguments);
        if (options.Help || options.Error is not null)
        {
            string help = (options.Error is null ? "" : T(options.Error) + "\n\n") + CommandLineOptions.HelpText();
            ToolMessageDialog.Show(this, help, T("Command-line help"), ToolMessageKind.Information, commandLineHelp: true);
            return;
        }
        ApplyCommandLineStartup(options, forwarded: true);
    }

    private void ApplyCommandLineStartup(CommandLineOptions? requested = null, bool forwarded = false)
    {
        var options = requested ?? App.StartupOptions;
        _commandLineExitOnInvalidMediaInfo = !forwarded;
        _commandLineMediaInfoPending = options.MediaInfo && options.Source is not null;
        if (options.MediaInfo && options.Source is not null)
        {
            _commandLineActiveArea = options.ActiveArea;
            _commandLineSceneCuts = options.SceneCuts;
        }
        if (options.Source is { } source)
        {
            string fullPath;
            try { fullPath = Path.GetFullPath(source); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
            {
                if (_commandLineMediaInfoPending) { ShowCommandLineInvalidMediaInfoAndExit(!forwarded); return; }
                ToolMessageDialog.Show(this, T("The source file could not be opened.") + "\n" + ex.Message,
                    T("Command-line help"), ToolMessageKind.Warning);
                return;
            }
            if (_commandLineMediaInfoPending && !File.Exists(fullPath) && !BluRayPlaylists.IsSource(fullPath))
            {
                ShowCommandLineInvalidMediaInfoAndExit(!forwarded);
                return;
            }
            if (!File.Exists(fullPath) && !(Directory.Exists(fullPath) && (options.Module is ("Hybrid" or "Remover" or "MKVtoMP4") || options.MediaInfo && BluRayPlaylists.IsSource(fullPath))))
            {
                ToolMessageDialog.Show(this, T("Source file not found: {0}", fullPath),
                    T("Command-line help"), ToolMessageKind.Warning);
                return;
            }
            if (Directory.Exists(fullPath) && options.Module is "Hybrid" or "Remover" or "MKVtoMP4")
            {
                string folder = fullPath;
                NavigateToModule(options.Module, () => { if (_currentModule == options.Module) InputPath.Text = folder; });
                return;
            }
            _sharedSourceVideo = fullPath;
            if (options.MediaInfo)
            {
                _commandLineAnalysisPath = fullPath;
                // Switch views before setting the path, which can start analysis immediately.
                EnterCompactMediaInfoView(allowEmpty: true);
                ShowMediaInfo();
                _restoringSharedSource = true;
                try { InputPath.Text = fullPath; }
                finally { _restoringSharedSource = false; }
                AfterModuleSwitch(() =>
                {
                    if (_currentModule == "MediaInfo" && InputPath.Text.Trim() == fullPath)
                        QueueSourceValidation(fullPath);
                });
            }
        }
        if (options.Module is { } module)
        {
            string? path = _sharedSourceVideo;
            NavigateToModule(module, () =>
            {
                if (_currentModule != module || path is null) return;
                if (string.Equals(InputPath.Text, path, StringComparison.OrdinalIgnoreCase)) QueueSourceValidation(path);
                else InputPath.Text = path;
            });
            return;
        }
        if (!options.MediaInfo && options.Source is not null)
        {
            ShowHome();
            InputPath.Text = _sharedSourceVideo ?? string.Empty;
            return;
        }
        if (options.MediaInfo && options.Source is not null && (options.ActiveArea || options.SceneCuts))
        {
            _commandLineAnalysisPath = _sharedSourceVideo;
            _commandLineActiveArea = options.ActiveArea;
            _commandLineSceneCuts = options.SceneCuts;
        }
        if (options.MediaInfo)
        {
            EnterCompactMediaInfoView(allowEmpty: true);
            if (_currentModule != "MediaInfo") ShowMediaInfo();
        }
    }
}

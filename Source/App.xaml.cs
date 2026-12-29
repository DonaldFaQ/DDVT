using System.Windows;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class App : Application
{
    internal static CommandLineOptions StartupOptions { get; private set; } = new(false, false, null, null);
    internal static VideoAnalysisSession VideoSession { get; } = new();
    private readonly Queue<string[]> _pendingLaunches = new();
    private readonly SemaphoreSlim _launchGate = new(1, 1);
    private bool _windowReady;

    private static async Task<string?> PrepareBluRayMediaInfoAsync(string source)
    {
        var status = new MediaInfoStartupStatus(source);
        status.Show();
        try
        {
            DDVT.Toolset.MainWindow.ShowIsoMountNotice(source, status);
            using var mount = await Task.Run(() => BluRayIsoMounts.AcquireIso(source));
            var (disc, playlists) = await Task.Run(() => BluRayPlaylists.Read(source));
            using (disc)
            {
                if (playlists.Count == 0) throw new InvalidDataException(T("No Blu-ray playlists found."));
                var selection = new BluRayPlaylistWindow(status, playlists);
                if (selection.ShowDialog() != true || selection.Selected is not { } playlist) return null;
                string clip = await Task.Run(() => disc.Resolve(playlist));
                BluRayPlaylists.MarkClip(clip, source, playlist);
                if (!await BluRayPlaylistSelection.SelectStreamAsync(status, clip)) return null;
                var (_, result) = await VideoSession.GetDetachedAsync(
                    new VideoAnalyzer(new ToolLocator(), new ProcessRunner()), clip, analysisStatus: status.Report);
                if (!VideoAnalyzer.HasVideoStream(result.VideoTracks)) throw new UnsupportedVideoInputException();
                return clip;
            }
        }
        finally { status.Close(); }
    }

    private void ReceiveLaunch(string[] arguments)
    {
        if (!_windowReady || MainWindow is not DDVT.Toolset.MainWindow window)
        {
            _pendingLaunches.Enqueue(arguments);
            return;
        }
        _ = HandleLaunchAsync(window, arguments);
    }

    private async Task HandleLaunchAsync(DDVT.Toolset.MainWindow window, string[] arguments)
    {
        await _launchGate.WaitAsync();
        MediaInfoStartupStatus? status = null;
        bool hidden = false;
        try
        {
            var options = CommandLineOptions.Parse(arguments);
            if (options.MediaInfo && MainWindowToolsMissing())
            {
                window.HandleExternalLaunch(arguments);
                return;
            }
            if (options.MediaInfo && options.Error is null && options.Source is { } discSource &&
                BluRayPlaylists.IsSource(discSource))
            {
                window.Hide();
                hidden = true;
                string? clip = await PrepareBluRayMediaInfoAsync(Path.GetFullPath(discSource));
                if (clip is null) return;
                window.HandlePreparedMediaInfoLaunch(options with { Source = clip });
                return;
            }
            if (options.MediaInfo && options.Error is null && options.Source is { } source &&
                !FileInputRules.IsMediaInfoSpecialSource(source))
            {
                string path = Path.GetFullPath(source);
                if (!File.Exists(path)) throw new UnsupportedVideoInputException();
                window.Hide();
                hidden = true;
                status = new MediaInfoStartupStatus(path);
                status.Show();
                var (_, result) = await VideoSession.GetDetachedAsync(
                    new VideoAnalyzer(new ToolLocator(), new ProcessRunner()), path, analysisStatus: status.Report);
                if (!VideoAnalyzer.HasVideoStream(result.VideoTracks)) throw new UnsupportedVideoInputException();
            }
            if (arguments.Length > 0) window.HandleExternalLaunch(arguments);
        }
        catch (Exception ex)
        {
            ToolMessageDialog.Show(null, ex is UnsupportedVideoInputException or ArgumentException or IOException or UnauthorizedAccessException
                ? T("This file is not supported by DDVT and is not a valid video file.")
                : T("The source video could not be analyzed. Check that the file is a supported video.") + "\n\n" + ex.Message,
                T("MediaInfo"), ToolMessageKind.Warning);
        }
        finally
        {
            status?.Close();
            if (hidden) window.Show();
            SingleInstance.Activate(window);
            _launchGate.Release();
        }
    }

    private static bool MainWindowToolsMissing() =>
        DDVT.Toolset.MainWindow.FindMissingModuleTools("MediaInfo").Length > 0;
    protected override async void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Length > 0 && e.Args[0] == "--ddvt-l5-frame-worker")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(L5AviSynthWorker.Run(e.Args));
            return;
        }
        DispatcherUnhandledException += (_, args) => CrashLog.Write("Dispatcher", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) => CrashLog.Write("AppDomain", args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) => CrashLog.Write("Unobserved task", args.Exception, false);
        DdvtDisplayScaling.Initialize();
        base.OnStartup(e);
        if (ConsoleMode.Requested(e.Args))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ConsoleMode.Open();
            using var cancellation = new CancellationTokenSource();
            Console.CancelKeyPress += (_, key) => { key.Cancel = true; cancellation.Cancel(); };
            int code;
            try { code = await ConsoleMode.RunAsync(e.Args, cancellation.Token); }
            catch { code = 1; }
            Shutdown(code);
            return;
        }
        bool isPrimary;
        try { isPrimary = SingleInstance.TryStart(e.Args, ReceiveLaunch); }
        catch (Exception ex) when (ex is IOException or TimeoutException)
        {
            ToolMessageDialog.Show(null, T("The source file could not be opened.") + "\n" + ex.Message, T("DDVT-Toolset"), ToolMessageKind.Warning);
            Shutdown(1); return;
        }
        if (!isPrimary)
        {
            Shutdown();
            return;
        }
        WindowsIntegration.MigrateShellMenu();
        ColorThemes.InitializeStandardDesign();
        ColorThemes.Apply(DDVT.Toolset.Core.Settings.AppSettings.LoadModule("Options")["ColorTheme"]?.ToString());
        TextShadowSettings.Apply();
        StartupOptions = CommandLineOptions.Parse(e.Args);
        if (StartupOptions.Help || StartupOptions.Error is not null)
        {

            string help = (StartupOptions.Error is null ? "" : T(StartupOptions.Error) + "\n\n") +
                CommandLineOptions.HelpText();
            ToolMessageDialog.Show(null, help, T("Command-line help"), ToolMessageKind.Information, commandLineHelp: true);
            Shutdown(StartupOptions.Error is null ? 0 : 1);
            return;
        }
        try { TempArtifactRegistry.Initialize(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ToolMessageDialog.Show(null, T("The DDVT temporary folder could not be created.\n\nDetails:\n{0}", ex.Message),
                T("Temporary folder unavailable"), ToolMessageKind.Warning);
        }
        string logError = AnalysisDebugLog.Initialize();
        if (!string.IsNullOrWhiteSpace(logError))
        {
            ToolMessageDialog.Show(null,
                T("The DDVT-Toolset log folder could not be created.\n\nDetails:\n{0}", logError),
                T("Log folder unavailable"), ToolMessageKind.Warning);
        }
        if (StartupOptions.MediaInfo && !MainWindowToolsMissing() && StartupOptions.Source is { } discSource && BluRayPlaylists.IsSource(discSource))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                string? clip = await PrepareBluRayMediaInfoAsync(Path.GetFullPath(discSource));
                if (clip is null) { Shutdown(); return; }
                StartupOptions = StartupOptions with { Source = clip };
            }
            catch (Exception ex)
            {
                ToolMessageDialog.Show(null, T("The Blu-ray playlist or video clip could not be read.") + "\n\n" + ex.Message,
                    T("MediaInfo"), ToolMessageKind.Warning);
                Shutdown(1);
                return;
            }
        }
        // Validate command-line MediaInfo sources before creating the main window.
        if (StartupOptions.MediaInfo && !MainWindowToolsMissing() && StartupOptions.Source is { } source && !FileInputRules.IsMediaInfoSpecialSource(source))
        {
            try
            {
                string path = Path.GetFullPath(source);
                if (!File.Exists(path)) throw new UnsupportedVideoInputException();
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var status = new MediaInfoStartupStatus(path);
                status.Show();
                VideoAnalysisResult result;
                try
                {
                    (_, result) = await VideoSession.GetDetachedAsync(
                        new VideoAnalyzer(new ToolLocator(), new ProcessRunner()), path,
                        analysisStatus: status.Report);
                }
                finally { status.Close(); }
                if (!VideoAnalyzer.HasVideoStream(result.VideoTracks))
                    throw new UnsupportedVideoInputException();
            }
            catch (Exception ex)
            {
                string message = ex is UnsupportedVideoInputException or ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException
                    ? T("This file is not supported by DDVT and is not a valid video file.")
                    : T("The source video could not be analyzed. Check that the file is a supported video.") + "\n\n" + ex.Message;
                ToolMessageDialog.Show(null, message, T("MediaInfo"), ToolMessageKind.Warning);
                Shutdown(1);
                return;
            }
        }
        MainWindow = new MainWindow();
        MainWindow.Show();
        _windowReady = true;
        while (_pendingLaunches.TryDequeue(out var launch)) ReceiveLaunch(launch);
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            new Action(() => ChangelogAfterUpdate.ShowIfPending(MainWindow)));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Stop every external process tree before removing temporary artifacts.
        SingleInstance.Dispose();
        ProcessLifetimeRegistry.TerminateAll();
        DDVT.Toolset.Core.Media.MediaInfoSession.Shutdown();
        DDVT.Toolset.Core.Analysis.BluRayIsoMounts.Shutdown();
        TempArtifactRegistry.CleanupAll();
        AnalysisDebugLog.EndSession();
        base.OnExit(e);
    }
}

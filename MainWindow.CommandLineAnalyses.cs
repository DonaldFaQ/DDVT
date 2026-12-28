using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private async Task RunCommandLineMediaInfoAnalysesAsync(string path)
    {
        if (!string.Equals(_commandLineAnalysisPath, path, StringComparison.OrdinalIgnoreCase)) return;
        bool active = _commandLineActiveArea, scenes = _commandLineSceneCuts;
        _commandLineAnalysisPath = null;
        _commandLineActiveArea = _commandLineSceneCuts = false;
        if (_currentModule != "MediaInfo" || _activeOperationCount != 0 ||
            !string.Equals(InputPath.Text.Trim(), path, StringComparison.OrdinalIgnoreCase) ||
            _currentVideoAnalysis is not { } video || !BluRayIsoMounts.CanAccess(path)) return;
        scenes &= video.HasDolbyVision && CanRepairSceneCuts(path) && !BluRayPlaylists.IsBluRayInput(path);
        if (!active && !scenes) return;

        bool confirmed = false;
        if (video.IsRawElementaryStream)
        {
            var prompt = new RawFrameCountPrompt { Owner = this };
            if (prompt.ShowDialog() != true) return;
            confirmed = true;
        }

        using var cancellation = new CancellationTokenSource();
        System.Windows.Controls.TextChangedEventHandler changed = (_, _) => cancellation.Cancel();
        EventHandler closed = (_, _) => cancellation.Cancel();
        InputPath.TextChanged += changed;
        Closed += closed;
        Task<SceneCutComparison>? pending = null;
        try
        {
            // Start the independent scene-cut measurement before Active Area.
            // Its result is presented through the normal MediaInfo workflow.
            if (active && scenes && CheckOperationSpace(Array.Empty<string>(), path))
            {
                var analyzer = new SceneCutAnalyzer(new ToolLocator(), new ProcessRunner { ReportFfmpegProgress = true });
                pending = analyzer.AnalyzeAsync(path, video, cancellation.Token);
            }
            if (active) await AnalyzeActiveAreaCoreAsync(confirmed);
            if (scenes && !cancellation.IsCancellationRequested && _currentModule == "MediaInfo" &&
                string.Equals(InputPath.Text.Trim(), path, StringComparison.OrdinalIgnoreCase))
                await AnalyzeSceneCutsCoreAsync(pending, cancellation, confirmed, offerCorrection: false);
        }
        finally
        {
            InputPath.TextChanged -= changed;
            Closed -= closed;
            cancellation.Cancel();
            if (pending is not null)
            {
                try { await pending; }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException) { }
                catch (Exception ex) { CrashLog.Write("Command-line scene analysis", ex, false); }
            }
        }
    }
}
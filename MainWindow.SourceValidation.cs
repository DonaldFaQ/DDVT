using System.Windows;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private CancellationTokenSource? _sourceValidation;

    private static string? AllowedSourceFormats(string module) => module switch
    {
        "Hybrid" => "MKV / MP4",
        "Demuxer" => "MKV / MP4 / M2TS / HEVC / H265 / BIN",
        "Injector" => "MKV / MP4 / HEVC / H265",
        "Generator" or "HdrLab" or "Remover" => "MKV / MP4 / HEVC / H265",
        "MKVtoMP4" => "MKV",
        _ => null
    };

    private static bool SourceFormatAllowed(string module, string path)
    {
        string? formats = AllowedSourceFormats(module);
        if (formats is null) return true;
        string extension = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        return formats.Split(" / ").Contains(extension, StringComparer.Ordinal);
    }

    private void OpenHomeMediaInfoSource(string path)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_currentModule != "Home" || _activeOperationCount != 0 ||
                !string.Equals(InputPath.Text.Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase)) return;
            NavigateToModule("MediaInfo", () =>
            {
                if (_currentModule != "MediaInfo") return;
                if (string.Equals(InputPath.Text.Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase))
                    QueueSourceValidation(path);
                else
                    InputPath.Text = path;
            });
        }));
    }
    private void QueueSourceValidation(string path)
    {
        if (_currentModule == "Home" && FileInputRules.IsMediaInfoSpecialSource(path))
        {
            OpenHomeMediaInfoSource(path);
            return;
        }
        _sourceValidation?.Cancel();
        _sourceValidation = null;
        if (_currentModule == "MediaInfo" && BluRayIsoMounts.CanAccess(path) &&
            (FileInputRules.IsJson(path) || FileInputRules.IsXml(path) || Path.GetExtension(path).Equals(".bin", StringComparison.OrdinalIgnoreCase)))
        {
            ContinueSourceInput(path, true);
            return;
        }
        if (_currentModule == "MediaInfo" && Directory.Exists(path) && !BluRayPlaylists.IsSource(path))
        {
            SetSourceInfoMessage(InvalidBluRayFolderInfo, T("This folder does not contain a valid Blu-ray structure."));
            return;
        }
        if (_currentModule == "MediaInfo" && BluRayPlaylists.IsSource(path))
        {
            var discCancellation = _sourceValidation = new CancellationTokenSource();
            _ = SelectBluRayPlaylistAsync(path, discCancellation);
            return;
        }
        if (_currentModule == "MKVtoMP4")
        {
            CloseMkvBatchLog();
            Mp4AudioWarningBadge.Visibility = Visibility.Collapsed;
            Mp4SingleAudioBadges.Visibility = Visibility.Collapsed;
            _removalAnalysis = null;
            _removalSource = null;
            _removalFiles = [];
            ClearRemovalBatchSelection();
            RemovalPanel.Visibility = Visibility.Collapsed;
            RunButton.IsEnabled = false;
        }
        if (_currentModule == "Hybrid")
        {
            // Re-evaluate both input kinds whenever the source changes.
            // Hybrid performs its own file analysis and folder pairing.
            _sharedSourceVideo = File.Exists(path) ? path : null;
            UpdateHybridOutput();
            ScheduleHybridAnalysis(sourceChanged: true);
            ScheduleHybridAnalysis(sourceChanged: false);
            return;
        }
        // Keep rejected paths visible and block execution before starting analysis.
        bool batchFolder = _currentModule is "Remover" or "MKVtoMP4" && Directory.Exists(path);
        if (path.Length > 0 && !batchFolder && !FileInputRules.IsSource(path, _currentModule))
        {
            RunButton.IsEnabled = false;
            if (_currentModule == "Injector") { _injectorVideo = null; UpdateInjectorStartAvailability(); }
            if (_currentModule == "Hybrid") { _hybridVideo = null; UpdateHybridAvailability(); }
            if (_currentModule == "Demuxer") { _demuxSource = null; Demux.Visibility = Visibility.Collapsed; }
            if (_currentModule is "Remover" or "MKVtoMP4") { _removalSource = null; _removalFiles = []; }
            SetInputWarning(SourceInputWarning, T("Please select a supported input ({0}).", FileInputRules.SourceFormats(_currentModule)));
            return;
        }
        if (path.Length > 0 && !batchFolder && !File.Exists(path) && _currentModule is not ("Home" or "Options" or "Logs" or "About"))
        {
            RunButton.IsEnabled = false;
            if (_currentModule == "Injector") { _injectorVideo = null; UpdateInjectorStartAvailability(); }
            if (_currentModule == "Hybrid") { _hybridVideo = null; UpdateHybridAvailability(); }
            if (_currentModule == "Demuxer") { _demuxSource = null; Demux.Visibility = Visibility.Collapsed; }
            if (_currentModule is "Remover" or "MKVtoMP4") { _removalSource = null; _removalFiles = []; }
            SetInputWarning(SourceInputWarning, T("Check the file path"));
            return;
        }
        if (path.Length > 0 && !Directory.Exists(path) && !SourceFormatAllowed(_currentModule, path) && AllowedSourceFormats(_currentModule) is { } formats)
        {
            RunButton.IsEnabled = false;
            SetInputWarning(SourceInputWarning, T("Please select a supported input ({0}).", formats));
            return;
        }
        // Folder inputs and the Demuxer RPU input have their own validators.
        bool folder = _currentModule is "Remover" or "MKVtoMP4" && Directory.Exists(path);
        bool rpu = _currentModule == "Demuxer" && Path.GetExtension(path).Equals(".bin", StringComparison.OrdinalIgnoreCase);
        if (path.Length == 0 || folder || rpu || !File.Exists(path))
        {
            ContinueSourceInput(path, false);
            return;
        }
        if (!string.Equals(_sharedSourceVideo, path, StringComparison.OrdinalIgnoreCase)) _sharedSourceVersion++;
        _sharedSourceVideo = path;
        RunButton.IsEnabled = false;
        var cancellation = _sourceValidation = new CancellationTokenSource();
        _ = ValidateSourceAsync(path, _currentModule, cancellation);
    }

    private async Task ValidateSourceAsync(string path, string module, CancellationTokenSource cancellation)
    {
        bool Current() => !cancellation.IsCancellationRequested && _sourceValidation == cancellation &&
            string.Equals(InputPath.Text.Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase);
        try
        {
            await Task.Delay(250, cancellation.Token);
            var analyzer = new VideoAnalyzer(new ToolLocator(), new ProcessRunner(), module);
            var (_, video) = await _videoSession.GetDetachedAsync(analyzer, path, cancellation.Token);
            if (Current() && _currentModule == "Generator" && SeiSourceWarning(path, video) is { } warning)
            {
                RunButton.IsEnabled = false;
                SetInputWarning(SourceInputWarning, warning);
                return;
            }
            if (Current() && _currentModule == module) ContinueSourceInput(path, true);
        }
        catch (UnsupportedVideoInputException)
        {
            if (!Current()) return;
            RunButton.IsEnabled = false;
            ShowUnsupportedVideoWarning();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception)
        {
            // Tool errors and module limits do not prove that the file is invalid.
            if (Current()) ContinueSourceInput(path, false);
        }
        finally
        {
            if (_sourceValidation == cancellation) _sourceValidation = null;
            cancellation.Dispose();
        }
    }

    private async void ReportSourceAnalysisFailure(string path)
    {
        try
        {
            var analyzer = new VideoAnalyzer(new ToolLocator(), new ProcessRunner(), _currentModule);
            await _videoSession.GetDetachedAsync(analyzer, path);
        }
        catch (UnsupportedVideoInputException)
        {
            if (!IsSameMediaInfoPath(InputPath.Text.Trim().Trim('"'), path)) return;
            RunButton.IsEnabled = false;
            ShowUnsupportedVideoWarning();
            return;
        }
        catch (Exception) { }
        if (IsSameMediaInfoPath(InputPath.Text.Trim().Trim('"'), path))
        {
            RunButton.IsEnabled = false;
            SetInputWarning(SourceInputWarning, T("The source video could not be analyzed. Check that the file is a supported video."));
        }
    }

}

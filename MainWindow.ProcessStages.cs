using System.Windows;
using System.Windows.Controls;
using DDVT.Toolset.Core.Processes;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private readonly Dictionary<string, Dictionary<int, string>> _processWarnings = new();
    private string? _processStageModule;
    private readonly HashSet<string> _rawProcessModules = new(StringComparer.Ordinal);

    private readonly Dictionary<string, Dictionary<string, int>> _batchProcessPhases = new();

    private void BeginBatchProcessStages(string module, IEnumerable<string> files)
    {
        _batchProcessPhases[module] = files.Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(file => file, _ => -1, StringComparer.OrdinalIgnoreCase);
        if (_currentModule == module) ShowProcessStages(module, 0);
    }

    private void SetBatchProcessPhase(string module, string file, int phase)
    {
        if (!_batchProcessPhases.TryGetValue(module, out var files) || !files.TryGetValue(file, out int previous) || previous == 3) return;
        files[file] = phase;
        if (_currentModule == module && _activeOperationCount > 0) ShowProcessStages(module, phase);
    }

    private void EndBatchProcessStages(string module)
    {
        _batchProcessPhases.Remove(module);
        if (_processStageModule == module && _finishedStatusModule != module) HideProcessStages();
    }

    private void TrackProcessStages(ProcessRunner runner, CancellationToken token, string? batchFile = null, string? batchModule = null)
    {
        string module = batchModule ?? _currentModule;
        int currentPhase = 1;
        runner.OutputSaving += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (token.IsCancellationRequested || _activeOperationCount == 0) return;
            _rawProcessModules.Add(module);
            if (batchFile is not null) SetBatchProcessPhase(module, batchFile, 2);
            else if (_currentModule == module) ShowProcessStages(module, 2);
        }));
        runner.CommandStarting += (executable, args) =>
        {
            string tool = Path.GetFileNameWithoutExtension(executable).ToLowerInvariant();
            bool Has(string value) => args.Contains(value, StringComparer.OrdinalIgnoreCase);
            int? phase = tool switch
            {
                "ffprobe" or "mediainfo" => null,
                "mkvmerge" when Has("-J") => null,
                "mkvmerge" or "mp4muxer" => 2,
                "mp4box" => Has("-raw") ? 0 : 2,
                "mkvextract" => 0,
                "dovi_tool" when Has("demux") || Has("extract-rpu") => 0,
                "dovi_tool" when Has("mux") => 2,
                "hdr10plus_tool" when Has("extract") => 0,
                "ffmpeg" when Has("-c:v") && Has("copy") => 0,
                "dovi_tool" or "hdr10plus_tool" or "ffmpeg" or "hdr_analyzer_mvp" => 1,
                _ => null
            };
            if (phase is null) return;
            bool raw = runner.RawOutput;
            if (raw && phase == 2) phase = 1;
            Volatile.Write(ref currentPhase, phase.Value);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (token.IsCancellationRequested || _activeOperationCount == 0) return;
                if (raw) _rawProcessModules.Add(module);
                if (batchFile is not null) { SetBatchProcessPhase(module, batchFile, phase.Value); return; }
                if (_currentModule == module) ShowProcessStages(module, phase.Value);
            }));
        };
        runner.RecoverableWarning += detail =>
        {
            int phase = Volatile.Read(ref currentPhase);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!token.IsCancellationRequested) MarkProcessWarning(module, phase, detail);
            }));
        };
    }

    private void MarkProcessWarning(string module, int phase, string detail)
    {
        if (!_processWarnings.TryGetValue(module, out var warnings))
            _processWarnings[module] = warnings = new();
        if (warnings.TryGetValue(phase, out string? previous) && previous.Contains(detail, StringComparison.Ordinal)) return;
        warnings[phase] = previous is null ? detail : previous + Environment.NewLine + detail;
        if (_currentModule == module && _activeOperationCount > 0)
            ShowProcessStages(module, ProcessStagesPanel?.Visibility == Visibility.Visible ? _lastProcessPhase : phase);
    }

    private int _lastProcessPhase;
    private void ShowProcessStages(string module, int phase)
    {
        if (ProcessStagesPanel is null) return;
        _processStageModule = module;
        _lastProcessPhase = phase;
        string[] labels = _rawProcessModules.Contains(module) && module is not ("Generator" or "Demuxer" or "MediaInfo")
            ? [T("Demuxing"), T("Processing"), T("Output")] : module switch
        {
            "Demuxer" => [T("Extract"), T("Processing"), T("Saving")],
            "Remover" => [T("Demuxing"), T("Processing"), T("Muxing")],
            "MKVtoMP4" => [T("Demuxing"), T("Converting"), T("Muxing")],
            "Generator" => [T("Extract"), T("Generating"), T("Saving")],
            "MediaInfo" => [T("Extract"), T("Processing"), T("Saving")],
            _ => [T("Demuxing"), T("Processing"), T("Muxing")]
        };
        AnalysisStagesPanel.Visibility = Visibility.Collapsed;
        ProcessStagesPanel.Visibility = Visibility.Visible;
        StatusInformationHeader.Visibility = Visibility.Collapsed;
        var cards = new[] { ProcessStageFirst, ProcessStageSecond, ProcessStageThird };
        var texts = new[] { ProcessStageFirstText, ProcessStageSecondText, ProcessStageThirdText };
        var icons = new[] { ProcessStageFirstIcon, ProcessStageSecondIcon, ProcessStageThirdIcon };
        _processWarnings.TryGetValue(module, out var warnings);
        for (int i = 0; i < cards.Length; i++)
        {
            string? warning = null;
            bool warned = warnings is not null && warnings.TryGetValue(i, out warning);
            bool done = i < phase, active = i == phase;
            int? batchCount = null;
            int batchTotal = 0;
            if (_batchProcessPhases.TryGetValue(module, out var batch) && batch.Count > 0)
            {
                batchTotal = batch.Count;
                batchCount = batch.Values.Count(p => p == i);
                done = batch.Values.All(p => p > i);
                active = batchCount > 0;
                if (done) batchCount = batchTotal;
            }
            cards[i].SetResourceReference(Border.BorderBrushProperty, warned ? "HybridSkippedBorder" : done ? "SuccessBorder" : active ? "Accent" : "ThemeBrush_1D5065");
            cards[i].SetResourceReference(Border.BackgroundProperty, warned ? "HybridSkippedBackgroundGlass" : done ? "SuccessBackgroundGlass" : active ? "ActiveStatusBackgroundGlass" : "InactiveStatusBackgroundGlass");
            texts[i].Text = batchCount.HasValue ? labels[i] + $" · {batchCount.Value}/{batchTotal}" : labels[i];
            icons[i].Text = warned ? "!" : done ? "\u2713" : active ? "\u25CF" : "\u25CB";
            string brush = warned ? "HybridSkippedText" : done ? "SuccessText" : active ? "Accent" : "TextMuted";
            texts[i].SetResourceReference(TextBlock.ForegroundProperty, brush);
            icons[i].SetResourceReference(TextBlock.ForegroundProperty, brush);
            cards[i].ToolTip = warned ? T("Processing continued after a warning.") + Environment.NewLine + warning : null;
        }
        if (module == "Generator") UpdateProcessStageWidth();
    }

    private void FinishProcessStages()
    {
        if (_operationCancellation?.IsCancellationRequested == true) { HideProcessStages(); return; }
        if (_finishedStatusModule == _currentModule && _processStageModule == _currentModule)
        {
            if (_finishedStatusFailed)
            {
                if (!_processWarnings.TryGetValue(_currentModule, out var failedStages))
                    _processWarnings[_currentModule] = failedStages = new();
                failedStages.TryAdd(Math.Clamp(_lastProcessPhase, 0, 2), T("Error"));
            }
            ShowProcessStages(_currentModule, 3);
            return;
        }
        if (_processStageModule == _currentModule &&
            _processWarnings.TryGetValue(_currentModule, out var warnings) && warnings.Count > 0)
            ShowProcessStages(_currentModule, 3);
        else HideProcessStages();
    }

    private void ResetProcessStages(string? module = null)
    {
        if (module is null) _rawProcessModules.Clear();
        else _rawProcessModules.Remove(module);
        if (module is null) _processWarnings.Clear();
        else _processWarnings.Remove(module);
        HideProcessStages();
    }

    private void HideProcessStages()
    {
        if (ProcessStagesPanel is not null) ProcessStagesPanel.Visibility = Visibility.Collapsed;
        if (StatusInformationHeader is not null) StatusInformationHeader.Visibility = Visibility.Visible;
        _processStageModule = null;
    }
}


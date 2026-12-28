using DDVT.Toolset.Core.Analysis;
using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private readonly HashSet<CancellationTokenSource> _hdrValidationJobs = new();
    private string? _hdrValidationPath;
    private Task? _hdrValidationTask;
    private Hdr10PlusJsonAnalysis? _injectorHdrAnalysis;
    private string? _injectorValidatedHdrPath;
    private bool _injectorDvValid;

    private void CancelHdrValidation()
    {
        foreach (var job in _hdrValidationJobs.ToArray()) job.Cancel();
        _hdrValidationPath = null;
    }

    private void ScheduleHdrJsonValidation()
    {
        string path = InjectorHdr10PlusPath.Text.Trim();
        if (_hdrValidationTask is { IsCompleted: false } && _hdrValidationPath == path) return;
        if (_injectorValidatedHdrPath == path && _injectorHdrAnalysis is { IsValid: true } cached)
        {
            DetectedValueBadges.Render(InjectorHdrSummary, T("HDR10+ Profile {0}", cached.Profile));
            InjectorHdrSummary.Visibility = Visibility.Visible;
            UpdateMkvToMp4SourceFrame();
            return;
        }
        _injectorHdrAnalysis = null;
        _injectorValidatedHdrPath = null;
        InjectorHdrSummary.Visibility = InjectorHdrWarning.Visibility = Visibility.Collapsed;
        if (path.Length == 0) { UpdateInjectorStartAvailability(); return; }
        if (!FileInputRules.IsJson(path) || !File.Exists(path))
        {
            RejectInjectorHdr(path);
            return;
        }
        _hdrValidationPath = path;
        var cancellation = new CancellationTokenSource();
        _hdrValidationJobs.Add(cancellation);
        UpdateInjectorStartAvailability();
        _hdrValidationTask = ValidateQueuedHdrAsync(path, cancellation);
    }

    private async Task ValidateQueuedHdrAsync(string path, CancellationTokenSource cancellation)
    {
        try
        {
            var analysis = await _analysisQueue.Enqueue(
                () => Hdr10PlusJsonValidator.AnalyzeAsync(path, cancellation.Token), cancellation.Token);
            if (_currentModule != "Injector" || InjectorHdr10PlusPath.Text.Trim() != path) return;
            _injectorHdrAnalysis = analysis;
            _injectorValidatedHdrPath = path;
            if (analysis.IsValid)
            {
                DetectedValueBadges.Render(InjectorHdrSummary, T("HDR10+ Profile {0}", analysis.Profile));
                InjectorHdrSummary.Visibility = Visibility.Visible;
                UpdateMkvToMp4SourceFrame();
            }
            else
            {
                RejectInjectorHdr(path);
            }
            UpdateInjectorStartAvailability();
            UpdateInjectorOptionGroups();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception)
        {
            if (_currentModule == "Injector" && InjectorHdr10PlusPath.Text.Trim() == path)
            {
                RejectInjectorHdr(path);
            }
        }
        finally { _hdrValidationJobs.Remove(cancellation); cancellation.Dispose(); }
    }

    private void RejectInjectorHdr(string path)
    {
        if (InjectorHdr10PlusPath.Text.Trim() != path) return;
        _injectorHdrAnalysis = null;
        _injectorValidatedHdrPath = null;
        InjectorHdrSummary.Visibility = Visibility.Collapsed;
        SetInputWarning(InjectorHdrWarning, T("Please select a supported input ({0}).", "HDR10+ · JSON"));
        UpdateInjectorStartAvailability();
        UpdateInjectorOptionGroups();
    }

    private bool HasValidInjectorHdr() => _injectorHdrAnalysis?.IsValid == true &&
        string.Equals(_injectorValidatedHdrPath, InjectorHdr10PlusPath.Text.Trim(), StringComparison.OrdinalIgnoreCase);
}

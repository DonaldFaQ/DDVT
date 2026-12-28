using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using System.IO;

namespace DDVT.Toolset;

public partial class MainWindow
{
private VideoAnalysisResult? _injectorVideo;
    private RpuAnalysis? _injectorRpu;
private void LockInjector(bool busy)
    {
        if (_currentModule == "Injector")
            InjectorPanel.IsEnabled = InputPath.IsEnabled = BrowseButton.IsEnabled = !busy;
    }

private void UpdateInjectorOptionGroups()
    {
        UpdateRpuEditorAvailability();
        bool video = _injectorVideo is not null;
        bool dv = _injectorDvValid || (_validatedStandaloneDolbyPath is not null &&
            string.Equals(_validatedStandaloneDolbyPath, InjectorRpuPath.Text.Trim(), StringComparison.OrdinalIgnoreCase));
        bool hdr = HasValidInjectorHdr();
        bool metadata = dv || hdr;
        bool showGeneratedDv = CanGenerateInjectorDv && InjectorGenerateDv.IsChecked == true;
        InjectorGeneratedDvTitle.Visibility = showGeneratedDv ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        InjectorDolbyOptions.Visibility = !(!dv && hdr) || showGeneratedDv ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        InjectorOptionsFrame.Visibility = video || metadata ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        InjectorVideoOptionsGroup.Visibility = video ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        InjectorDolbyOptionsGroup.Visibility = metadata ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        InjectorMetadataOptionsGroup.Visibility = dv || showGeneratedDv ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    private bool CanGenerateInjectorDv => string.IsNullOrWhiteSpace(InjectorRpuPath.Text) && HasValidInjectorHdr();
    private bool CanRemoveInjectorHdr10Plus
    {
        get
        {
            string ext = Path.GetExtension(InjectorRpuPath.Text.Trim()).ToLowerInvariant();
            return _injectorVideo?.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase) == true
                && ext is ".bin" or ".xml" or ".hevc" or ".h265";
        }
    }

    private void UpdateInjectorInputModeVisibility()
    {
        UpdateInjectorOptionGroups();
        bool hdrOnly = string.IsNullOrWhiteSpace(InjectorRpuPath.Text) && !string.IsNullOrWhiteSpace(InjectorHdr10PlusPath.Text);
        InjectorDolbyGroup.Text = hdrOnly ? "HDR10+" : "Dolby Vision";
        InjectorGenerateDv.Visibility = hdrOnly ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        UpdateInjectorOptionGroups();
        string ext = Path.GetExtension(InjectorRpuPath.Text.Trim()).ToLowerInvariant();
        bool rpuInput = ext is ".bin" or ".xml";
        bool elInput = ext is ".hevc" or ".h265";
        bool hasSourceHdr10Plus = _injectorVideo?.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase) == true;
        bool showRemove = hasSourceHdr10Plus && (rpuInput || elInput);
        RemoveHdr10Plus.Visibility = showRemove ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    private static async Task AnalyzeHdr10PlusJsonAsync(string json, ToolLocator tools, ProcessRunner runner, CancellationToken token)
    {
        if (!(await Hdr10PlusJsonValidator.AnalyzeAsync(json, token)).IsValid)
            throw new InvalidDataException(T("The file could not be recognized as HDR10+ JSON."));
    }

    private void RenderInjectorSourceBadges(string summary)
    {
        DetectedValueBadges.Render(InjectorSummary, summary);
    }
    private void DisplayInjectorAnalysis()
    {
        if (_injectorVideo is { } video)
        {
            InjectorSummary.Visibility = System.Windows.Visibility.Visible;
            InjectorSummary.Margin = new System.Windows.Thickness(0);
            int.TryParse(video.RpuProfile, out int profile);
            InjectorSummary.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SuccessText");
            RenderInjectorSourceBadges(DemuxPanel.FormatVideoSummary(video, profile, profile is 5 or 7 or 8, video.DetectedFormat.Contains("HDR10+")));
            InjectorAreaWarning.Visibility = System.Windows.Visibility.Collapsed;
            InjectorAreaWarning.Text = "⚠ " + T("Video borders vary. Automatic transfer is disabled.");
            UpdateMkvToMp4SourceFrame();
        }


    }
}

public partial class MainWindow
{
    private void InstallFullEl_Changed(object sender, System.Windows.RoutedEventArgs e)
    {
        if (!IsInitialized || _currentModule != "Injector" || !_injectorIsP7El) return;
        UpdateElInjectionOptions();
        UpdateInjectorOutputPath();
        ShowInjectorConversionNotice();
    }

    private void UpdateElInjectionOptions() => ElInjectionOptions.Visibility = _injectorIsP7El && InstallFullEl.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    private void ShowInjectorConversionNotice()
    {
        if (_injectorDvProfile is not int profile || profile == 8 ||
            (_injectorIsP7El && InstallFullEl.IsChecked == true))
        {
            _lastConversionNotice = null;
            return;
        }
        string path = InjectorRpuPath.Text.Trim();
        if (!File.Exists(path)) return;
        string key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + (_injectorIsP7El && InstallFullEl.IsChecked == true);
        if (_lastConversionNotice == key) return;
        _lastConversionNotice = key;
        ToolMessageDialog.Show(this, T("The Dolby Vision RPU will be converted to Profile 8 during injection."),
            T("Dolby Vision conversion"), ToolMessageKind.Information);
    }
}

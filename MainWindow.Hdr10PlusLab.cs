using System.Windows;
using System.Globalization;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void ApplyHdrLabOptionsLanguage()
    {
        ApplyHdrLabToolTips();
        HdrLabMux.Content = T("Create container");


        HdrLabJson.Content = T("Create HDR10+ JSON");
        HdrLabPlot.Content = T("Create an HDR10+ plot");
        HdrLabMux.ToolTip = HdrLabMux.Content;
        HdrLabJson.ToolTip = HdrLabJson.Content;
        HdrLabPlot.ToolTip = HdrLabPlot.Content;
        HdrLabOutputHeading.Text = T("Output");
        HdrLabOutputBrowse.Content = T("Change output folder …");
        HdrLabOptionsTitle.Text = T("Analysis settings");
        HdrLabSceneHeading.Text = T("Scene detection");
        HdrLabPerformanceHeading.Text = T("Analysis performance");
        HdrLabPictureHeading.Text = T("Active picture");
        HdrLabDeviceLabel.Text = T("Analysis device");
        HdrLabAuto.Content = T("Automatic");
        HdrLabMetricLabel.Text = T("Scene detection method");
        HdrLabHistogram.Content = T("Histogram");
        HdrLabHybrid.Content = T("Hybrid");
        HdrLabThresholdLabel.Text = T("Scene threshold");
        HdrLabLengthLabel.Text = T("Minimum scene length");
        HdrLabCrop.Content = T("Detect active picture");
        HdrLabProbesLabel.Text = T("Crop probes");
        HdrLabSamplingLabel.Text = T("Frame sampling");
        HdrLabScaleLabel.Text = T("Analysis resolution");
        HdrLabSampling.ToolTip = T("Higher sampling values can miss scene cuts between sampled frames.");
        HdrLabScale.ToolTip = T("Lower analysis resolutions can miss small highlights.");
        HdrLabDevice.ToolTip = T("Automatic uses NVIDIA CUDA when available and falls back to CPU.");
    }

    private void HdrLabInputChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!IsInitialized) return;
        if (sender == HdrLabLength) SetInputWarning(HdrLabLengthWarning, null);
        else if (sender == HdrLabProbes) SetInputWarning(HdrLabProbesWarning, null);
    }

    private HdrAnalysisOptions? ReadHdrLabOptions()
    {
        double threshold = Math.Round(HdrLabThreshold.Value);
        bool lengthValid = int.TryParse(HdrLabLength.Text, out int length) && length > 0;
        bool probesValid = int.TryParse(HdrLabProbes.Text, out int probes) && probes >= 0;

        SetInputWarning(HdrLabLengthWarning, lengthValid ? null : T("Check the analysis settings. The threshold must be between 0 and 200, the scene length must be positive, and crop probes must be zero or greater."));
        SetInputWarning(HdrLabProbesWarning, HdrLabCrop.IsChecked != true || probesValid ? null : T("Check the analysis settings. The threshold must be between 0 and 200, the scene length must be positive, and crop probes must be zero or greater."));
        if (!lengthValid || (HdrLabCrop.IsChecked == true && !probesValid)) return null;
        return new(HdrLabDevice.SelectedIndex, HdrLabMetric.SelectedIndex, threshold, length,
            HdrLabCrop.IsChecked == true, probes, (int)Math.Round(HdrLabSampling.Value), (int)Math.Round(HdrLabScale.Value));
    }

    private bool GeneratorHdrMode => GeneratorTypeSwitch?.IsChecked == false;
    private void GeneratorTypeSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_currentModule == "Generator" && _activeOperationCount == 0) NavigateToModule("Generator");
    }

    private void ShowHdrLab()
    {

        HdrLabOptions.Visibility = HdrLabOutputSection.Visibility = Visibility.Collapsed;
        UpdateHdrLabOutput();
        ApplyHdrLabOptionsLanguage();
        InputHelp.Visibility = ModuleNote.Visibility = ModuleStatusCard.Visibility = Visibility.Collapsed;
        RunButton.Visibility = ClearButton.Visibility = Visibility.Visible;
        ShowIdleModuleStatus("Generator");
        ModuleTitle.Text = T("Generator");
        ModuleDescription.Text = T("Experimental HDR10+ Profile A generation from PQ video. Scene analysis uses HDR-Analyze; RGB statistics are sampled.");
        InputHeading.Text = T("Source video · MKV / MP4 / HEVC / H265");
        BrowseButton.Content = T("File …");
        RunButton.Content = T("Generate HDR10+ JSON");
        ClearButton.Content = T("Reset");
        RunButton.IsEnabled = false;
        AfterModuleSwitch(() => QueueSourceValidation(InputPath.Text.Trim()));
        HighlightNavigation("Generator");
    }

    private void HdrLabOutputsChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || HdrLabOutputPath is null || HdrLabMux is null || HdrLabJson is null || HdrLabPlot is null) return;
        HdrLabJson.IsEnabled = HdrLabMux.IsChecked == true;
        RefreshHdrLabOutput();
    }

    private void RefreshHdrLabOutput()
    {
        string input = InputPath.Text.Trim();
        if (!File.Exists(input)) return;
        string folder = Path.GetDirectoryName(HdrLabOutputPath.Text) ?? OutputFolderPreference.GetInitialDirectory(input);
        string ext = HdrLabMux.IsChecked == true ? Path.GetExtension(input) : ".json";
        SetHdrLabOutput(Path.Combine(folder, Path.GetFileNameWithoutExtension(input) + "_[Generated HDR10+]" + ext));
        var names = new List<string> { Path.GetFileName(HdrLabOutputPath.Text) };
        if (HdrLabMux.IsChecked == true && HdrLabJson.IsChecked == true)
            names.Add(Path.GetFileName(Path.ChangeExtension(HdrLabOutputPath.Text, ".json")));
        if (HdrLabPlot.IsChecked == true) names.Add(Path.GetFileName(Path.ChangeExtension(HdrLabOutputPath.Text, ".png")));
        HdrLabOutputPreview.Text = T("Outputs ({0})   ", names.Count).TrimEnd() + Environment.NewLine + string.Join(Environment.NewLine, names);
    }

    private string? _hdrLabOutputSource;

    private void UpdateHdrLabOutput()
    {
        if (HdrLabOutputPath is null) return;
        string input = InputPath.Text.Trim();
        if (string.Equals(input, _hdrLabOutputSource, StringComparison.OrdinalIgnoreCase)) return;
        _hdrLabOutputSource = input;
        if (!File.Exists(input))
        {
            HdrLabOutputPath.Text = HdrLabOutputFolder.Text = HdrLabOutputPreview.Text = "";
            return;
        }
        try
        {
            string folder = OutputFolderPreference.GetInitialDirectory(input);
            string output = Path.Combine(folder, Path.GetFileNameWithoutExtension(input) + "_[Generated HDR10+].json");
            SetHdrLabOutput(output);
            RefreshHdrLabOutput();
        }
        catch (ArgumentException) { HdrLabOutputPath.Text = ""; }
    }

    private void SetHdrLabOutput(string output)
    {
        HdrLabOutputPath.Text = output;
        string folder = Path.GetDirectoryName(output) ?? "";
        HdrLabOutputFolder.Text = T("Output   ") + folder;
        HdrLabOutputFolder.ToolTip = folder;
        HdrLabOutputPreview.Text = Path.GetFileName(output);
    }

    private void BrowseHdrLabOutput(object sender, RoutedEventArgs e)
    {
        string output = HdrLabOutputPath.Text.Trim();
        string input = InputPath.Text.Trim();
        if (!File.Exists(input)) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = T("Select output folder"),
            InitialDirectory = OutputFolderPreference.GetDialogDirectory(output, input)
        };
        if (dialog.ShowDialog(this) != true) return;
        if (!OutputFolderPreference.RememberSelectedPath(dialog.FolderName, input))
            ToolMessageDialog.ShowFolderSaveWarning(this);
        SetHdrLabOutput(Path.Combine(dialog.FolderName, string.IsNullOrEmpty(output)
            ? Path.GetFileNameWithoutExtension(input) + "_[Generated HDR10+].json" : Path.GetFileName(output)));
        RefreshHdrLabOutput();
    }
    private async Task RunHdrLabAsync()
    {
        string input = InputPath.Text.Trim();
        if (!File.Exists(input) || _activeOperationCount != 0) return;
        var options = ReadHdrLabOptions();
        if (options is null) return;
        string output = HdrLabOutputPath.Text.Trim();
        if (output.Length == 0) return;
        bool mux = HdrLabMux.IsChecked == true;
        if (mux && Path.GetExtension(input).ToLowerInvariant() is not (".mkv" or ".mp4"))
        {
            ToolMessageDialog.Show(this, T("Please select a supported input ({0}).", "MKV / MP4"), T("HDR10+ Generator"), ToolMessageKind.Warning);
            return;
        }
        string jsonOut = Path.ChangeExtension(output, ".json"), plotOut = Path.ChangeExtension(output, ".png");
        var extras = new List<string>();
        if (mux && HdrLabJson.IsChecked == true) extras.Add(jsonOut);
        if (HdrLabPlot.IsChecked == true) extras.Add(plotOut);
        var approved = ConfirmOutputFiles(extras.Append(output), input);
        if (approved is null) return;
        bool replace = approved.Contains(Path.GetFullPath(output));
        using var operation = BeginCancelableOperation();
        var token = operation.Token;
        SetOperationRunning(true);
        HdrLabOptions.IsEnabled = HdrLabOutputSection.IsEnabled = false;
        var log = new AnalysisDebugLog(input, "HDR10+ Lab", T("HDR10+ Generator"));
        try
        {
            SetMediaInfoProgressBadge(T("Analyzing HDR10+ scenes …"));
            RpuProgressBar.IsIndeterminate = true;
            StatusProgressPanel.Visibility = RpuProgressBar.Visibility = Visibility.Visible;
            using var temp = TempArtifactRegistry.BeginOperation();
            string staged = Path.Combine(temp.DirectoryPath, "hdr10plus.json");
            var tools = new ToolLocator();
            var runner = new ProcessRunner { DebugLog = log };
            TrackToolProgress(runner, _generatorVideo, token);
            await Hdr10PlusLabGenerator.GenerateAsync(input, staged, temp.DirectoryPath,
                tools, runner, operation.Token, options, percent => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (token.IsCancellationRequested || _currentModule != "Generator" || !GeneratorHdrMode) return;
                    StatusProgressPanel.Visibility = RpuProgressBar.Visibility = Visibility.Visible;
                    RpuProgressBar.IsIndeterminate = false;
                    RpuProgressBar.Value = percent;
                    StatusProgressText.Text = $"{percent:0} %";
                })));
            operation.Token.ThrowIfCancellationRequested();
            string plot = Path.Combine(temp.DirectoryPath, "plot.png");
            if (extras.Contains(plotOut))
                await new MediaInfoOperations(tools, runner).CreateHdr10PlusPlotAsync(input, plot, operation.Token, generatedJson: staged);
            if (mux)
            {
                var request = new InjectorRequest(input, output, null, staged, null, 0, FixSceneCuts: false,
                    MuxContainer: true, PreserveSource: true);
                await new InjectorWorkflow(tools, runner).RunAsync(request, operation.Token,
                    overwriteApproved: approved.Contains(Path.GetFullPath(output)));
            }
            foreach (string target in mux ? extras : extras.Append(output))
            {
                operation.Token.ThrowIfCancellationRequested();
                string destination = StageOutputPath(target);
                try { File.Copy(target == plotOut ? plot : staged, destination); File.Move(destination, target, approved.Contains(Path.GetFullPath(target))); }
                finally { if (File.Exists(destination)) File.Delete(destination); }
            }
            log.Write("Operation finished", output);
            SetOperationOutcome(true, "Generator");
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) { log.Write("Cancelled", input); }
        catch (UnsupportedVideoInputException)
        {
            SetInputWarning(SourceInputWarning, T("Select a PQ HDR10 video."));
        }
        catch (Exception ex)
        {
            log.Write("Operation failed", ex.ToString());
            SetOperationOutcome(false, "Generator");
            ToolMessageDialog.Show(this, ex.Message, T("HDR10+ Generator"), ToolMessageKind.Error);
        }
        finally
        {
            SetOperationRunning(false);
            HdrLabOptions.IsEnabled = HdrLabOutputSection.IsEnabled = true;
            if (_currentModule == "Generator" && GeneratorHdrMode) RunButton.IsEnabled = File.Exists(InputPath.Text.Trim());
        }
    }
}

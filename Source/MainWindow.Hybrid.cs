using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using Microsoft.Win32;
using System.Windows;
using System.Globalization;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private bool _hybridDvInitialized, _hybridHdrInitialized, _configuringHybridModes, _hybridHdrModeChosen, _hybridBatchDefaultsApplied;
    private bool _hybridBatchStarting;
    private bool? _hybridSingleSceneFix;
    private DvChoice? _preferredHybridDv;
    private bool _hybridDvExplicit, _hybridHdrExplicit;

    private void HybridPreferenceClick(object sender, RoutedEventArgs e)
    {
        if (sender == HybridDv) _hybridDvExplicit = true;
        if (sender == HybridHdr) _hybridHdrExplicit = true;
    }
    private enum DvChoice { Off, Keep, Import, GenerateSource, GenerateDonor }
    private DvChoice SelectedDv => HybridDv.IsChecked == true &&
        HybridDvMode.SelectedItem is System.Windows.Controls.ComboBoxItem { Tag: DvChoice choice }
        ? choice : DvChoice.Off;
    private bool EditDv => SelectedDv is DvChoice.Import or DvChoice.GenerateSource or DvChoice.GenerateDonor;
    private bool HasHybridAction => (!HybridBatchMode && _hybridVideo is not null) ||
        SelectedDv != DvChoice.Off || (HybridTwoFolders ? HybridAssigned.Any(p => p.Source.Video.HasDolbyVision) : _hybridVideo?.HasDolbyVision == true) ||
        SourceHasHdr || UseDonorHdr || HybridMux.IsChecked == true ||
        HybridBatchMode && HybridHdr.IsChecked == true;
    private bool HybridSelectedAssignmentsValid()
    {
        if (!HybridTwoFolders) return true;
        var selected = HybridPairs().Select(pair => pair.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return HybridAssigned.Where(pair => selected.Contains(pair.Source.Path)).All(pair => pair.IsValid);
    }
    private bool SourceHasHdr => HybridTwoFolders ? HybridAssigned.Any(p => p.Source.Hdr10Plus) : _hybridVideo?.HasHdr10Plus == true;
    private bool DonorHasHdr => HybridTwoFolders ? HybridAssigned.Any(p => p.Donor?.Hdr10Plus == true) : _hybridDonor?.HasHdr10Plus == true;

    private void ConfigureHybridHdr()
    {
        if (_hybridVideo is null && !HybridBatchMode) return;
        HybridVideoOptionsGroup.Visibility = Visibility.Visible;
        bool sourceDv = HybridTwoFolders ? HybridAssigned.Any(p => p.Source.Video.HasDolbyVision) : _hybridVideo?.HasDolbyVision == true;
        bool donorDv = HybridTwoFolders ? HybridAssigned.Any(p => p.Donor?.Video.HasDolbyVision == true) : _hybridDonor?.HasDolbyVision == true;
        bool solo = HybridInputFile(false).Length == 0;
        bool generateOnly = solo && SourceHasHdr && !sourceDv;
        _configuringHybridModes = true;
        HybridDvMode.Items.Clear();
        void Add(DvChoice choice, string label)
        {
            var item = new System.Windows.Controls.ComboBoxItem { Content = label, Tag = choice };
            HybridDvMode.Items.Add(item);
            if (_preferredHybridDv == choice) HybridDvMode.SelectedItem = item;
        }
        if (sourceDv || HybridBatchMode) Add(DvChoice.Keep, T("Keep source video Dolby Vision"));
        if (donorDv || HybridBatchMode) Add(DvChoice.Import, T("Use metadata video Dolby Vision"));
        if (SourceHasHdr || HybridBatchMode) Add(DvChoice.GenerateSource, T("Generate from source video HDR10+"));
        if (DonorHasHdr || HybridBatchMode) Add(DvChoice.GenerateDonor, T("Generate from metadata video HDR10+"));
        HybridDvGroup.Visibility = HybridDvMode.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_preferredHybridDv is null)
        {
            foreach (System.Windows.Controls.ComboBoxItem item in HybridDvMode.Items)
                if (item.Tag is DvChoice.Import) { HybridDvMode.SelectedItem = item; break; }
        }
        if (HybridDvMode.SelectedIndex < 0 && HybridDvMode.Items.Count > 0) HybridDvMode.SelectedIndex = 0;

        _configuringHybridModes = false;
        HybridDv.Content = HybridDvMode.Items.Count > 1 ? T("Dolby Vision") :
            sourceDv ? T("Keep Dolby Vision") : donorDv ? T("Use metadata video Dolby Vision") : T("Generate Dolby Vision from HDR10+");
        HybridDv.ToolTip = OptionTooltips.Text("HybridDv");
        HybridDvMode.ToolTip = T("Select the Dolby Vision source.");
        if (!_hybridDvInitialized && HybridDvMode.Items.Count > 0)
        {
            HybridDv.IsChecked = RememberedToggle(nameof(HybridDv), sourceDv || donorDv || generateOnly);
            _hybridDvInitialized = true;
        }
        HybridCm.Visibility = SelectedDv is DvChoice.GenerateSource or DvChoice.GenerateDonor ? Visibility.Visible : Visibility.Collapsed;
        HybridGenerationHint.Text = T("HDR10+ metadata will be converted to Dolby Vision.");
        HybridGenerationHint.Visibility = generateOnly && HybridDv.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        bool showHdr = HybridBatchMode || SourceHasHdr || DonorHasHdr;
        HybridHdrGroup.Visibility = showHdr ? Visibility.Visible : Visibility.Collapsed;
        if (!showHdr)
        {
            _configuringHybridModes = true;
            try { HybridHdr.IsChecked = false; }
            finally { _configuringHybridModes = false; }
            _hybridHdrInitialized = false;
        }
        if (HybridDvMode.Items.Count == 0)
        {
            _configuringHybridModes = true;
            try { HybridDv.IsChecked = false; }
            finally { _configuringHybridModes = false; }
            _hybridDvInitialized = false;
        }
        HybridHdr.Content = SourceHasHdr ? T("Keep HDR10+") : T("Use HDR10+");
        HybridHdrSource.Content = T("Keep source video HDR10+");
        HybridHdrDonor.Content = T("Use metadata video HDR10+");
        HybridHdrMode.Visibility = (HybridBatchMode || SourceHasHdr && DonorHasHdr) && HybridHdr.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (!_hybridHdrModeChosen && _hybridHdrInitialized && DonorHasHdr)
        {
            _configuringHybridModes = true;
            HybridHdrMode.SelectedIndex = 1;
            _configuringHybridModes = false;
        }
        if (!_hybridHdrInitialized && (HybridBatchMode || SourceHasHdr || DonorHasHdr))
        {
            _configuringHybridModes = true;
            HybridHdrMode.SelectedIndex = DonorHasHdr || HybridBatchMode ? 1 : 0;
            _configuringHybridModes = false;
            HybridHdr.IsChecked = RememberedToggle(nameof(HybridHdr), true);
            _hybridHdrInitialized = true;
        }
        if (!HybridBatchMode) _hybridBatchDefaultsApplied = false;
        else
        {
            _configuringHybridModes = true;
            try
            {
                if (!_hybridBatchDefaultsApplied)
                {
                    if (!_hybridDvExplicit)
                    {
                        HybridDv.IsChecked = RememberedToggle(nameof(HybridDv), true);
                        foreach (System.Windows.Controls.ComboBoxItem item in HybridDvMode.Items)
                            if (item.Tag is DvChoice.Import) { HybridDvMode.SelectedItem = item; break; }
                        _preferredHybridDv = DvChoice.Import;
                    }
                    if (!_hybridHdrExplicit)
                    {
                        HybridHdr.IsChecked = RememberedToggle(nameof(HybridHdr), true);
                        HybridHdrMode.SelectedIndex = 1;
                    }
                    _hybridBatchDefaultsApplied = true;
                }
            }
            finally { _configuringHybridModes = false; }
        }
    }

    private bool UseDonorHdr => HybridHdr.IsChecked == true && (HybridBatchMode ? HybridHdrMode.SelectedIndex == 1 : DonorHasHdr &&
        (!SourceHasHdr || HybridHdrMode.SelectedIndex == 1));
    private void HybridBrowseClick(object sender, RoutedEventArgs e)
    {
        if (_sourceChangesLocked) return;
        var dialog = new OpenFileDialog { Filter = T("Source video files") + "|*.mkv;*.mp4", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) HybridSource.Text = dialog.FileName;
    }

    private void HybridDrop(object sender, DragEventArgs e)
    {
        if (_sourceChangesLocked) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) HybridSource.Text = files[0];
    }

    private static bool IsHybridVideoFile(string path) => File.Exists(path) &&
        Path.GetExtension(path).ToLowerInvariant() is ".mkv" or ".mp4";


    private static bool IsHybridProfile5(VideoAnalysisResult? video) => video is not null &&
        (video.RpuProfile == "5" || System.Text.RegularExpressions.Regex.IsMatch(video.DolbyVisionProfile,
            @"\bProfile\s+5\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    private void SetHybridProfile5SourceWarning()
    {
        SetInputWarning(SourceInputWarning, T("⚠ Dolby Vision Profile 5 cannot serve as the source video. Select a video with a compatible base layer."));

    }
    private void ShowHybridProfile5Warning()
    {
        if (FolderInputMode) { DolbyVisionProfile5Notice.Visibility = Visibility.Collapsed; return; }
        SetDolbyVisionNoticeStyle(false);
        DolbyVisionProfile5Notice.Text = T("⚠ Dolby Vision Profile 5 cannot serve as the source video. Select a video with a compatible base layer.");
        DolbyVisionProfile5Notice.Visibility = Visibility.Visible;
        RemoveDuplicateStatusWarning(DolbyVisionProfile5Notice.Text);
    }
    private async void HybridStartClick(object sender, RoutedEventArgs e)
    {
        if (HybridBatchMode)
        {
            if (_hybridBatchStarting || _activeOperationCount > 0) return;
            _hybridBatchStarting = true;
            HybridStart.IsEnabled = false;
            try
            {
                WorkflowStatus(1, T("Checking outputs …"), true);
                // Let WPF render the status before the potentially slow file and disk checks.
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                await RunHybridBatchAsync();
            }
            catch (Exception ex)
            {
                ClearHybridPairingStatus();
                ToolMessageDialog.Show(this, ex.Message, T("Hybrid"), ToolMessageKind.Error);
            }
            finally
            {
                _hybridBatchStarting = false;
                UpdateHybridAvailability();
                if (_activeOperationCount == 0) QueueIdleBadge();
            }
            return;
        }
        if (_activeOperationCount > 0 || IsHybridProfile5(_hybridVideo)) return;
        string input = InputPath.Text.Trim(), donor = HybridSource.Text.Trim(), output = HybridOutput.Text.Trim();
        if (!File.Exists(input) || (donor.Length > 0 && !File.Exists(donor)) || string.IsNullOrWhiteSpace(output) ||
            !HasHybridAction || _hybridVideo is null || (donor.Length > 0 && _hybridDonor is null))
        {
            SetInputWarning(!File.Exists(input) ? SourceInputWarning : !File.Exists(donor) && donor.Length > 0 ? HybridSourceWarning : HybridOutputWarning, T("Please select a supported input ({0}).", "MKV / MP4"));
            return;
        }
        if (HybridAreaEnabled.IsChecked == true && HybridAreaMode.SelectedIndex == 0 &&
            _hybridVideo.DetectedAreaValues is null)
        {
            SetInputWarning(SourceInputWarning, T("Source Active Area analysis is not available."));
            return;
        }
        int delay = 0;
        if (HybridDelayEnabled.IsChecked == true)
            int.TryParse(HybridDelay.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out delay);
        if (!CheckOperationSpace(new[] { output }, input)) return;
        var approved = ConfirmOutputFiles(new[] { output }, input, donor);
        if (approved is null) return;
        bool started = false, succeeded = false;
        CancellationToken operationToken = default;
        HybridRunLog? report = null, fileReport = null;
        try
        {
            report = new HybridRunLog(input, 1, single: true);
            fileReport = report.CreatePair(1);
            fileReport.BeginPair(1, 1, input, donor, output);
            using var operation = BeginCancelableOperation();
            var token = operationToken = operation.Token;
            using var temp = TempArtifactRegistry.BeginOperation();


            SetOperationRunning(true); started = true;
            HybridOptions.IsEnabled = false;
            ConfigureWorkflowFooter();
            WorkflowStatus(1, T("Analyzing Dolby Vision …"), true);
            await RunHybridFileAsync(input, donor, output, _hybridVideo, _hybridDonor, delay, token,
                approved.Contains(Path.GetFullPath(output)), logStep: fileReport.Step, logReset: fileReport.ResetOption);
            fileReport.Result("Completed successfully.");
            GlobalStatus.Text = T("Completed successfully: ") + output;
            succeeded = true;
            SetOperationOutcome(true, "Hybrid");
        }
        catch (OperationCanceledException) when (operationToken.IsCancellationRequested) { fileReport?.Result("Cancelled"); WorkflowStatus(-1, T("Cancelled")); }
        catch (Exception ex)
        {
            fileReport?.Diagnostic("Error", ex.ToString());
            fileReport?.Result("Processing failed.");
            SetOperationOutcome(false, "Hybrid");
            WorkflowStatus(1, ex.Message, error: true);
            ToolMessageDialog.Show(this, ex.Message, T("Injector error"), ToolMessageKind.Error);
        }
        finally
        {
            fileReport?.Dispose();
            if (report is not null)
            {
                report.Finish(succeeded ? 1 : 0, succeeded ? 0 : 1, succeeded ? "Completed" : "Incomplete");
                report.Dispose();
            }
            if (started) { HybridOptions.IsEnabled = true; SetOperationRunning(false); UpdateHybridAvailability(); }
            if (succeeded && !RenderModuleResults()) WorkflowStatus(3, GlobalStatus.Text);
        }
    }
    private async Task RunHybridFileAsync(string input, string donor, string output,
        VideoAnalysisResult sourceVideo, VideoAnalysisResult? donorVideo, int delay, CancellationToken token, bool overwrite, HybridPair? pair = null, Action<string>? logStep = null, Action<string, string>? logReset = null, HybridPairPlan? plan = null, Action<string>? stage = null, Action<double?>? progress = null)
    {
        if (plan is null && HybridAreaEnabled.IsChecked == true && HybridAreaMode.SelectedIndex == 0 &&
            sourceVideo.DetectedAreaValues is null)
            throw new InvalidOperationException(T("Source Active Area analysis is not available."));
        using var temp = TempArtifactRegistry.BeginOperation();
        var tools = new ToolLocator();
        var runner = new ProcessRunner(plan is null ? null : new DDVT.Toolset.Core.Analysis.AnalysisDebugLog(input, "Hybrid", "Processing")) { CaptureFileToolProgress = true, ReportFfmpegProgress = true };
        if (plan is not null) TrackProcessStages(runner, token, input, "Hybrid");
        if (stage is null && logStep is not null)
        {
            runner.CommandStarting += (exe, args) => logStep("Starting " + Path.GetFileName(exe) + " " + string.Join(" ", args.Select(a => "\"" + a + "\"")));
            runner.Trace = (kind, detail) =>
            {
                if (kind == "PROCESS RESULT") logStep("Tool result: " + (detail ?? "").Split('\n')[0].Trim());
            };
        }
        if (stage is not null)
        {
            runner.CommandStarting += (exe, args) =>
            {
                string name = Path.GetFileName(exe);
                logStep?.Invoke("Starting " + name + " " + string.Join(" ", args.Select(a => "\"" + a + "\"")));
                string label = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant() switch
                {
                    "mkvmerge" or "mp4box" => T("Muxing output …"),
                    "mkvextract" => T("Extracting video …"),
                    "dovi_tool" when args.Contains("inject-rpu") => T("Injecting Dolby Vision …"),
                    "dovi_tool" when args.Contains("extract-rpu") => T("Extracting RPU …"),
                    _ => T("Processing …")
                };
                                Dispatcher.BeginInvoke(new Action(() => { stage(label); progress?.Invoke(null); }));
            };
            if (progress is not null)
            {
                long frames = ProgressFrames(sourceVideo);
                double duration = sourceVideo.DurationSeconds;
                int lastPercent = -1;
                int progressStep = 0;
                runner.CommandStarting += (_, _) =>
                {
                    Interlocked.Increment(ref progressStep);
                    Interlocked.Exchange(ref lastPercent, -1);
                };
                runner.OutputReceived += (_, e) =>
                {
                    int step = Volatile.Read(ref progressStep);
                    string tool = Path.GetFileNameWithoutExtension(e.ExecutablePath).ToLowerInvariant();
                    if (ReadToolProgress(tool, e.Text, frames, duration) is not double value) return;
                    int percent = (int)Math.Clamp(value, 0, 100);
                    if (Interlocked.Exchange(ref lastPercent, percent) == percent) return;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (step == Volatile.Read(ref progressStep)) progress(percent);
                    }));
                };
            }
            runner.Trace = (kind, detail) =>
            {
                if (kind == "PROCESS RESULT") logStep?.Invoke("Tool result: " + (detail ?? "").Split('\n')[0].Trim());
            };
        }
        bool sourceHasHdr = sourceVideo.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase);
        bool donorHasHdr = donorVideo?.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase) == true;
        bool useDonorHdr = plan is not null ? plan.ImportHdr : UseDonorHdr && donorHasHdr;
        var dv = plan?.Dv ?? SelectedDv;
        bool outputHasDv = dv switch
        {
            DvChoice.Keep => sourceVideo.HasDolbyVision,
            DvChoice.Import => donorVideo?.HasDolbyVision == true,
            DvChoice.GenerateSource or DvChoice.GenerateDonor => true,
            _ => false
        };
        if (plan is null && !outputHasDv)
        {
            if (HybridL6Enabled.IsChecked == true)
                logReset?.Invoke("Level 6 metadata", "Disabled because the output has no Dolby Vision RPU");
            if (pair?.EditedArea is not null)
                logReset?.Invoke("Active Area", "Not applied because the output has no Dolby Vision RPU");
            if (pair?.SceneDelay is not null)
                logReset?.Invoke("Scene-cut delay", "Not applied because the output has no Dolby Vision RPU");
        }
        if (plan is not null) delay = plan.Delay;

            if (plan is null) TrackToolProgress(runner, sourceVideo, token, donorVideo, donor);
            bool importHdr = useDonorHdr, removeHdr = sourceHasHdr && (plan is not null ? !plan.KeepHdr || importHdr : HybridHdr.IsChecked != true || importHdr);
            bool edit = plan is not null ? dv is DvChoice.Import or DvChoice.GenerateSource or DvChoice.GenerateDonor || (dv == DvChoice.Keep && (plan.Area is not null || plan.FixScenes || plan.L6Mode != 0 || plan.Delay != 0)) : EditDv || (SelectedDv == DvChoice.Keep && (pair?.EditedArea != null || HybridAreaEnabled.IsChecked == true ||
                (CanUseHybridL6 && HybridL6Enabled.IsChecked == true) || HybridSceneFix.IsChecked == true || HybridDelayEnabled.IsChecked == true));
            string? sharedDonorStream = null;
            if (DDVT.Toolset.Core.Settings.ProcessingSettings.FastMode && dv == DvChoice.Import &&
                importHdr && donorVideo?.StreamLayout?.IsDualLayer != true && Path.GetExtension(donor).ToLowerInvariant() is ".mkv" or ".mp4")
            {
                sharedDonorStream = Path.Combine(temp.DirectoryPath, "shared-donor.hevc");
                await new ContainerStreamExtractor(tools, runner).ExtractVideoAsync(donor,
                    donorVideo?.StreamLayout is { IsDualLayer: true } layers ? layers.EnhancementLayerIndex : null,
                    sharedDonorStream, token);
            }
            string? rpu = null;
            if (dv == DvChoice.Import)
            {
                rpu = Path.Combine(temp.DirectoryPath, "donor-rpu.bin");
                var extractor = new RpuExtractor(tools, runner);
                if (sharedDonorStream is not null)
                    await extractor.ExtractFromHevcAsync(sharedDonorStream, rpu, 2, cancellationToken: token);
                else
                    await extractor.ExtractFromContainerAsync(donor,
                        donorVideo?.StreamLayout is { IsDualLayer: true } layers ? layers.EnhancementLayerIndex : null, rpu, 2, cancellationToken: token,
                        singleVideo: donorVideo?.VideoCount == "1");
                logStep?.Invoke("Dolby Vision RPU extracted from the metadata video");
            }
            async Task<string> ExtractHdr(string path, string name)
            {
                string hdr = Path.Combine(temp.DirectoryPath, name);
                await new Hdr10PlusStreamExtractor(tools, runner).ExtractAsync(path == donor && sharedDonorStream is not null ? sharedDonorStream : path, null, hdr, token);
                if (!File.Exists(hdr) ||
                    !(await Hdr10PlusJsonValidator.AnalyzeAsync(hdr, token)).IsValid)
                    throw new InvalidDataException(T("The file could not be recognized as HDR10+ JSON."));
                logStep?.Invoke("HDR10+ metadata extracted from " + (path == input ? "the source video" : "the metadata video"));
                return hdr;
            }
            string? donorJson = importHdr || dv == DvChoice.GenerateDonor ? await ExtractHdr(donor, "donor-hdr.json") : null;
            string? generation = dv == DvChoice.GenerateSource ? await ExtractHdr(input, "source-hdr.json") :
                dv == DvChoice.GenerateDonor ? donorJson : null;
            if (plan is null) WorkflowStatus(2, T("Injecting metadata …"), true);
            ActiveArea? area = plan is not null ? plan.Area : pair is not null ? (edit ? pair.EditedArea : null) : !edit || HybridAreaEnabled.IsChecked != true ? null :
                HybridAreaMode.SelectedIndex == 0 ? sourceVideo.DetectedAreaValues :
                ReadManualActiveArea(HybridLeft, HybridTop, HybridRight, HybridBottom);
            bool sourceIsMp4 = Path.GetExtension(input).Equals(".mp4", StringComparison.OrdinalIgnoreCase);
            bool mp4Selected = (plan?.Mux ?? HybridMux.IsChecked == true) && sourceIsMp4;
            bool convertMp4 = mp4Selected && (HybridMp4Audio.IsChecked == true || HybridFakeP5.IsChecked == true);
            if (convertMp4 && string.Equals(Path.GetFullPath(input), Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(T("Output must not overwrite the source video."));
            string intermediate = convertMp4 ? Path.Combine(temp.DirectoryPath, "hybrid" + Path.GetExtension(input)) : output;
            var request = new InjectorRequest(input, intermediate, rpu, importHdr ? donorJson : null, area, delay,
                RemoveHdr10Plus: removeHdr, DvProfile: dv is DvChoice.Import or DvChoice.GenerateSource or DvChoice.GenerateDonor ? 8 : null, VideoAnalysis: sourceVideo,
                RemoveDv: sourceVideo.HasDolbyVision && dv is DvChoice.Import or DvChoice.GenerateSource or DvChoice.GenerateDonor, PreserveSource: true, RpuDelay: dv == DvChoice.GenerateSource ? 0 : delay,
                GenerationJson: generation, HdrToDvConfig: generation is null ? null : DemuxWorkflow.GenerationConfig(sourceVideo, HybridCm.SelectedIndex == 0),
                TargetFps: plan is not null ? plan.Fps : HybridFpsEnabled.IsChecked == true ? HybridFps.SelectedIndex switch { 0 => "24000/1001", 1 => "24", 2 => "25", _ => null } : null, L6Mode: plan is not null ? plan.L6Mode : edit && CanUseHybridL6 && HybridL6Enabled.IsChecked == true ? HybridL6.SelectedIndex + 1 : 0, FixSceneCuts: plan is not null ? plan.FixScenes : edit && (pair is null ? HybridSceneFix.IsChecked == true : pair.SceneDelay.HasValue), MuxContainer: plan?.Mux ?? HybridMux.IsChecked == true);
            stage?.Invoke(T("Injecting metadata …"));
                await new InjectorWorkflow(tools, runner).RunAsync(request, token, muxing: () => { logStep?.Invoke("Starting output muxing"); if (plan is null) WorkflowStatus(2, request.MuxContainer ? T("Muxing output …") : T("Saving"), true); stage?.Invoke(request.MuxContainer ? T("Muxing output …") : T("Saving")); }, overwriteApproved: convertMp4 ? false : overwrite, stepCompleted: logStep,
                    copyProgress: progress is null ? null : value => Dispatcher.BeginInvoke(new Action(() => progress(value))));
            if (convertMp4)
            {
                var convertedVideo = await new VideoAnalyzer(tools, runner, "Hybrid").AnalyzeAsync(intermediate, token, analyzeActiveArea: false);
                var identity = await new MediaFileIdentityProvider().CreateAsync(intermediate, token);
                var options = new Mp4OptionsData(HybridMp4Audio.IsChecked == true ? HybridMp4AudioMode.SelectedIndex + 1 : 0,
                    HybridFakeP5.IsChecked == true && convertedVideo.RpuProfile.StartsWith("8", StringComparison.Ordinal));
                await new RemoverWorkflow(tools, runner).RunAsync(new RemoverSource(identity, convertedVideo), new Removal(),
                    output, overwrite, _ => stage?.Invoke(T("Muxing output …")), _ => { }, token, options, allowMp4Input: sourceIsMp4);
            }
    }

}
public partial class MainWindow
{
    private void HybridBrowseOutputClick(object sender, RoutedEventArgs e)
    {
        string input = InputPath.Text.Trim();
        string output = HybridOutput.Text.Trim();
        string? initial = HybridBatchMode ? output : Path.GetDirectoryName(output);
        var dialog = new OpenFolderDialog
        {
            Title = T("Select output folder"),
            InitialDirectory = DDVT.Toolset.Core.Settings.OutputFolderPreference.GetDialogDirectory(initial, input)
        };
        if (dialog.ShowDialog(this) != true) return;
        if (!DDVT.Toolset.Core.Settings.OutputFolderPreference.RememberSelectedPath(dialog.FolderName, input))
            ToolMessageDialog.ShowFolderSaveWarning(this);
        HybridOutput.Text = HybridBatchMode ? dialog.FolderName : Path.Combine(dialog.FolderName, Path.GetFileName(output));
    }
    private bool HybridInputKindsConflict
    {
        get
        {
            string source = InputPath.Text.Trim().Trim('"');
            string metadata = HybridSource.Text.Trim().Trim('"');
            return Directory.Exists(source) && File.Exists(metadata) ||
                   File.Exists(source) && Directory.Exists(metadata);
        }
    }

    private bool ValidateHybridInputKinds(bool sourceChanged)
    {
        string message = T("⚠ A folder and a video file cannot be combined. Select folders for both inputs or individual video files.");
        foreach (var warning in new[] { SourceInputWarning, HybridSourceWarning })
            if (warning.Text == message) SetInputWarning(warning, null);
        if (!HybridInputKindsConflict) return true;

        _sourceValidation?.Cancel();
        _hybridSourceCancellation?.Cancel();
        _hybridDonorCancellation?.Cancel();
        HideHybridBatchList();
        SetInputWarning(sourceChanged ? SourceInputWarning : HybridSourceWarning, message, allowFolder: true);
        return false;
    }

    private void HybridSourceChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (IsInitialized && !_hybridResetting && _currentModule == "Hybrid")
        {
            _hybridDonor = null;
            HybridSourceSummary.Inlines.Clear();
            HybridRpuAreaSummary.Inlines.Clear();
            HybridSourceInfo.Inlines.Clear();
            HybridSourceWarning.Inlines.Clear();
            HybridSourceSummary.Visibility = HybridRpuAreaSummary.Visibility =
                HybridSourceInfo.Visibility = HybridSourceWarning.Visibility = Visibility.Collapsed;
            ClearFolderInputWarnings();
            if (!ValidateHybridInputKinds(sourceChanged: false)) { UpdateHybridAvailability(); return; }
            CheckHybridBatchNotice();
            UpdateHybridOutput();
            ScheduleHybridAnalysis(sourceChanged: true);
            ScheduleHybridAnalysis(sourceChanged: false);
        }
    }

    private void ShowHybridControls()
    {
        CheckHybridBatchNotice();
        HybridPanel.Visibility = Visibility.Visible;
        _beforeWorkflow = CaptureMediaInfoFooter();
        ConfigureWorkflowFooter();
        InputHeading.FontSize = 16;
        InputHeading.Text = T("Source video or folder");
        InputHelp.Visibility = ModuleNote.Visibility = Visibility.Collapsed;
        HybridSourceLabel.Text = T("Metadata source video or folder");
        BrowseButton.Content = T("File …");
        HybridBrowse.Content = T("File …");
        HybridBrowseFolder.Content = HybridSourceFolder.Content = T("Folder …");
        HybridVideoGroup.Text = T("Video");
        HybridOutputGroup.Text = T("Output");
        HybridDv.Content = T("Dolby Vision");
        HybridHdr.Content = SourceHasHdr ? T("Keep HDR10+") : T("Use HDR10+");
        HybridDelayEnabled.Content = T("Apply frame delay");
        HybridDelayHint.Text = T("Delay (frames) · positive = duplicate frames, negative = remove frames").Replace(" · ", Environment.NewLine);
        HybridFpsEnabled.Content = T("Change frame rate");
        HybridAreaEnabled.Content = T("Edit Active Area");
        HybridAreaDetected.Content = T("Use detected video borders");
        HybridAreaUnchanged.Content = T("Leave unchanged");
        HybridAreaManual.Content = T("Set Active Area manually");
        HybridLeftLabel.Text = T("Left"); HybridTopLabel.Text = T("Top");
        HybridRightLabel.Text = T("Right"); HybridBottomLabel.Text = T("Bottom");
        HybridSceneFix.Content = T("Fix RPU scene-cut flags");
        HybridL6Enabled.Content = T("Level 6 Metadata");
        HybridL6Video.Content = T("Video to RPU"); HybridL6Rpu.Content = T("RPU to Video");
        HybridMux.Content = T("Mux into container");
        HybridMux.ToolTip = T("Keep the source container. MP4 options apply only to MP4 sources.");
        HybridMp4Audio.Content = T("Convert audio");
        HybridMp4Audio.ToolTip = HybridMp4AudioMode.ToolTip = OptionTooltips.Text("ConvertAudio");
        HybridFakeP5.Content = T("Fake Profile 5");
        HybridFakeP5.ToolTip = OptionTooltips.Text("FakeProfile");

        HybridBrowseOutput.Content = T("Change output folder …");
        HybridStart.Content = T("Start");
        HybridReset.Content = T("Reset");
        UpdateHybridOutput();
        AfterModuleSwitch(() => { ScheduleHybridAnalysis(sourceChanged: true); ScheduleHybridAnalysis(sourceChanged: false); });
    }

    private void HybridMp4Changed(object sender, RoutedEventArgs e)
    {
        if (IsInitialized && _currentModule == "Hybrid") UpdateHybridOutput();
    }

    private void HybridMuxChanged(object sender, RoutedEventArgs e)
    {
        if (IsInitialized && _currentModule == "Hybrid") UpdateHybridOutput();
    }

    private void HybridOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (_configuringHybridModes) return;
        if (sender == HybridHdrMode)
        {
            _hybridHdrModeChosen = true;
            if (HybridHdrMode.IsKeyboardFocusWithin || HybridHdrMode.IsDropDownOpen) _hybridHdrExplicit = true;
        }
        if (sender == HybridDvMode && (HybridDvMode.IsKeyboardFocusWithin || HybridDvMode.IsDropDownOpen)) _hybridDvExplicit = true;
        if (sender == HybridDvMode && HybridDvMode.SelectedItem is System.Windows.Controls.ComboBoxItem item && item.Tag is DvChoice choice) _preferredHybridDv = choice;
        if (sender == HybridDvMode && IsInitialized && !_syncingL5 && _hybridVideo is not null)
            ApplyHybridAreaDefaults();
        UpdateHybridAvailability();
        if (IsInitialized && !_syncingL5 && _currentModule == "Hybrid" && !HybridBatchMode &&
            (sender == HybridAreaEnabled || sender == HybridAreaMode) && HybridAreaEnabled.IsChecked == true &&
            HybridAreaMode.SelectedIndex == 0 && _hybridVideo is { DetectedAreaValues: null })
            QueueHybridActiveArea();
        if (IsInitialized) { RefreshManualAreaStyle(); if (sender == HybridDvMode || sender == HybridDv) RefreshModuleSceneCuts(); }
    }
    private void HybridOptionsTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (IsInitialized && sender == HybridOutput) SetInputWarning(HybridOutputWarning, null);
        UpdateHybridAvailability();
        if (IsInitialized && sender is System.Windows.Controls.TextBox box &&
            (box == HybridLeft || box == HybridTop || box == HybridRight || box == HybridBottom))
        {
            StoreL5FromFields();
            RefreshManualAreaStyle();
        }
    }

    private bool _hybridHdrUnavailableForPairs;
    private bool _hybridHdrBeforeUnavailable;

    private void UpdateHybridBatchHdrAvailability()
    {
        bool havePairs = HybridTwoFolders && _hybridPairKey == HybridFolderKey;
        bool unavailable = havePairs && !_hybridPairDraft.Any(p => p.Source.Hdr10Plus || p.Donor?.Hdr10Plus == true);
        if (unavailable && !_hybridHdrUnavailableForPairs)
        {
            _hybridHdrBeforeUnavailable = HybridHdr.IsChecked == true;
            _hybridHdrUnavailableForPairs = true;
        }
        else if (!unavailable && _hybridHdrUnavailableForPairs)
        {
            _hybridHdrUnavailableForPairs = false;
        }
        else
        {
            HybridHdr.IsEnabled = !unavailable;
            if (unavailable && HybridHdr.IsChecked != false)
            {
                _configuringHybridModes = true;
                try { HybridHdr.IsChecked = false; }
                finally { _configuringHybridModes = false; }
            }
            return;
        }
        _configuringHybridModes = true;
        try { HybridHdr.IsChecked = unavailable ? false : _hybridHdrBeforeUnavailable; }
        finally { _configuringHybridModes = false; }
        HybridHdr.IsEnabled = !unavailable;
    }

    private void UpdateHybridAvailability()
    {
        if (!_hybridUiReady) return;
        UpdateHybridPairButtonPulse();
        UpdateRpuEditorAvailability();
        if (_hybridResetting || !IsInitialized || HybridOutputSection is null || HybridStart is null || HybridDv is null || HybridHdr is null) return;
        UpdateHybridBatchHdrAvailability();
        if (HybridMp4Options is not null)
        {
            var extensions = (HybridBatchMode ? HybridPairs().Select(pair => pair.Source) : new[] { InputPath.Text.Trim() })
                .Where(File.Exists).Select(Path.GetExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool hasMp4Source = extensions.Contains(".mp4");
            bool mixedContainers = hasMp4Source && extensions.Contains(".mkv");
            HybridMux.Content = mixedContainers
                ? T("MKV / MP4 · Mux into container") : T("Mux into container");
            HybridMp4Audio.Content = mixedContainers ? T("MP4 · Convert audio") : T("Convert audio");
            HybridFakeP5.Content = mixedContainers ? T("MP4 · Fake Profile 5") : T("Fake Profile 5");
            HybridMux.ToolTip = T("Keep the source container. MP4 options apply only to MP4 sources.");
            HybridMp4Options.Visibility = hasMp4Source ? Visibility.Visible : Visibility.Collapsed;
        }
        if (HybridBatchMode)
        {
            if (HybridDelayEnabled.IsChecked == true) HybridDelayEnabled.IsChecked = false;
            if (HybridAreaEnabled.IsChecked == true) HybridAreaEnabled.IsChecked = false;
            _hybridSingleSceneFix ??= HybridSceneFix.IsChecked == true;
            if (HybridSceneFix.IsChecked == true) HybridSceneFix.IsChecked = false;
        }
        if (!HybridBatchMode && _hybridSingleSceneFix is bool sceneFix)
        {
            _hybridSingleSceneFix = null;
            HybridSceneFix.IsChecked = sceneFix;
        }
        HybridDelaySection.Visibility = HybridAreaSection.Visibility = HybridSceneSection.Visibility =
            HybridBatchMode ? Visibility.Collapsed : Visibility.Visible;
        HybridDvMode.Visibility = HybridDv.IsChecked == true && HybridDvMode.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        HybridDvEdits.Visibility = HybridBatchMode || EditDv || (_hybridVideo?.HasDolbyVision == true && SelectedDv == DvChoice.Keep) ? Visibility.Visible : Visibility.Collapsed;
        HybridDvMode.Visibility = HybridDv.IsChecked == true && HybridDvMode.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        HybridCm.Visibility = SelectedDv is DvChoice.GenerateSource or DvChoice.GenerateDonor ? Visibility.Visible : Visibility.Collapsed;
        HybridGenerationHint.Visibility = string.IsNullOrWhiteSpace(HybridSource.Text) && SelectedDv == DvChoice.GenerateSource ? Visibility.Visible : Visibility.Collapsed;
        if (HybridManualArea is not null)
            HybridManualArea.Visibility = HybridAreaMode.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (HybridHdrMode is not null)
            HybridHdrMode.Visibility = (HybridBatchMode || SourceHasHdr && DonorHasHdr) && HybridHdr.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        static bool IsVideo(string path) => File.Exists(path.Trim()) &&
            Path.GetExtension(path.Trim()).ToLowerInvariant() is ".mkv" or ".mp4";
        bool ready = !HybridInputKindsConflict && (HybridBatchMode
            ? _activeOperationCount == 0 && HybridPairs().Length > 0 && HybridSelectedAssignmentsValid() && HasHybridAction
            : _activeOperationCount == 0 && !IsHybridProfile5(_hybridVideo) && IsVideo(HybridInputFile(true)) && (HybridInputFile(false).Length == 0 || IsVideo(HybridInputFile(false))) &&
              HasHybridAction && _hybridVideo is not null && (HybridAreaEnabled.IsChecked != true || HybridAreaMode.SelectedIndex != 0 || _hybridVideo.DetectedAreaValues is not null) && (HybridInputFile(false).Length == 0 || _hybridDonor is not null));
        HybridOutputSection.IsEnabled = ready;
        HybridStart.IsEnabled = !_hybridBatchStarting && ready && !(HybridBatchMode && HybridHasDuplicateNames()) && (HybridBatchMode ? Directory.Exists(HybridOutput.Text.Trim()) : !string.IsNullOrWhiteSpace(HybridOutput.Text));
        RefreshHybridOutputPreview();
    }

    private HashSet<string> HybridDuplicatePairSources((string Source, string Donor)[] pairs)
    {
        var duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string PairName(string source) => (HybridAssigned.FirstOrDefault(p =>
            string.Equals(p.Source.Path, source, StringComparison.OrdinalIgnoreCase))?.Title
            ?? Path.GetFileNameWithoutExtension(source)).Trim();
        foreach (var group in pairs.GroupBy(p => PairName(p.Source), StringComparer.OrdinalIgnoreCase)
            .Concat(pairs.GroupBy(p => HybridBatchOutputName(p.Source), StringComparer.OrdinalIgnoreCase)))
            if (group.Count() > 1)
                foreach (var pair in group.Skip(1)) duplicates.Add(pair.Source);
        return duplicates;
    }

    private bool HybridHasDuplicateNames()
    {
        var selected = HybridPairs();
        return HybridDuplicatePairSources(selected).Count > 0;
    }
    private string HybridBatchOutputName(string source)
    {
        string title = HybridAssigned.FirstOrDefault(pair => string.Equals(pair.Source.Path, source, StringComparison.OrdinalIgnoreCase))?.Title
            ?? Path.GetFileNameWithoutExtension(source);
        string extension = HybridMux.IsChecked == true ? Path.GetExtension(source).ToLowerInvariant() : ".hevc";
        if (HybridMux.IsChecked != true && HybridAssigned.Any(pair =>
            string.Equals(pair.Source.Path, source, StringComparison.OrdinalIgnoreCase) && pair.Donor is null && pair.Source.Hdr10Plus))
            extension = Path.GetExtension(source);

        string name = title + "_[Hybrid]" + extension;
        string folder = HybridOutput.Text.Trim();
        if (folder.Length == 0) return name;
        // A previous result can itself be the metadata input. Protect all inputs.
        var inputs = AllHybridPairs().SelectMany(pair => new[] { pair.Source, pair.Donor })
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int suffix = 1; inputs.Contains(Path.GetFullPath(Path.Combine(folder, name))); suffix++)
            name = title + $"_[Hybrid] ({suffix})" + extension;
        return name;
    }
    private void RefreshHybridOutputPreview()
    {
        if (HybridOutputPreview is null || HybridOutput is null || HybridMux is null) return;
        string outputPath = HybridOutput.Text.Trim();
        string folder = HybridBatchMode ? outputPath : Path.GetDirectoryName(outputPath) ?? "";
        HybridOutputFolder.Text = folder.Length == 0 ? "" : T("Output   ") + folder;
        HybridOutputFolder.ToolTip = folder;
        if (HybridBatchMode)
        {
            var names = HybridPairs().Select(p => HybridBatchOutputName(p.Source)).ToArray();
            HybridOutputPreview.Text = T("{0} output files", names.Length) +
                (names.Length == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, names));
        }
        else
        {
            string path = HybridOutput.Text.Trim();
            HybridOutputPreview.Text = string.IsNullOrEmpty(path) ? "" : T("Outputs ({0})   ", 1).TrimEnd() + Environment.NewLine + Path.GetFileName(path);
        }
    }
    private void UpdateHybridOutput()
    {
        if (_hybridResetting || HybridOptions is null || HybridSource is null || HybridOutput is null) return;
        UpdateHybridAvailability();
        HybridOptions.Visibility = HybridBatchMode || _hybridVideo is not null ? Visibility.Visible : Visibility.Collapsed;
        if (HybridBatchMode)
        {
            string folder = Directory.Exists(InputPath.Text.Trim()) ? InputPath.Text.Trim() : Path.GetDirectoryName(InputPath.Text.Trim()) ?? "";
            HybridOutput.Text = folder;
            return;
        }
        if (string.IsNullOrWhiteSpace(InputPath.Text)) return;
        try
        {
            string input = Path.GetFullPath(InputPath.Text.Trim());
            if (!File.Exists(input)) return;
            HybridOutput.Text = Path.Combine(DDVT.Toolset.Core.Settings.OutputFolderPreference.GetInitialDirectory(input),
                Path.GetFileNameWithoutExtension(input) + "_[Hybrid]" + (HybridMux.IsChecked == true ? Path.GetExtension(input).ToLowerInvariant() : ".hevc"));
        }
        catch (ArgumentException) { }
        UpdateHybridAvailability();
    }
}




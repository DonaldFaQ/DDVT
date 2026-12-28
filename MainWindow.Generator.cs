using System.Windows;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Globalization;
using System.Xml;
using System.Windows.Controls;
using DDVT.Toolset.Core.Settings;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private CancellationTokenSource? _generatorAnalysis;
    private VideoAnalysisResult? _generatorVideo;
    private MediaFileIdentity? _generatorSource;
    private int _generatorDefault;
    private string? _generatorOutputSource;
    private static readonly int[] DisplayIds = [20,21,30,31,7,8];
    private static bool IsSeiSourceVideo(string path) =>
        Path.GetExtension(path.Trim()).ToLowerInvariant() is ".mkv" or ".mp4" or ".hevc" or ".h265";

    private string? SeiSourceWarning(string path, VideoAnalysisResult video)
    {
        if (!IsSeiSourceVideo(path)) return T("Please select a supported input ({0}).", "MKV / MP4 / HEVC / H265");
        bool isPqSource = video.HasHdr10Base;
        if (!isPqSource || video.IsEnhancementLayer)
            return T("Select a PQ HDR10 video.");
        return null;
    }

    private void GeneratorOutputChanged(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized) SetInputWarning(GenOutputWarning, null);
        RefreshGeneratorOutputPreview();
    }

    private void GeneratorOutputsChanged(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) RefreshGeneratorOutputPreview();
    }

    private void RefreshGeneratorOutputPreview()
    {
        if (GenOutputFolder is null || GenOutputPreview is null || GenOutputPath is null || GenXml is null || GenPlot is null) return;
        string output = GenOutputPath.Text.Trim();
        if (output.Length == 0) { GenOutputFolder.Text = GenOutputPreview.Text = string.Empty; return; }
        string? folder = Path.GetDirectoryName(output);
        GenOutputFolder.Text = T("Output   ") + folder;
        GenOutputFolder.ToolTip = folder;
        var files = new List<string> { Path.GetFileName(output) };
        if (GenXml.IsChecked == true) files.Add(Path.GetFileName(Path.ChangeExtension(output, ".xml")));
        if (GenPlot.IsChecked == true) files.Add(Path.GetFileName(Path.ChangeExtension(output, ".png")));
        GenOutputPreview.Text = T("Outputs ({0})   ", files.Count).TrimEnd() + Environment.NewLine + string.Join(Environment.NewLine, files);
    }

    private void GeneratorMuxChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || _currentModule != "Generator") return;
        _generatorOutputSource = null;
        UpdateGeneratorOutput();
    }

    private void UpdateGeneratorOutput()
    {
        if (GenOutputPath is null || GenMux is null) return;
        string input = InputPath.Text.Trim();
        if (string.Equals(input, _generatorOutputSource, StringComparison.OrdinalIgnoreCase)) return;
        _generatorOutputSource = input;
        if (!File.Exists(input)) { GenOutputPath.Clear(); return; }
        try
        {
            string ext = Path.GetExtension(input).ToLowerInvariant();
            if (ext is not (".mkv" or ".mp4")) ext = ".mkv";
            bool mux = GenMux.IsChecked == true;
            GenOutputPath.Text = Path.Combine(OutputFolderPreference.GetInitialDirectory(input),
                Path.GetFileNameWithoutExtension(input) + (mux ? "_[Generated RPU]" + ext : "_[Generated RPU].bin"));
        }
        catch (ArgumentException) { GenOutputPath.Clear(); }
    }

    private void BrowseGeneratorOutput(object sender, RoutedEventArgs e)
    {
        string output = GenOutputPath.Text.Trim();
        string input = InputPath.Text.Trim();
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = T("Select output folder"),
            InitialDirectory = OutputFolderPreference.GetDialogDirectory(output, input)
        };
        if (dialog.ShowDialog(this) != true) return;
        if (!OutputFolderPreference.RememberSelectedDirectory(dialog.FolderName, input))
            ToolMessageDialog.ShowFolderSaveWarning(this);
        if (output.Length > 0) GenOutputPath.Text = Path.Combine(dialog.FolderName, Path.GetFileName(output));
    }

    private void ShowGenerator()
    {
        GeneratorPanel.Visibility = Visibility.Visible;
        InputHelp.Visibility = ModuleNote.Visibility = ModuleStatusCard.Visibility = Visibility.Collapsed;
        ClearButton.Visibility = Visibility.Visible; ClearButton.Content = T("Reset");
        InputHeading.Text = T("Source video · MKV / MP4 / HEVC / H265");
        ModuleDescription.Text = T("Generate Dolby Vision RPU metadata from a PQ video with CM analysis.");
        RunButton.Content = T("Generate Dolby Vision RPU");

        GenFilterEnabled.Content = T("Reduce noise with FFmpeg");
        GenArea.Content = T("Edit Active Area");
        GenAreaDetected.Content = T("Use detected video borders");
        GenAreaManual.Content = T("Set Active Area manually");
        GenLeftLabel.Text = T("Left"); GenTopLabel.Text = T("Top");
        GenRightLabel.Text = T("Right"); GenBottomLabel.Text = T("Bottom");
        GenFrames.Content = T("Analyze L1 metadata for each frame");
        GenAnalysisSettingsTitle.Text = T("Analysis settings");
        GenTuningLabel.Text = T("L1 analysis tuning");
        GenTuning1.Content = T("Most Highlight Detail/Most Mapping");
        GenTuning2.Content = T("More Highlight Detail/More Mapping");
        GenTuning3.Content = T("Balanced");
        GenTuning4.Content = T("Less Highlight Detail/Less Mapping");
        GenTuning5.Content = T("Least Highlight Detail/Least Mapping");
        GenL6.Content = T("Analyze Level 6 metadata");
        GenRemoveL2.Content = T("Remove L2 600/1000-nit trims");
        GenFpsEnabled.Content = T("Change frame rate");
        GenXml.Content = T("Save Dolby Vision XML");
        GenPlot.Content = T("Create a Dolby Vision L1 plot");
        GenMetadataGroup.Text = T("Metadata settings");
        GenVideoGroup.Text = T("Video");
        GenAreaGroup.Text = T("Active Area");
        GenOutputGroup.Text = T("Output");
        GenMux.Content = T("Mux into new container");
        GenOutputBrowse.Content = T("Change output folder …");
        UpdateGeneratorOutput();
        if (GenDisplay.Items.Count == 0)
        {
            GenDisplay.ItemsSource = new[] {"1000 nits · P3-D65","1000 nits · BT.2020","2000 nits · P3-D65","2000 nits · BT.2020","4000 nits · P3-D65","4000 nits · BT.2020"};
            GenFilter.ItemsSource = new[] {"hqdn3d 1.5:1.5:3:3","hqdn3d 3:3:6:6","hqdn3d 6:6:9:9"};
            GenDisplay.SelectedIndex = GenFilter.SelectedIndex = 0;
            GenArea.IsChecked = true;
            GenPlot.IsChecked = true;
        }
        SetupGeneratorExtras();
        ApplySeiToolTips();

        GeneratorPanel.IsEnabled = BrowseButton.IsEnabled = InputPath.IsEnabled = _activeOperationCount == 0;
        AfterModuleSwitch(() => { _ = PrepareGeneratorAsync(); });
    }

    private void ResetGenerator()
    {
        _generatorAnalysis?.Cancel();
        _generatorAnalysis = null;
        _generatorVideo = null;
        GeneratorSummary.Visibility = GeneratorSourceArea.Visibility = Visibility.Collapsed;
        GeneratorSummary.Text = string.Empty;
        GeneratorOptionsGrid.Visibility = Visibility.Collapsed;
        HdrLabOptions.Visibility = HdrLabOutputSection.Visibility = Visibility.Collapsed;
        _generatorSource = null;
        _generatorOutputSource = null;
        GenOutputPath.Clear();
        _generatorHadCrop = false;
        SetInputWarning(SourceInputWarning, null);
        RunButton.IsEnabled = false;
        ShowIdleModuleStatus("Generator");
    }

    private async Task PrepareGeneratorAsync()
    {
        string path = InputPath.Text.Trim();
        bool hdrMode = GeneratorHdrMode;
        if (hdrMode) UpdateHdrLabOutput(); else UpdateGeneratorOutput();
        _generatorVideo = null;
        GeneratorSummary.Visibility = GeneratorSourceArea.Visibility = Visibility.Collapsed;
        GeneratorSummary.Text = string.Empty;
        GeneratorOptionsGrid.Visibility = Visibility.Collapsed;
        HdrLabOptions.Visibility = HdrLabOutputSection.Visibility = Visibility.Collapsed;
        _generatorSource = null;
        _generatorAnalysis = null;
        SetInputWarning(SourceInputWarning, null);
        RunButton.IsEnabled = false;
        if (!File.Exists(path)) { ShowIdleModuleStatus("Generator"); return; }
        if (!IsSeiSourceVideo(path)) { SetInputWarning(SourceInputWarning, T("Please select a supported input ({0}).", "MKV / MP4 / HEVC / H265")); ShowIdleModuleStatus("Generator"); return; }
        using var cts = _generatorAnalysis = new CancellationTokenSource();
        bool videoAnalyzed = false;
        bool Current() => _generatorAnalysis == cts && _currentModule == "Generator" && GeneratorHdrMode == hdrMode && InputPath.Text.Trim() == path;
        try
        {
            var analyzer = new VideoAnalyzer(new ToolLocator(), new ProcessRunner(), "Generator");
            bool failed = false;
            void Status(string text) => Dispatcher.Invoke(() => { if (Current()) ApplyAnalysisStatus(text, ref failed); });
            BeginSharedAnalysisStatus();
            var (identity, video) = await _videoSession.GetDetachedAsync(analyzer,path,cts.Token,analysisStatus:Status);
            videoAnalyzed = true;
            if (!Current()) return;
            if (SeiSourceWarning(path, video) is { } warning)
            {
                SetInputWarning(SourceInputWarning, warning);
                ShowIdleModuleStatus("Generator");
                return;
            }
            // Publish available badges before starting the optional area scan.
            int.TryParse(video.RpuProfile, out int earlyProfile);
            GeneratorSummary.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");
            DetectedValueBadges.Render(GeneratorSummary, DemuxPanel.FormatVideoSummary(video, earlyProfile, earlyProfile is 5 or 7 or 8, video.DetectedFormat.Contains("HDR10+")));
            GeneratorSummary.Visibility = Visibility.Visible;
            UpdateMkvToMp4SourceFrame();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            if (!Current()) return;
            if (GenArea.IsChecked == true && GenAreaMode.SelectedIndex == 0)
            {
                SetMediaInfoProgressBadge(T("Analyzing Active Area …"));
                var area = await _videoSession.GetActiveAreaAsync(analyzer,path,video.DurationSeconds,video.RpuActiveAreaValues,cts.Token,status:Status);
                video = video with { DetectedAreaValues = area.Area, HasMultipleActiveAreas = area.HasMultipleAreas, AllSamplesDifferFromRpu = area.AllSamplesDifferFromRpu };
            }
            if (!Current()) return;
            _generatorSource = identity;
            _generatorVideo = video;
            int.TryParse(_generatorVideo.RpuProfile, out int profile);
            GeneratorSummary.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");
            DetectedValueBadges.Render(GeneratorSummary, DemuxPanel.FormatVideoSummary(_generatorVideo, profile, profile is 5 or 7 or 8, _generatorVideo.DetectedFormat.Contains("HDR10+")));
            if (_generatorVideo.DetectedAreaValues is { } detectedArea)
                DetectedValueBadges.RenderActiveArea(GeneratorSourceArea, detectedArea);
            GeneratorSourceArea.Visibility = _generatorVideo.DetectedAreaValues is null ? Visibility.Collapsed : Visibility.Visible;
            GeneratorSummary.Visibility = Visibility.Visible;
            UpdateMkvToMp4SourceFrame();
            if (hdrMode)
            {
                HdrLabOptions.Visibility = HdrLabOutputSection.Visibility = Visibility.Visible;
                RenderModuleResults();
                RunButton.IsEnabled = _activeOperationCount == 0;
                return;
            }
            GeneratorOptionsGrid.Visibility = Visibility.Visible;
            _generatorDefault = (video.MasteringLuminance.Contains("4000") ? 4 : video.MasteringLuminance.Contains("2000") ? 2 : 0)
                + (video.MasteringPrimaries.Contains("2020") ? 1 : 0);
            if (GenDisplayEnabled.IsChecked != true) GenDisplay.SelectedIndex = _generatorDefault;
            UpdateGeneratorDisplayBadge();
            GenArea.IsEnabled = true;
            GenAreaDetected.IsEnabled = video.DetectedAreaValues is not null;
            if (video.DetectedAreaValues is { } detected)
                ApplyL5Fields(GetEditedL5Area() ?? (video.HasMultipleActiveAreas ? ActiveArea.Zero : detected));
            RefreshGeneratorL5Visual();
            RenderModuleResults();
            RunButton.IsEnabled = _activeOperationCount == 0;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex)
        {
            SetOperationOutcome(false, "Generator");
            if (!Current()) return;
            if (!videoAnalyzed || ex is not InvalidDataException)
            {
                HandleSourceVideoAnalysisFailure(path);
                return;
            }
            ShowIdleModuleStatus("Generator");
            SetInputWarning(SourceInputWarning, T("The source video could not be analyzed. Check that the file is a supported video."));
            ReadyBadge.Text = T("Check input or output");
        }
        finally { if (_generatorAnalysis == cts) _generatorAnalysis = null; }
    }

    private async Task RunGeneratorAsync()
    {
        if (_generatorSource is not {} source || _generatorVideo is not {} video || _activeOperationCount != 0) return;
        string input = InputPath.Text.Trim();
        bool mux = GenMux.IsChecked == true;
        string output = GenOutputPath.Text.Trim();
        string extension = Path.GetExtension(output).ToLowerInvariant();
        string sourceExtension = Path.GetExtension(input).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(output) || (mux ? sourceExtension is ".mkv" or ".mp4" ? extension != sourceExtension :
            !IsSeiSourceVideo(input) || extension is not (".mkv" or ".mp4") : extension != ".bin"))
        {
            ShowOutputInputWarning(T("Check the file path"));
            return;
        }
        if (GenArea.IsChecked == true && GenAreaMode.SelectedIndex == 0 && video.DetectedAreaValues is null)
        {
            ShowOutputInputWarning(T("Source Active Area analysis is not available."));
            return;
        }
        string? sceneInput = string.IsNullOrWhiteSpace(GenScenePath.Text) ? null : GenScenePath.Text.Trim();
        if (sceneInput != null && (!File.Exists(sceneInput) || !Path.GetExtension(sceneInput).Equals(".txt", StringComparison.OrdinalIgnoreCase)))
        {
            ToolMessageDialog.Show(this, T("Please select a supported input ({0}).", "TXT · SceneCuts"), T("Scene-cut TXT (optional)"), ToolMessageKind.Warning);
            return;
        }
        var outputApproval = ConfirmOutputFiles([output], input, sceneInput);
        if (outputApproval is null) return;
        var extras = new List<string>();
        string xmlOut = Path.ChangeExtension(output,".xml"), plotOut = Path.ChangeExtension(output,".png");
        if (GenXml.IsChecked == true) extras.Add(xmlOut);
        if (GenPlot.IsChecked == true) extras.Add(plotOut);
        var approved = extras.Count == 0 ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : ConfirmOutputFiles(extras,input);
        if (approved == null || !CheckOperationSpace([output,..extras],input)) return;
        if (outputApproval.Contains(Path.GetFullPath(output))) approved.Add(Path.GetFullPath(output));
        int display = DisplayIds[GenDisplayEnabled.IsChecked == true ? GenDisplay.SelectedIndex : _generatorDefault];
        ActiveArea? area = null;
        if (GenArea.IsChecked == true)
        {
            if (GenAreaMode.SelectedIndex == 0) area = video.DetectedAreaValues;
            else
            {
                area = ReadManualActiveArea(GenLeft, GenTop, GenRight, GenBottom);
            }
        }
        string? filter = GenFilterEnabled.IsChecked == true ? GenFilter.SelectedItem.ToString()!.Replace(' ','=') : null;
        bool frames = GenFrames.IsChecked == true;
        int tuning = GenTuning.SelectedIndex + 1;
        bool analyzeL6 = GenL6.IsChecked == true;
        bool removeL2 = GenRemoveL2.IsChecked == true;
        string? targetFps = GenFpsEnabled.IsChecked == true ? GenFps.SelectedIndex switch
        { 0 => "24000/1001", 1 => "24", 2 => "25", _ => null } : null;
        bool crop = GenCrop.IsChecked == true && area is not null && (area.Left != 0 || area.Top != 0 || area.Right != 0 || area.Bottom != 0);
        string? scenes = string.IsNullOrWhiteSpace(GenScenePath.Text) ? null : GenScenePath.Text.Trim();
        ClearStatusInformation();
        ShowIdleModuleStatus("Generator");
        using var op = BeginCancelableOperation();
        var token = op.Token;
        SetOperationRunning(true);
        InputPath.IsEnabled = BrowseButton.IsEnabled = GeneratorPanel.IsEnabled = RunButton.IsEnabled = false;
        var log = new AnalysisDebugLog(input,"Generator",T("Generator"));
        try
        {
            SetMediaInfoProgressBadge(T("Generating Dolby Vision RPU …"));
            RpuProgressBar.Visibility = StatusProgressPanel.Visibility = Visibility.Visible;
            RpuProgressBar.IsIndeterminate = true;
            if (source != await new MediaFileIdentityProvider().CreateAsync(input,token)) throw new IOException(T("Check input or output"));
            using var temp = TempArtifactRegistry.BeginOperation();
            string mov = Path.Combine(temp.DirectoryPath,"video.mov"), xml = Path.Combine(temp.DirectoryPath,"dv.xml"),
                bin = Path.Combine(temp.DirectoryPath,"rpu.bin"), plot = Path.Combine(temp.DirectoryPath,"plot.png");
            var tools = new ToolLocator();
            var runner = new ProcessRunner { DebugLog = log, RawOutput = !mux };
            TrackToolProgress(runner, video, token);
            async Task Run(string tool, List<string> args)
            {
                var exe = tools.Find(tool) ?? throw new FileNotFoundException(T("Required tool '{0}' was not found in the tools folder.",tool));
                var result = await runner.RunAsync(exe,args,cancellationToken:token);
                if (result.ExitCode != 0) throw new IOException(T("{0} failed (exit code {1}): {2}",tool,result.ExitCode,result.StandardError.Trim()));
            }
            List<string> encode = ["-nostdin","-progress","pipe:1","-v","error","-i",input,"-map","0:v:0","-an","-sn","-dn"];
            var filters = new List<string>();
            if (targetFps is not null) filters.Add($"setpts=N/(({targetFps})*TB)");
            if (crop && area is { } a)
            {
                var dimensions = Regex.Match(video.Resolution, @"(\d+)\s*[×xX]\s*(\d+)");
                if (!dimensions.Success || !int.TryParse(dimensions.Groups[1].Value, out int width) ||
                    !int.TryParse(dimensions.Groups[2].Value, out int height) ||
                    (long)a.Left + a.Right >= width || (long)a.Top + a.Bottom >= height ||
                    (width - a.Left - a.Right) % 2 != 0 || (height - a.Top - a.Bottom) % 2 != 0)
                    throw new InvalidDataException(T("Invalid mezzanine crop dimensions."));
                filters.Add($"crop=iw-{a.Left}-{a.Right}:ih-{a.Top}-{a.Bottom}:{a.Left}:{a.Top}:exact=1");
            }
            if (filter != null) filters.Add(filter);
            if (filters.Count > 0) encode.AddRange(["-vf",string.Join(",", filters)]);
            if (targetFps is not null) encode.AddRange(["-r",targetFps,"-fps_mode","cfr"]);
            else encode.AddRange(["-fps_mode","passthrough"]);
            encode.AddRange(["-strict","experimental","-c:v","prores_ks","-profile:v","3",
                "-vendor","apl0","-qscale:v","4","-pix_fmt","yuv422p10le",mov]);
            var prepared = await CmAnalyzeInput.PrepareAsync(encode, mov, input, targetFps, tools, runner, token);
            long expected = prepared.Frames;
            string rate = prepared.Rate;
            List<string> analyze = ["-m",display.ToString(),"-r",rate,"--source-format",prepared.SourceFormat];
            if (prepared.SupportsTuning) analyze.AddRange(["--analysis-tuning",tuning.ToString(CultureInfo.InvariantCulture)]);
            if (prepared.SaveVersion4) analyze.AddRange(["--save-version","4.0.2"]);
            if (analyzeL6) analyze.Add("--bda");
            if (scenes is not null)
            {
                string shotList = Path.Combine(temp.DirectoryPath, "shots.txt");
                await GeneratorSceneList.WriteAsync(scenes, shotList, expected, token);
                analyze.AddRange(["--shot-list", shotList]);
            }
            else if (frames) analyze.Add("--longplay-analysis");
            if (area != null && !crop) analyze.AddRange(["--letterbox",$"{area.Left}",$"{area.Right}",$"{area.Top}",$"{area.Bottom}"]);
            analyze.AddRange([prepared.Path,xml]);
            await Run("cm_analyze.exe",analyze);
            if (analyzeL6)
            {
                decimal? cll = null, fall = null;
                using (var reader = XmlReader.Create(xml, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                {
                    while (reader.Read() && (cll is null || fall is null))
                    {
                        if (reader.NodeType != XmlNodeType.Element) continue;
                        if (reader.LocalName == "MaxCLL" && decimal.TryParse(reader.ReadString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var c)) cll = c;
                        else if (reader.LocalName == "MaxFALL" && decimal.TryParse(reader.ReadString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) fall = f;
                    }
                }
                if (cll is null || fall is null) throw new InvalidDataException(T("Could not read RPU Level 6 metadata."));
                string l6Xml = Path.Combine(temp.DirectoryPath, "level6.xml");
                await Run("metafier.exe", ["-o",l6Xml,"--max-fall-cll",
                    decimal.Floor(fall.Value).ToString(CultureInfo.InvariantCulture),
                    decimal.Floor(cll.Value).ToString(CultureInfo.InvariantCulture),xml]);
                xml = l6Xml;
            }
            if (removeL2)
            {
                string editedXml = Path.Combine(temp.DirectoryPath, "without-l2.xml");
                await GeneratorXmlEdits.RemoveL2TrimsAsync(xml, editedXml, display % 2 == 0 ? [27,48] : [28,49], token);
                xml = editedXml;
            }
            RpuProgressBar.IsIndeterminate = true;
            var size = Regex.Match(video.Resolution,@"(\d+)\s*×\s*(\d+)");
            await Run("dovi_tool.exe",["generate","--xml",xml,"--canvas-width",size.Groups[1].Value,"--canvas-height",size.Groups[2].Value,"-o",bin]);
            var metadata = await new RpuAnalyzer(tools, runner).AnalyzeAsync(bin, token, trackActivity: false);
            (double Max, double Min, double Cll, double Fall)? level6 = null;
            if (!analyzeL6)
            {
                var light = Regex.Match(metadata.L1ContentLightLevel ?? "",
                    @"MaxCLL:\s*(\d+(?:\.\d+)?)\s*nits,\s*MaxFALL:\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
                if (!light.Success || !double.TryParse(light.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double cll) ||
                    !double.TryParse(light.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double fall))
                    throw new InvalidDataException(T("Could not read RPU Level 6 metadata."));
                int[] maxNits = [1000,1000,2000,2000,4000,4000];
                int[] minUnits = [1,1,5,5,50,50];
                int displayIndex = Array.IndexOf(DisplayIds, display);
                level6 = (maxNits[displayIndex], minUnits[displayIndex], Math.Floor(cll), Math.Floor(fall));
            }
            string edited = Path.Combine(temp.DirectoryPath, "combined-edits.bin");
            await new RpuEditor(tools, runner).ApplyChangesAsync(bin, edited, crop ? area : null,
                level6: level6, fixSceneCuts: true, cancellationToken: token);
            File.Move(edited, bin, true);
            metadata = await new RpuAnalyzer(tools, runner).AnalyzeAsync(bin, token, trackActivity: false);
            if (metadata.FrameCount is null or <= 0) throw new InvalidDataException(T("The RPU file is empty."));
            // Container frame-count tags can be stale. The MOV contains the exact
            // frames sent to CM Analyze, including any explicitly selected filter.
            log.Write("Frame count validation", $"Source metadata: {video.FrameCount}; processed video: {expected}; RPU: {metadata.FrameCount}");
            if (metadata.FrameCount != expected)
                throw new InvalidDataException(T("The generated RPU frame count differs from the video."));
            string l8Config = Path.Combine(temp.DirectoryPath, "level8.json");
            string l8Rpu = Path.Combine(temp.DirectoryPath, "level8.bin");
            string l8Edit = Path.Combine(temp.DirectoryPath, "level8-edit.json");
            string finalRpu = Path.Combine(temp.DirectoryPath, "final.bin");
            var l8 = new
            {
                cm_version = "V40", length = expected,
                default_metadata_blocks = new object[]
                {
                    new { Level2 = new { target_max_pq = 2081 } },
                    new { Level2 = new { target_max_pq = 2851 } },
                    new { Level2 = new { target_max_pq = 3079 } },
                    new { Level3 = new { } },
                    new { Level8 = new { target_display_index = 1 } }
                }
            };
            await File.WriteAllTextAsync(l8Config, JsonSerializer.Serialize(l8), token);
            await Run("dovi_tool.exe", ["generate","-j",l8Config,"-o",l8Rpu]);
            await File.WriteAllTextAsync(l8Edit, JsonSerializer.Serialize(new { source_rpu = l8Rpu, rpu_levels = new[] { 8 }, allow_cmv4_transfer = true }), token);
            await Run("dovi_tool.exe", ["editor","-i",bin,"-j",l8Edit,"-o",finalRpu]);
            File.Move(finalRpu, bin, true);
            if (extras.Contains(plotOut)) await new MediaInfoOperations(tools,runner).CreateDolbyVisionPlotAsync(input,plot,token,bin,Path.GetFileName(output));
            if (mux)
            {
                var request = new InjectorRequest(input, output, bin, null, null, 0,
                    TargetFps: targetFps, FixSceneCuts: false, MuxContainer: true, VideoAnalysis: video,
                    RemoveDv: video.HasDolbyVision, PreserveSource: true);
                await new InjectorWorkflow(tools, runner).RunAsync(request, token,
                    overwriteApproved: approved.Contains(Path.GetFullPath(output)));
            }
            foreach (string target in mux ? extras : extras.Append(output))
            {
                token.ThrowIfCancellationRequested();
                string staged = StageOutputPath(target);
                try
                {
                    File.Copy(target == output ? bin : target == xmlOut ? xml : plot,staged);
                    File.Move(staged,target,approved.Contains(target));
                }
                finally { if (File.Exists(staged)) File.Delete(staged); }
            }
            log.Write("Operation finished",output);
            SetOperationOutcome(true, "Generator");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { log.Write("Cancelled",input); }
        catch (Exception ex)
        {
            SetOperationOutcome(false, "Generator");
            log.Write("Operation failed",ex.ToString());
            ToolMessageDialog.Show(this,ex.Message,T("RPU generation failed"),ToolMessageKind.Error);
        }
        finally
        {
            SetOperationRunning(false);
            if (_currentModule == "Generator")
            {
                RenderModuleResults();
                InputPath.IsEnabled = BrowseButton.IsEnabled = GeneratorPanel.IsEnabled = true;
                RunButton.IsEnabled = _generatorVideo != null;
            }
        }
    }
}

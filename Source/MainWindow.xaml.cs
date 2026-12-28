using Microsoft.Win32;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Settings;
using DDVT.Toolset.Core.Tools;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DDVT.Toolset;

public partial class MainWindow : Window
{
    private int _activeOperationCount;
    private bool _outputPathUserEdited;
    private bool _settingDefaultOutputPath;
    private string _currentModuleValue = "Home";
    private string _currentModule
    {
        get => _currentModuleValue;
        set
        {
            _currentModuleValue = value;
            if (value != "MKVtoMP4" && MkvNoFilesInfoText is not null)
                MkvNoFilesInfoText.Visibility = Visibility.Collapsed;
            if (value != "MKVtoMP4") ClearMkvToMp4SourceNotices();
            if (SharedSourceOutline is not null) SharedSourceOutline.Tag = value;
            Title = DdvtWindowTitle.ForModule(value);
            UpdateSourcePathDisplay();
            UpdateSourceInputHint();
            string resource = value switch
            {
                "Hybrid" => "Assets/ShellIcons/HYBRID.ico",
                "Injector" => "Assets/ShellIcons/INJECTOR.ico",
                "Demuxer" => "Assets/ShellIcons/DEMUXER.ico",
                "Remover" => "Assets/ShellIcons/REMOVER.ico",
                "MKVtoMP4" => "Assets/ShellIcons/MKVTOMP4.ico",
                "Generator" => "Assets/ShellIcons/GENERATOR.ico",
                "MediaInfo" => "MediaInfo.ico",
                _ => "DDVT.ico"
            };
            Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/" + resource));
        }
    }
    private int _activeAnalysisStage;
    private VideoAnalysisResult? _currentVideoAnalysis;
    private string? _mediaInfoAnalysisPath;
    private bool _mediaInfoAnalysisInProgress;
    private bool _mediaInfoOperationInProgress;
    private string? _mediaInfoOperationBadgeText;
    private MediaInfoFooterSnapshot? _mediaInfoFooterRestorePending;

    private sealed record ModuleInfo(string Key, string Title, string Description);

    private sealed record MediaInfoFooterSnapshot(
        Visibility Header, Visibility Detection, Visibility Stages, Visibility Completed,
        Visibility Profile5Notice, Visibility ActiveAreaVisual, Visibility ActiveAreaWarning,
        Visibility ProgressPanel, Visibility ProgressBar, bool ProgressIndeterminate, double ProgressValue,
        Visibility ProgressTextVisibility, string ProgressText, string ProgressCounterText,
        Visibility ReadyBadgeVisibility, string ReadyBadgeText, object? ReadyBadgeToolTip);

    private readonly Dictionary<string, ModuleInfo> _modules = new()
    {
        ["Hybrid"] = new("Hybrid","Hybrid",
            "HDR / Dolby Vision hybrid processing with delay, FPS conversion, HDR10+ options, Active Area and muxing."),
        ["Demuxer"] = new("Demuxer","Demuxer",
            "Extract video layers and metadata from Dolby Vision and HDR10+."),
        ["Injector"] = new("Injector","Injector",
            "Inject and edit Dolby Vision RPU and HDR10+ metadata."),
        ["Generator"] = new("Generator","Generator",
            "Generate HDR10+ or Dolby Vision metadata from a PQ video."),
        ["Remover"] = new("Remover","Remover",
            "Remove Dolby Vision and HDR10+ metadata from files."),
        ["MKVtoMP4"] = new("MKVtoMP4","MKV to MP4",
            "Convert MKV files or folders to MP4."),
        ["Options"] = new("Options","Options",
            "Manage global DDVT settings and configuration.")
    };

    private bool _hybridUiReady;

    public MainWindow()
    {
        InitializeComponent();
        UpdateToolConsoleVisibility();
        InitializeHomeTileLayout();
        _hybridUiReady = true;
        ConvertAudio.Click += (_, _) => { if (!_updatingMp4Audio && IsMKVtoMP4) _mp4AudioUserOverride = true; };
        Mp4Audio.SelectionChanged += (_, _) =>
        {
            if (!_updatingMp4Audio && IsMKVtoMP4 && (Mp4Audio.IsKeyboardFocusWithin || Mp4Audio.IsDropDownOpen))
                _mp4AudioUserOverride = true;
        };
        AddHandler(System.Windows.Controls.Primitives.ToggleButton.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.Source is not System.Windows.Controls.Primitives.ToggleButton) return;
            string module = _currentModule;
            Dispatcher.BeginInvoke(new Action(() => { if (_currentModule == module) SaveModulePositions(); }));
        }), true);
        Closing += (_, _) => SaveModulePositions();
        HomeSourceFileResetButton.Target = HomeSourcePath;
        ModuleSourceFileResetButton.Target = InputPath;
        InitializeAnalysisTabs();
        InitializeIdleBadge();
        Demux.CanExportChanged += enabled =>
        {
            if (_demuxCancellation != null || _currentModule != "Demuxer") return;
            RunButton.IsEnabled = enabled;
            WorkflowStatus(1, enabled ? T("Ready to extract")
                : T("Select an output"));
        };
        InitializeLanguages();
        ApplyLanguage();
        if (App.StartupOptions.MediaInfo || App.StartupOptions.Module is not null || App.StartupOptions.Source is not null)
            ApplyCommandLineStartup();
        else
            ShowHome();
        Loaded += async (_, _) =>
        {
            if (ToolsVersionPreview)
            {
                _toolsUpdateAvailable = true;
                OpenOptionsCategory("Tools");
                RefreshOptionsUpdateDots();
                return;
            }
            if (ShowStatusCardsPreview()) return;
            if (ShowSceneCutPreview()) return;
            await CheckStartupToolsAsync();
            _ = CheckForUpdatesAsync();
        };

    }


    private static string KeepTileSymbolsTogether(string text) => text.Replace("+", "\u2060+");

    private void ApplyLanguage()
    {
        LocalizeExtraHomeTiles();
        RefreshSceneCutStatus();
        QueueIdleBadge();
        UpdateEditorHover();
        OptionTooltips.Apply(this);
        OptionTooltips.Apply(Demux);

        System.Windows.Automation.AutomationProperties.SetName(LanguageSelector, T("Language"));
        LabelHybrid.Text = T("Hybrid");
        LabelDemuxer.Text = T("Demuxer");
        LabelInjector.Text = T("Injector");
        LabelRPUGenerator.Text = T("Generator");
        LabelRemover.Text = T("Remover");
        LabelMediaInfo.Text = T("MediaInfo");
        LabelMKVToMP4.Text = T("MKV to MP4");
        LabelOptions.Text = T("Options");
        InjectorHeading.Text = T("Injector inputs");
        InjectorInputHint.Text = T("Select the source video and the metadata to inject.");
        InjectorSourceLabel.Text = T("Source video · MKV / MP4 / HEVC / H265");
        InjectorRpuLabel.Text = T("Dolby Vision · RPU BIN / EL HEVC / XML");
        KeepArea.Content = T("Keep RPU Active Area");
        ScanArea.Content = T("Use detected video borders");
        ManualArea.Content = T("Set Active Area manually");
        UseDelay.Content = T("Apply frame delay");
        BrowseRpuButton.Content = T("File …");
        InjectorHdrLabel.Text = T("HDR10+ · JSON");
        BrowseHdrButton.Content = T("File …");
        LabelActiveAreaCrop.Content = T("Active Area / Crop");
        LabelFrameDelay.Content = T("Frame Delay");
        LabelSceneCutFix.Content = T("Scene-Cut-Fix");
        LabelLevel6Metadata.Content = T("Level 6 Metadata");
        LabelCustomJSON.Content = T("Custom JSON");
        LabelLeft.Text = T("Left");
        LabelTop.Text = T("Top");
        LabelRight.Text = T("Right");
        LabelBottom.Text = T("Bottom");
        InjectorDelayHint.Text = T("Delay (frames) · positive = duplicate frames, negative = remove frames").Replace(" · ", Environment.NewLine);
        OutputFileLabel.Text = T("Output"); BrowseOutputButton.Content = T("Browse…"); 
        StartInjectorButton.Content = T("Inject");
        InjectorResetButton.Content = T("Reset");
        InstallFullEl.Content = T("Install complete EL layer");
        ElInjectionLabel.Text = T("Injection method");
        ElStandard.Content = T("Standard"); ElMakeMkv.Content = T("makeMKV"); ElNoAud.Content = T("Disable AUD NALUs");
        RemoveHdr10Plus.Content = T("Remove embedded HDR10+");
          InjectorGenerateDv.Content = T("Also generate Dolby Vision");
          InjectorGeneratedDvTitle.Text = T("Dolby Vision");
          InjectorVideoGroup.Text = T("Video"); InjectorMetadataGroup.Text = T("Metadata");
          InjectorUseArea.Content = T("Edit Active Area");
          AreaDetected.Content = T("Use detected video borders"); AreaUnchanged.Content = T("Leave unchanged"); AreaManual.Content = T("Set Active Area manually");
          AreaLeftLabel.Text = T("Left"); AreaTopLabel.Text = T("Top"); AreaRightLabel.Text = T("Right"); AreaBottomLabel.Text = T("Bottom");
          InjectorChangeFps.Content = T("Change FPS"); FpsOriginal.Content = T("Keep original");
          InjectorMux.Content = T("Mux into new container");
          InjectorSceneFix.Content = T("Fix RPU scene-cut flags");
          InjectorL6Enabled.Content = T("HDR / RPU Level 6 metadata");
          L6None.Content = T("Leave unchanged"); L6ToRpu.Content = T("Video HDR to RPU L6"); L6ToVideo.Content = T("RPU L6 to video HDR");
          InjectorCustomEnabled.Content = T("Edit RPU with JSON"); 
          InjectorCustomJson.ToolTip = T("Select or drop a custom dovi_tool JSON file. Its RPU edits are applied during processing."); ToolTipService.SetShowOnDisabled(InjectorCustomJson, true); InjectorCustomBrowse.Content = "…"; InjectorCustomBrowse.ToolTip = OptionTooltips.Text("InjectorCustomBrowse"); InjectorCustomOrderLabel.Text = T("Custom edit order");
          CustomFirst.Content = T("Before other RPU edits"); CustomLast.Content = T("After other RPU edits");
        LabelEditRPU.Content = T("Edit RPU");
        VideoStageLabel.Text = T("VIDEO");
        RpuStageLabel.Text = T("RPU");
        
        LabelVIDEO.Text = T("VIDEO");
        WelcomeTitle.Text = T("Welcome");
        UpdateLink.Inlines.Clear();
        UpdateLink.Inlines.Add(T("DDVT update available"));
        if (_toolUpdateCount > 0) { ToolUpdateLink.Inlines.Clear(); ToolUpdateLink.Inlines.Add(T("Tool updates: {0}", _toolUpdateCount)); }
        WelcomeSubtitle.Text = T("A complete toolkit for Dolby Vision, HDR10+ and HDR workflows.");
        HomeSourceLabel.Text = T("Source video");
        HomeSourceHint.Text = T("Select or drop a source video…");
        SetFileInputHints();
        HomeBrowseButton.Content = T("File …");
        NavHome.Content = "⌂   " + T("Home");
        NavHelpLabel.Text = T("Help");
        NavHelp.ToolTip = T("Help");
        System.Windows.Automation.AutomationProperties.SetName(NavHelp, T("Help"));

                NavOptions.Content = "⚙   " + T("Options");
        NavLogs.Content = "▤   " + T("Logs");
        NavAbout.Content = "ⓘ   " + T("About");
        TileHybridDesc.Text = KeepTileSymbolsTogether(T("HDR / Dolby Vision processing, delay, FPS and muxing"));
        TileDemuxDesc.Text = KeepTileSymbolsTogether(T("Extract streams and metadata"));
        TileInjectorDesc.Text = KeepTileSymbolsTogether(T("Inject Dolby Vision and HDR10+"));
        TileGeneratorDesc.Text = KeepTileSymbolsTogether(T("Generate HDR10+ or Dolby Vision metadata from a PQ video."));
        TileRemoverDesc.Text = KeepTileSymbolsTogether(T("Remove Dolby Vision and HDR10+"));
        TileMediaInfoDesc.Text = KeepTileSymbolsTogether(T("Detailed media information and reports"));
        AnalyzeVideoButton.Content = T("Active Area analysis");
        SceneCutsButton.Content = T("Scenecuts analysis");
        SaveMediaInfoButton.Content = DdvtActionIcons.Save();
        SaveMediaInfoButton.ToolTip = T("Save MediaInfo");
        CompactSaveMediaInfoButton.Content = DdvtActionIcons.Save();
        CompactSaveMediaInfoButton.ToolTip = T("Save MediaInfo");
        MediaInfoActionsTitle.Text = T("File and metadata actions");
        UpdateDetachMediaInfoButton();
        BitratePlotButton.Content = T("Video bitrate plot");
        DvPlotButton.Content = T("Dolby Vision plot");
        HdrPlotButton.Content = T("HDR Plot");
        Hdr10PlusPlotButton.Content = T("HDR10+ Plot");
        SceneCutsTextButton.Content = T("RPU scene cuts text file");
        TileMkvDesc.Text = KeepTileSymbolsTogether(T("Convert MKV files to MP4"));
        TileOptionsDesc.Text = KeepTileSymbolsTogether(T("Global settings and configuration"));
        SidebarVersionRun.Text = DdvtVersion.ProductName;

        if (_currentModule == "Home")
            GlobalStatus.Text = T("Ready – Select a function from the menu or the tiles.");
        else if (_modules.TryGetValue(_currentModule, out var currentModule))
        {
            ModuleTitle.Text = T(currentModule.Title);
            ModuleDescription.Text = T(currentModule.Description);
        }
        if (_currentModule == "Generator")
        {
            InputHeading.Text = T("Source video · MKV / MP4 / HEVC / H265");
            ApplySeiToolTips();
            GeneratorTypeSwitch.ToolTip = T("Choose between HDR10+ and Dolby Vision RPU generation.");
            if (GeneratorHdrMode)
            {
                ApplyHdrLabOptionsLanguage();
                ModuleDescription.Text = T("Experimental HDR10+ Profile A generation from PQ video. Scene analysis uses HDR-Analyze; RGB statistics are sampled.");
                InputHeading.Text = T("Source video · MKV / MP4 / HEVC / H265");
                RunButton.Content = T("Generate HDR10+ JSON");
            }
        }
        if (_currentModule == "MediaInfo" && _currentVideoAnalysis is { } video && DolbyVisionProfile5Notice.Visibility == Visibility.Visible)
            UpdateDolbyVisionWarning(video);
        Grid.SetColumn(AnalysisDetectionStatus, 1);
        AnalysisDetectionStatus.Margin = new Thickness(0);
        BrowseButton.Content = T("File …");
        ClearButton.Content = T("Reset");
        if (_currentModule == "MediaInfo")
            CompactRestoreButton.ToolTip = OptionTooltips.Text("CompactRestoreButton");
        if (ActiveAreaVisualPanel.Visibility == Visibility.Visible && _labelVideoArea is { } area) SetAreaPixelLabels(area, _labelRpuArea);
        ApplyDesignVisuals();
    }

    private string? _sharedSourceVideo;
    private bool _restoringSharedSource;
    private string? _sourceViewModule;
    private readonly Dictionary<string, string> _moduleSources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _folderSourceVersions = new(StringComparer.Ordinal);
    private long _sharedSourceVersion;

    private string? _sourceFailureModule;

    private void SetPanels(UIElement active)
    {
        UpdateSceneCutCancelButton();
        InfoBadgeAnimatedOutline.SetSuppressed(ModulePanel, false);
        // Shared action row: selection counts are restored only by the active removal view.
        RemovalSelectionCountBadge.Visibility = Visibility.Collapsed;
        MkvSelectionStatusBadge.Visibility = Visibility.Collapsed;
        if (_finishedStatusModule != _currentModule)
        {
            _finishedStatusModule = null;
            ResetBadgeColors();
        }
        if (_processStageModule != _currentModule) HideProcessStages();
        if (_currentModule != "MKVtoMP4") ReleaseForcedMp4Audio();
        Mp4AudioWarningBadge.Visibility = Visibility.Collapsed;
        Mp4SingleAudioBadges.Visibility = Visibility.Collapsed;
        if (_currentModule != "MKVtoMP4") CloseMkvBatchLog();
        _moduleViewVersion++;
        ResetModuleToolTips();
        QueueIdleBadge();
        UpdateEditorHover();
        ClearModuleInputPresentation();
        SetInputWarning(SourceInputWarning, null);
        SetInputWarning(RemovalOutputWarning, null);
        if (_sourceFailureModule is not null && _sourceFailureModule != _currentModule)
        {
            _sourceFailureModule = null;
            SourceFailureStatus.Visibility = Visibility.Collapsed;
        }
        ResetBadgeColors();
        Grid.SetRow(WorkflowInfoText, 1);
        Grid.SetRowSpan(WorkflowInfoText, 1);
        WorkflowInfoText.TextAlignment = TextAlignment.Left;
        // Reset shared module surfaces before the selected module restores its own view.
        MediaInfoPanel.Visibility = RpuEditorPanel.Visibility = Visibility.Collapsed;
        Demux.Visibility = Visibility.Collapsed;
        ModuleStatusCard.Visibility = ModuleNote.Visibility = InputHelp.Visibility = Visibility.Collapsed;
        RunButton.Visibility = ClearButton.Visibility = Visibility.Visible;
        GeneratorTypeSwitch.Visibility = Visibility.Collapsed;
        GeneratorPanel.Visibility = Visibility.Collapsed;
        HdrLabOptions.Visibility = HdrLabOutputSection.Visibility = Visibility.Collapsed;
        LeaveWorkflowView();
        Grid.SetColumn(AnalysisDetectionStatus, 1);
        AnalysisDetectionStatus.Margin = new Thickness(0);
        BrowseRemoverFolder.Visibility = RemovalPanel.Visibility = RemovalWarning.Visibility = Visibility.Collapsed;
        WorkflowInfoText.Visibility = Visibility.Collapsed;
        InputHeading.FontSize = 16;
        if (active == HomePanel || active == ModulePanel)
        {
            if (_sourceViewModule is not null && _sourceViewModule != "Home" && Directory.Exists(InputPath.Text.Trim()))
            {
                _moduleSources[_sourceViewModule] = InputPath.Text;
                _folderSourceVersions[_sourceViewModule] = _sharedSourceVersion;
            }
            string nextSource = _currentModule != "Home" && _moduleSources.TryGetValue(_currentModule, out var saved) &&
                _folderSourceVersions.GetValueOrDefault(_currentModule, -1) == _sharedSourceVersion && Directory.Exists(saved.Trim())
                ? saved : _sharedSourceVideo ?? string.Empty;
            _restoringSharedSource = true;
            try { InputPath.Text = nextSource; }
            finally { _restoringSharedSource = false; }
            _sourceViewModule = _currentModule;
        }
        HybridPanel.Visibility = HybridSourceArea.Visibility = HybridSourceVideoSummary.Visibility = Visibility.Collapsed;
        InjectorPanel.Visibility = Visibility.Collapsed;
        InjectorSourceArea.Visibility = InjectorSummary.Visibility = GeneratorSummary.Visibility = GeneratorSourceArea.Visibility = Visibility.Collapsed;
        OptionsPanel.Visibility = Visibility.Collapsed;

HomePanel.Visibility = Visibility.Collapsed;
        ModulePanel.Visibility = Visibility.Collapsed;
        LogsPanel.Visibility = Visibility.Collapsed;

        bool logsView = active == LogsPanel;
        StatusFooterBorder.Visibility = logsView || active == HomePanel ? Visibility.Collapsed : Visibility.Visible;
        ModuleScroll.Visibility = logsView ? Visibility.Collapsed : Visibility.Visible;
        active.Visibility = Visibility.Visible;
        if (active == ModulePanel) RefreshModulePrerequisites();
        ModuleScroll.VerticalScrollBarVisibility = active == HomePanel ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        if (active == HomePanel) Dispatcher.BeginInvoke(new Action(FitHomeTiles));
        ModuleScroll.ScrollToTop();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => ModuleScroll.ScrollToTop()));
        RefreshMediaInfoAreaEditor();
        UpdateMkvToMp4SourceFrame();
    }

    private void HomeLayout_SizeChanged(object sender, SizeChangedEventArgs e) => FitHomeTiles();

    private void FitHomeTiles()
    {
        if (HomePanel is null || HomeTiles is null || HomeSourceFrame is null ||
            WelcomeTitle is null || WelcomeSubtitle is null || ModuleScroll is null ||
            HomePanel.Visibility != Visibility.Visible || ModuleScroll.ActualHeight <= 0) return;

        static double Occupied(FrameworkElement element) => element.ActualHeight + element.Margin.Top + element.Margin.Bottom;
        double available = ModuleScroll.ActualHeight - Occupied(WelcomeTitle) -
            Occupied(WelcomeSubtitle) - Occupied(HomeSourceFrame) - HomePanel.Margin.Top - HomePanel.Margin.Bottom - 2;
        double height = Math.Clamp(available, 0, 560);
        if (Math.Abs(HomeTiles.Height - height) > 0.5) HomeTiles.Height = height;
    }

    private void ShowHome()
    {
        SaveModulePositions();
        HighlightNavigation("Home");
        _currentModule = "Home";
        SetPanels(HomePanel);
        HomeSourcePath.IsEnabled = HomeBrowseButton.IsEnabled = _activeOperationCount == 0;
    }

    private void ShowModule(string key)
    {
        if (key is "MediaInfo") { ShowMediaInfo(resetResults: false); return; }

        if (!_modules.TryGetValue(key, out var module)) return;
        if (key == "Options") { ShowOptions(); return; }
        if (key is "Remover" or "MKVtoMP4") { ShowRemover(module); return; }
        if (key == "Demuxer") { ShowDemuxer(module); return; }
        _currentModule = key;
        SetPanels(ModulePanel);
        ShowIdleModuleStatus(key);
        ModuleTitle.Text = T(module.Title);
        ModuleDescription.Text = T(module.Description);
        InputHeading.FontSize = 16;
        InputHeading.Text = T("Input file or folder");
        InputHelp.Visibility = ModuleNote.Visibility = ModuleStatusCard.Visibility = Visibility.Collapsed;
        BrowseButton.Content = T("File …");
        RunButton.Content = T("Start"); ClearButton.Content = T("Reset");
        bool nativeInjector = key == "Injector";
        bool nativeHybrid = key == "Hybrid";
        if (nativeHybrid) ShowHybridControls();
        RpuEditorPanel.Visibility = Visibility.Collapsed;
        InjectorPanel.Visibility = nativeInjector ? Visibility.Visible : Visibility.Collapsed;
        ModuleStatusCard.Visibility = nativeInjector || nativeHybrid ? Visibility.Collapsed : Visibility.Visible;
        MediaInfoPanel.Visibility = Visibility.Collapsed;
        RunButton.Visibility = nativeInjector || nativeHybrid ? Visibility.Collapsed : Visibility.Visible;
        ClearButton.Visibility = nativeInjector || nativeHybrid ? Visibility.Collapsed : Visibility.Visible;
        if (key == "Generator")
        {
            GeneratorTypeSwitch.Visibility = Visibility.Visible;
            GeneratorTypeSwitch.IsEnabled = _activeOperationCount == 0;
            GeneratorTypeSwitch.ToolTip = T("Choose between HDR10+ and Dolby Vision RPU generation.");
            if (GeneratorHdrMode) ShowHdrLab();
            else ShowGenerator();
        }
        InjectorResetButton.IsEnabled = !nativeInjector || _activeOperationCount == 0;
        if (nativeInjector)
        {
            InputHeading.Text = T("Source video · MKV / MP4 / HEVC / H265");
            RunButton.Visibility = ClearButton.Visibility = Visibility.Collapsed;
            InjectorSourceLabel.Text = T("Source video · MKV / MP4 / HEVC / H265");
            RemoveHdr10Plus.Visibility = Visibility.Collapsed;
            InputHelp.Visibility = ModuleNote.Visibility = Visibility.Collapsed;
            _beforeWorkflow = CaptureMediaInfoFooter();
            ConfigureWorkflowFooter(T("RPU"));
            VideoStageLabel.Text = T("VIDEO"); RpuStageLabel.Text = T("RPU"); 
            UpdateInjectorInputMode();
            if (!string.IsNullOrWhiteSpace(InputPath.Text)) { UpdateInjectorOutputPath(); AfterModuleSwitch(ScheduleInjectorAnalysis); }
        }
        GlobalStatus.Text = T("Selected module: ") + (T(module.Title));
        
#if DDVT_BADGE_PREVIEW
        if (nativeInjector)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                new Action(ShowInjectorBadgePreview));
#endif
        HighlightNavigation(key);
#if DDVT_LAYOUT_PREVIEW
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            new Action(ShowLayoutPreview));
#endif
    }


    private void ShowIdleInputHint() => ShowIdleModuleStatus(_currentModule);

    private void ShowIdleModuleStatus(string key)
    {
        ResetBadgeColors();
        SetMediaInfoFooterCompleted(false);
        AnalysisDetectionStatus.Visibility = AnalysisStagesPanel.Visibility = Visibility.Collapsed;
        CompletedLetterboxPanel.Visibility = ActiveAreaVisualPanel.Visibility = Visibility.Collapsed;
        DolbyVisionProfile5Notice.Visibility = ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
        SceneCutStatusPanel.Visibility = Visibility.Collapsed;
        StatusProgressPanel.Visibility = RpuProgressBar.Visibility = RpuProgressText.Visibility = Visibility.Collapsed;
        RpuProgressBar.IsIndeterminate = false;
        StatusProgressText.Text = string.Empty;
        ReadyBadge.Text = string.Empty;
        ReadyBadge.Visibility = Visibility.Visible;
        ReadyBadge.ToolTip = null;
        WorkflowInfoText.Text = string.Empty;
        WorkflowInfoText.Foreground = (System.Windows.Media.Brush)FindResource("TextMuted");
        WorkflowInfoText.Visibility = Visibility.Collapsed; ReadyBadge.Visibility = Visibility.Collapsed; HideInactiveProgress();
    }
    private void HighlightNavigation(string key)
    {
#if DDVT_BADGE_PREVIEW
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => ShowModuleInputBadgePreview(key)));
#endif

        RefreshSceneCutStatus();
        var buttons = new Dictionary<string, Button> {
            ["Home"]=NavHome,["Hybrid"]=NavHybrid,["Demuxer"]=NavDemuxer,["Injector"]=NavInjector,
            ["Generator"]=NavGenerator,["Remover"]=NavRemover,
            ["MediaInfo"]=NavMediaInfo,["MKVtoMP4"]=NavMKVtoMP4,["Options"]=NavOptions
        };
        foreach (var b in buttons.Values)
        {
            b.Background = DdvtPalette.Get("ClearSurface");
            b.BorderBrush = DdvtPalette.Get("ClearSurface");
            b.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "TextMain");
        }
        if (buttons.TryGetValue(key, out var selected))
        {
            selected.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Panel2");
            selected.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "Accent");
        }
    }

    private void ShowLogs()
    {
        _currentModule = "Logs";
        SetPanels(LogsPanel);
        LogsTitle.Text = T("Logs & Reports");
        LogsDescription.Text = T("Reports and analysis output from DDVT workflows.");
        InitializeLogs();
        GlobalStatus.Text = T("Log overview opened.");
        HighlightNavigation("Logs");
    }

    private void ShowAbout()
    {
        new AboutWindow(this, () => OpenLicenseClick(this, new RoutedEventArgs())).ShowDialog();
    }
    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (_sourceChangesLocked) return;
        var dialog = new OpenFileDialog { Filter = T("Source video files") + "|*.mkv;*.mp4|" + T("All files") + "|*.*" };
        if (_currentModule == "MediaInfo") dialog.Filter = T("Source video files") + "|*.mkv;*.mp4;*.m2ts;*.ts;*.hevc;*.h265;*.mov;*.m4v;*.iso;*.mpls;index.bdmv|" + T("Dolby Vision files") + "|*.bin|" + T("HDR10+ JSON") + "|*.json|" + T("All files") + "|*.*";
        if (_currentModule == "Home")
            dialog.Filter = T("Source video files") + "|*.mkv;*.mp4;*.m2ts;*.ts;*.hevc;*.h265;*.mov;*.m4v;*.iso;*.mpls;index.bdmv;*.bin;*.json;*.xml|" + T("All files") + "|*.*";
        if (_currentModule is "Generator" or "Injector")
            dialog.Filter = T("Source video files") + "|*.mkv;*.mp4;*.hevc;*.h265";
        if ((_currentModule is "Remover" or "MKVtoMP4")) dialog.Filter = T("Source video files") + (IsMKVtoMP4 ? "|*.mkv" : "|*.mkv;*.mp4;*.hevc;*.h265");
        if (_currentModule == "Demuxer")
            dialog.Filter = T("Demuxer files") + "|*.mkv;*.mp4;*.m2ts;*.hevc;*.h265;*.bin";
        if (_currentModule == "Hybrid")
            dialog.Filter = T("Source video files") + "|*.mkv;*.mp4";
        if (dialog.ShowDialog() == true)
        {
            bool sameInput = string.Equals(InputPath.Text, dialog.FileName, StringComparison.OrdinalIgnoreCase);
            bool sameMediaInfoFile = _currentModule == "MediaInfo" && sameInput;
            InputPath.Text = dialog.FileName;
            if (sameMediaInfoFile) { if (BluRayPlaylists.IsSource(dialog.FileName)) QueueSourceValidation(dialog.FileName); else _ = RunVideoRpuAnalysisAsync(dialog.FileName); }
            if (sameInput && (_currentModule is "Remover" or "MKVtoMP4")) _ = PrepareRemovalAsync();
            if (sameInput && _currentModule == "Demuxer" && _demuxCancellation == null)
                _ = PrepareDemuxAsync();
            if (_currentModule == "Injector") { _outputPathUserEdited = false; UpdateInjectorOutputPath(); }
        }
    }

    private void BrowseRpuOutput_Click(object sender, RoutedEventArgs e)
    {
        string? input = string.IsNullOrWhiteSpace(InputPath.Text) ? null : InputPath.Text.Trim();
        string inputExt = input is not null ? Path.GetExtension(input) : ".mkv";
        if (inputExt is not ".mkv" and not ".mp4") inputExt = ".mkv";
        string defaultName = input is not null
            ? Path.GetFileNameWithoutExtension(input) + "_[Injected]" + inputExt
            : "injected.mkv";

        var dialog = new SaveFileDialog
        {
            Title = T("Choose output file"),
            Filter = InjectorMux.IsChecked == true ? T("Video files") + "|*.mkv;*.mp4|" + T("MKV") + "|*.mkv|" + T("MP4") + "|*.mp4" : T("HEVC files") + "|*.hevc",
            DefaultExt = InjectorMux.IsChecked == true ? inputExt : ".hevc",
            AddExtension = true,
            OverwritePrompt = false,
            FileName = string.IsNullOrWhiteSpace(RpuOutputPath.Text)
                ? defaultName
                : Path.GetFileName(RpuOutputPath.Text.Trim()),
            InitialDirectory = OutputFolderPreference.GetInitialDirectory(input ?? string.Empty),
            CheckPathExists = true
        };

        if (dialog.ShowDialog() == true)
        {
            if (input is not null && File.Exists(input) &&
                !OutputFolderPreference.RememberSelectedPath(dialog.FileName, input))
                ToolMessageDialog.ShowFolderSaveWarning(this);
            RpuOutputPath.Text = dialog.FileName;
        }
    }

    private void BrowseInjectorRpu_Click(object sender, RoutedEventArgs e)
    {
        if (_sourceChangesLocked) return;
        var dialog = new OpenFileDialog
        {
            Title = T("Select Dolby Vision file for injection"),
            Filter = T("Dolby Vision files") + "|" + FileInputRules.DolbyVisionPattern,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) { InjectorRpuPath.Text = dialog.FileName; UpdateInjectorOutputPath(); }
    }

    private void BrowseInjectorHdr10Plus_Click(object sender, RoutedEventArgs e)
    {
        if (_sourceChangesLocked) return;
        var dialog = new OpenFileDialog
        {
            Title = T("Select HDR10+ JSON file"),
            Filter = T("HDR10+ JSON") + "|" + FileInputRules.JsonPattern,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) { InjectorHdr10PlusPath.Text = dialog.FileName; UpdateInjectorOutputPath(); }
    }

    private void InputPath_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (InvalidBluRayFolderInfo is not null) InvalidBluRayFolderInfo.Visibility = Visibility.Collapsed;
        if (MediaInfoSourceBadges is not null) { MediaInfoSourceBadges.Inlines.Clear(); MediaInfoSourceBadges.Visibility = Visibility.Collapsed; }
        UpdateSourcePathDisplay();
        RefreshSceneCutStatus();
        if (!IsInitialized || _resettingFileInput || _restoringSharedSource) return;
        _moduleViewVersion++;
        ClearModuleInputPresentation();
        _sourceValidation?.Cancel();
        _sharedSourceVideo = null;
        if (_currentModule == "Injector")
        {
            _injectorVideo = null;
            _injectorRpu = null;
            _injectorDvValid = false;
            ScheduleHdrJsonValidation();
        }
        if (_currentModule == "Hybrid")
        {
            _hybridVideo = null;
            CompletedLetterboxPanel.Visibility = Visibility.Collapsed;
        }
        _standaloneMetadata = null;
        _mediaInfoAreaEditor?.SetApplyAvailable(false);
        ClearFolderInputWarnings();
        SetInputWarning(SourceInputWarning, null);
        SetInputWarning(HomeSourceWarning, null);
        SetInputWarning(RemovalOutputWarning, null);
        string candidate = InputPath.Text.Trim().Trim('"');
        RefreshModulePrerequisites();
        if (_currentModule == "Hybrid" && !ValidateHybridInputKinds(sourceChanged: true)) { UpdateHybridAvailability(); return; }
        if (_currentModule == "Hybrid") CheckHybridBatchNotice();

        QueueSourceValidation(candidate);
    }

    private void ContinueSourceInput(string candidate, bool validated)
    {
        if (candidate.Length == 0) _sharedSourceVideo = null;
        else if (validated)
        {
            if (!string.Equals(_sharedSourceVideo, candidate, StringComparison.OrdinalIgnoreCase)) _sharedSourceVersion++;
            _sharedSourceVideo = candidate;
        }
        if (_currentModule == "Hybrid" && File.Exists(candidate) && !IsHybridVideoFile(candidate))
        {
            _hybridVideo = null;
            HybridOptions.Visibility = Visibility.Visible;
            UpdateHybridAvailability();
            SetInputWarning(SourceInputWarning, T("Please select a supported input ({0}).", "MKV / MP4"));
            return;
        }
        if (_currentModule == "Generator")
        {
            if (GeneratorHdrMode) UpdateHdrLabOutput();
            _ = PrepareGeneratorAsync();
            return;
        }
        if (_currentModule == "Hybrid") { UpdateHybridOutput(); ScheduleHybridAnalysis(sourceChanged: true); if (HybridBatchMode) ScheduleHybridAnalysis(sourceChanged: false); return; }
        if ((_currentModule is "Remover" or "MKVtoMP4")) { _ = PrepareRemovalAsync(); return; }
        if (_currentModule == "Demuxer") { _ = PrepareDemuxAsync(); return; }
        if (_currentModule == "Injector") { _outputPathUserEdited = false; UpdateInjectorOptionGroups(); UpdateInjectorOutputPath(); ScheduleInjectorAnalysis(); return; }
        if (_currentModule != "MediaInfo") return;
        _currentVideoAnalysis = null; _mediaInfoAnalysisPath = null; AnalysisResults.Clear(); UpdateDetachMediaInfoButton(); SaveMediaInfoButton.IsEnabled = false;
        SetMediaInfoInputBusy(false); AnalysisDetectionStatus.Text = string.Empty; AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
        DolbyVisionProfile5Notice.Text = string.Empty; DolbyVisionProfile5Notice.Visibility = Visibility.Collapsed;
        ActiveAreaVisualPanel.Visibility = ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed; SetMediaInfoFooterCompleted(false);
        AnalysisStagesPanel.Visibility = StatusProgressPanel.Visibility = ReadyBadge.Visibility = Visibility.Collapsed;
        RpuProgressBar.Visibility = Visibility.Collapsed;
        if (candidate.Length > 0 && File.Exists(candidate)) _ = RunVideoRpuAnalysisAsync(candidate);
    }
    private void Input_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Input_Drop(object sender, DragEventArgs e)
    {
        if (_sourceChangesLocked) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            string droppedPath = files[0];
            bool sameMediaInfoFile = _currentModule == "MediaInfo" &&
                string.Equals(InputPath.Text.Trim(), droppedPath, StringComparison.OrdinalIgnoreCase);
            InputPath.Text = droppedPath;
            if (_currentModule == "Injector") { _outputPathUserEdited = false; UpdateInjectorOutputPath(); }
            else if (sameMediaInfoFile && _activeOperationCount == 0)
            {
                if (BluRayPlaylists.IsSource(droppedPath)) QueueSourceValidation(droppedPath);
                else _ = RunVideoRpuAnalysisAsync(droppedPath);
            }
        }
    }

    private void InjectorFile_PreviewDragOver(object sender, DragEventArgs e)
    {
        bool allowed = e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0;
        e.Effects = allowed ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private void InjectorRpu_Drop(object sender, DragEventArgs e)
    {
        if (_sourceChangesLocked) return; if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) InjectorRpuPath.Text = files[0]; }
    private void InjectorHdr_Drop(object sender, DragEventArgs e)
    {
        if (_sourceChangesLocked) return; if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) InjectorHdr10PlusPath.Text = files[0]; }

    private void UpdateInjectorInputMode() { UpdateInjectorInputModeVisibility(); }
    private void InjectorMetadata_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_resettingFileInput) return;
        if (IsInitialized && sender == InjectorRpuPath) SetInputWarning(InjectorRpuWarning, null);
        UpdateInjectorOutputPath();
        if (_currentModule != "Injector") return;
        UpdateInjectorInputMode();
        if (sender == InjectorRpuPath)
        {
            _injectorIsP7El = false;
            ScheduleInjectorAnalysis();
            string path = InjectorRpuPath.Text.Trim();
            if (path.Length > 0 && !FileInputRules.IsDolbyVision(path))
                SetInputWarning(InjectorRpuWarning, T("Please select a supported input ({0}).", "Dolby Vision · BIN / HEVC / H265 / XML"));
        }
        else ScheduleHdrJsonValidation();
    }

    private void UpdateInjectorOutputPath()
    {
        if (_outputPathUserEdited || string.IsNullOrWhiteSpace(InputPath.Text) || !File.Exists(InputPath.Text)) return;
        var input = InputPath.Text.Trim(); var ext = Path.GetExtension(input);
        bool hasRpu = !string.IsNullOrWhiteSpace(InjectorRpuPath.Text);
        bool hasHdr = !string.IsNullOrWhiteSpace(InjectorHdr10PlusPath.Text);
        string tag = _injectorIsP7El ? (InstallFullEl.IsChecked == true ? "DV P7 EL" : "DV P8 RPU") : hasRpu ? (_injectorDvProfile is int profile && profile != 8 ? "RPU P8" : "RPU") : "";
        if (CanGenerateInjectorDv && InjectorGenerateDv.IsChecked == true && !hasRpu && hasHdr) tag = "DV P8";
        if (hasHdr) tag += (tag.Length > 0 ? "_" : "") + "HDR10+";
        string suffix = tag.Length > 0 ? " [" + tag + "]" : " [injected]";
        _settingDefaultOutputPath = true;
        try { RpuOutputPath.Text = Path.Combine(OutputFolderPreference.GetInitialDirectory(input), Path.GetFileNameWithoutExtension(input) + suffix + (InjectorMux.IsChecked == true ? (ext.ToLowerInvariant() is ".hevc" or ".h265" ? ".mkv" : ext) : ".hevc")); }
        finally { _settingDefaultOutputPath = false; }
    }

    private void RpuOutputPath_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized) SetInputWarning(InjectorOutputWarning, null); if (IsInitialized && !_settingDefaultOutputPath && _currentModule == "Injector") _outputPathUserEdited = true; }

    private void ShowMediaInfo(bool resetResults = false)
    {
        _currentModule = "MediaInfo";
        SetPanels(ModulePanel);
        string selectedPath = InputPath.Text.Trim();
        bool sameFile = !resetResults && IsSameMediaInfoPath(_mediaInfoAnalysisPath, selectedPath)
            && _currentVideoAnalysis != null;
        ModuleTitle.Text = T("MediaInfo");
        GlobalStatus.Visibility = Visibility.Collapsed;
        ModuleDescription.Text = T("Detailed media information and analysis reports.");
        ClearButton.Content = T("Reset");
        BrowseButton.Content = T("File …");
        InputHeading.Text = T("Video file");
        InputHelp.Visibility = Visibility.Collapsed;
        RpuEditorPanel.Visibility = Visibility.Collapsed; MediaInfoPanel.Visibility = Visibility.Visible;
        RunButton.Visibility = ClearButton.Visibility = Visibility.Collapsed;
        InputPath.IsEnabled = _activeOperationCount == 0;
        BrowseButton.IsEnabled = _activeOperationCount == 0;
        ClearButton.IsEnabled = _activeOperationCount == 0;
        ModuleNote.Text = string.Empty;
        ModuleNote.Visibility = Visibility.Collapsed;
        ModuleStatusCard.Visibility = Visibility.Collapsed;
        ReadyBadge.Visibility = Visibility.Visible;
        if (!sameFile) ReadyBadge.Text = string.Empty;
        if (resetResults || !sameFile)
        {
            _mediaInfoFooterRestorePending = null;
            _currentVideoAnalysis = null;
            _mediaInfoAnalysisPath = null;
            AnalysisResults.Clear(); UpdateDetachMediaInfoButton();
            SaveMediaInfoButton.IsEnabled = false;
            AnalyzeVideoButton.IsEnabled = false;
            AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
            AnalysisDetectionStatus.Text = string.Empty;
            DolbyVisionProfile5Notice.Text = string.Empty;
            DolbyVisionProfile5Notice.Visibility = Visibility.Collapsed;
            ActiveAreaVisualPanel.Visibility = Visibility.Collapsed;
            ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
            AnalysisStagesPanel.Visibility = Visibility.Collapsed;
            ReadyBadge.Visibility = Visibility.Collapsed;
            RpuProgressBar.Visibility = Visibility.Collapsed;
            RpuProgressBar.Value = 0;
            RpuProgressBar.IsIndeterminate = false;
            RpuProgressText.Text = T("Select a file and start the analysis.");
            StatusProgressText.Text = string.Empty;
            SetMediaInfoFooterCompleted(false);
        }
        else if (_mediaInfoAnalysisInProgress)
        {
            SetMediaInfoFooterCompleted(false);
            AnalysisStagesPanel.Visibility = Visibility.Visible;
        }
        else if (_mediaInfoOperationInProgress)
        {
            SetMediaInfoFooterCompleted(false);
            AnalysisStagesPanel.Visibility = Visibility.Collapsed;
            RpuProgressBar.Visibility = Visibility.Visible;
            RpuProgressBar.IsIndeterminate = true;
        }
        else if (_currentVideoAnalysis is not null)
        {
            SetMediaInfoFooterCompleted(true);
            RenderVideoDetection(_currentVideoAnalysis);
            if (_currentVideoAnalysis.DetectedAreaValues is not null) UpdateActiveAreaVisual(_currentVideoAnalysis);
            AnalyzeVideoButton.IsEnabled = _activeOperationCount == 0;
            SaveMediaInfoButton.IsEnabled = !string.IsNullOrWhiteSpace(AnalysisResults.Text);
            UpdateMediaInfoActionAvailability();
            ReadyBadge.Visibility = Visibility.Collapsed;
            ReadyBadge.Text = string.Empty;
        }
        else
        {
            SetMediaInfoFooterCompleted(false);
            AnalysisStagesPanel.Visibility = ReadyBadge.Visibility = Visibility.Collapsed;
        }
        HighlightNavigation("MediaInfo");
        UpdateMediaInfoActionAvailability();
        if (sameFile && !_mediaInfoOperationInProgress && _mediaInfoFooterRestorePending is { } restoreState)
        {
            RestoreMediaInfoFooter(restoreState);
            _mediaInfoFooterRestorePending = null;
        }
        if (string.IsNullOrWhiteSpace(selectedPath) && _activeOperationCount == 0) ShowIdleInputHint();
        if (!sameFile && _activeOperationCount == 0 && !string.IsNullOrWhiteSpace(selectedPath) &&
            (File.Exists(selectedPath) || BluRayPlaylists.IsSource(selectedPath)))
            AfterModuleSwitch(() =>
            {
                if (_currentModule != "MediaInfo" || InputPath.Text.Trim() != selectedPath) return;
                // Route discs and metadata through the same input dispatcher as drag and drop.
                // ISO files must enter playlist selection before video analysis.
                QueueSourceValidation(selectedPath);
            });
    }

    private static bool IsSameMediaInfoPath(string? first, string second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return string.Equals(first.Trim(), second.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    // Shared presentation for MediaInfo and Injector analysis.
    private void ApplyAnalysisVideoStatus(string status)
    {
                SetAnalysisStages(0);
                RpuProgressBar.Visibility = Visibility.Visible;
                RpuProgressBar.IsIndeterminate = true;
                RpuProgressText.Text = status;
                SetMediaInfoProgressBadge(status);
                GlobalStatus.Visibility = Visibility.Collapsed;
                GlobalStatus.Text = status;
                ModuleStatus.Text = status;
            
    }

    private bool _rpuStageAbsent;

    private void ApplyAnalysisStatus(string status, ref bool rpuStageFailed)
    {
                if (_activeOperationCount > 0) return;
                RpuProgressBar.Visibility = Visibility.Visible;
                GlobalStatus.Visibility = Visibility.Collapsed;
                if (status.StartsWith("CROPDETECT|START|", StringComparison.Ordinal))
                {
                    var parts = status.Split('|');
                    int current = int.TryParse(parts.ElementAtOrDefault(2), out var c) ? c : 0;
                    int total = int.TryParse(parts.ElementAtOrDefault(3), out var t) ? t : 10;
                    string position = parts.ElementAtOrDefault(4) ?? string.Empty;
                    _activeAnalysisStage = 2;
                    SetAnalysisStages(2, failedStage: rpuStageFailed ? 1 : null, rpuAbsent: _rpuStageAbsent);
                    RpuProgressBar.IsIndeterminate = false;
                    RpuProgressBar.Value = total > 0 ? (current - 1) * 100.0 / total : 0;
                    StatusProgressText.Text = $"{RpuProgressBar.Value:0} %";
                    string message = T("Analyzing Active Area …") +
                        (position.Length > 0 ? " – " + T("Movie position ") + position : string.Empty);
                    RpuProgressText.Text = message;
                    SetMediaInfoProgressBadge(T("Analyzing Active Area …"));
                    GlobalStatus.Text = message;
                    ModuleStatus.Text = message;
                }
                else if (status.StartsWith("CROPDETECT|DONE|", StringComparison.Ordinal))
                {
                    var parts = status.Split('|');
                    int current = int.TryParse(parts.ElementAtOrDefault(2), out var c) ? c : 0;
                    int total = int.TryParse(parts.ElementAtOrDefault(3), out var t) ? t : 10;
                    RpuProgressBar.IsIndeterminate = false;
                    RpuProgressBar.Value = total > 0 ? current * 100.0 / total : 0;
                    StatusProgressText.Text = $"{RpuProgressBar.Value:0} %";
                }
                else if (status.StartsWith("CROPDETECT|COMPLETE|", StringComparison.Ordinal))
                {
                    SetAnalysisStages(3, completed: true, failedStage: rpuStageFailed ? 1 : null, rpuAbsent: _rpuStageAbsent);
                    RpuProgressBar.IsIndeterminate = false;
                    RpuProgressBar.Value = 100;
                    StatusProgressText.Text = "100 %";
                    RpuProgressText.Text = T("Analysis complete");
                    SetMediaInfoProgressBadge(T("Analysis complete"));
                    GlobalStatus.Text = string.Empty;
                    ModuleStatus.Text = string.Empty;
                }
                else if (status.StartsWith("RPU_SAMPLE|", StringComparison.Ordinal) ||
                         status.StartsWith("RPU_FULL|", StringComparison.Ordinal))
                {
                    bool fullRpu = status.StartsWith("RPU_FULL|", StringComparison.Ordinal);
                    string stage = status[(status.IndexOf('|') + 1)..];
                    if (stage == "START")
                    {
                        RpuProgressBar.IsIndeterminate = true;
                        RpuProgressBar.Value = 0;
                        StatusProgressText.Text = string.Empty;
                    }
                    if (stage == "DONE")
                    {
                        RpuProgressBar.IsIndeterminate = false;
                        RpuProgressBar.Value = 100;
                        StatusProgressText.Text = "100 %";
                    }
                    _activeAnalysisStage = 1;
                    if (stage == "START") _rpuStageAbsent = false;
                    if (stage == "ABSENT") _rpuStageAbsent = true;
                    if (stage == "FAILED") rpuStageFailed = true;
                    SetAnalysisStages(_rpuStageAbsent ? 2 : 1, failedStage: rpuStageFailed ? 1 : null, rpuAbsent: _rpuStageAbsent);
                    string message = stage switch
                    {
                        "START" => T("Analyzing RPU …"),
                        "EXTRACTED" => fullRpu
                            ? T("FFmpeg: complete RPU extracted.")
                            : T("FFmpeg: RPU sample extracted."),
                        "ANALYZING" => fullRpu
                            ? T("dovi_tool: analyzing the complete RPU …")
                            : T("dovi_tool: analyzing RPU sample …"),
                        "DONE" => T("RPU analysis complete."),
                        "ABSENT" => T("No Dolby Vision RPU detected."),
                        _ => fullRpu
                            ? T("Full RPU analysis failed.")
                            : T("RPU sample analysis failed.")
                    };
                    RpuProgressText.Text = message;
                    SetMediaInfoProgressBadge(stage is "START" or "EXTRACTED" or "ANALYZING"
                        ? T("Analyzing RPU …")
                        : message);
                    GlobalStatus.Text = message;
                    ModuleStatus.Text = message;
                }
            
    }

    private void BeginSharedAnalysisStatus()
    {
        if (_activeOperationCount > 0) return;
        _rpuStageAbsent = false;
        ClearStatusInformation();
        SetMediaInfoFooterCompleted(false);
        AnalysisDetectionStatus.Visibility = DolbyVisionProfile5Notice.Visibility = Visibility.Collapsed;
        ActiveAreaVisualPanel.Visibility = ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
        ActiveAreaTopShade.Visibility = ActiveAreaBottomShade.Visibility = Visibility.Collapsed;
        ActiveAreaLeftShade.Visibility = ActiveAreaRightShade.Visibility = Visibility.Collapsed;
        SetAnalysisStages(0);
        _activeAnalysisStage = 0;
        RpuProgressBar.Visibility = Visibility.Visible;
        RpuProgressBar.IsIndeterminate = true;
        RpuProgressBar.Value = 0;
        RpuProgressText.Text = T("Analyzing Video …");
        StatusProgressText.Text = string.Empty;
        GlobalStatus.Visibility = Visibility.Collapsed;
        ReadyBadge.Visibility = Visibility.Visible;
        SetMediaInfoProgressBadge(T("Analyzing Video …"));
    }

    private void CompleteSharedAnalysisStatus(VideoAnalysisResult? video = null)
    {
        if (_activeOperationCount > 0) return;
        SetAnalysisStages(3, completed: true, failedStage: video?.RpuInspection == RpuInspection.Failed ? 1 : null, rpuAbsent: video?.RpuInspection == RpuInspection.NotDetected);
        RpuProgressText.Text = string.Empty;
        RpuProgressText.Visibility = Visibility.Collapsed;
        RpuProgressBar.Visibility = Visibility.Collapsed;
        RpuProgressBar.IsIndeterminate = false;
        RpuProgressBar.Value = 0;
        StatusProgressText.Text = string.Empty;
        GlobalStatus.Visibility = Visibility.Collapsed;
        GlobalStatus.Text = ModuleStatus.Text = string.Empty;
        ReadyBadge.Text = string.Empty;
        ReadyBadge.Visibility = Visibility.Collapsed;
        SetMediaInfoFooterCompleted(true);
    }

    private readonly AnalysisQueue _analysisQueue = new();

    private Task RunVideoRpuAnalysisAsync(string path) =>
        _analysisQueue.Enqueue(async () =>
        {
            if (_currentModule == "MediaInfo" && string.Equals(InputPath.Text.Trim(), path, StringComparison.OrdinalIgnoreCase))
            {
                await RunVideoRpuAnalysisCoreAsync(path);
                await RunCommandLineMediaInfoAnalysesAsync(path);
            }
        });

    private async Task RunVideoRpuAnalysisCoreAsync(string path)
    {
        _sceneCutStatusPath = null;
        RefreshSceneCutStatus();
        if (_currentModule != "MediaInfo" || _activeOperationCount > 0 || string.IsNullOrWhiteSpace(path) || !BluRayIsoMounts.CanAccess(path)) return;
        using var mountAccess = await Task.Run(() => BluRayIsoMounts.Acquire(path));
        if (FileInputRules.IsJson(path) || FileInputRules.IsXml(path) || Path.GetExtension(path).Equals(".bin", StringComparison.OrdinalIgnoreCase))
        {
            await AnalyzeStandaloneMetadataAsync(path);
            return;
        }
        if (!CheckOperationSpace(Array.Empty<string>(), mountAccess.Path)) return;
        using var cancellation = _fileAnalysisCancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        _mediaInfoAnalysisInProgress = true;
        var processes = new ProcessRunner();
        // This phase already uses an indeterminate WPF marquee. Synthetic
        EventHandler<ProcessOutputEvent> doviProgressHandler = (_, output) =>
        {
            if (!Path.GetFileNameWithoutExtension(output.ExecutablePath).Equals("dovi_tool", StringComparison.OrdinalIgnoreCase) ||
                ReadToolProgress("dovi_tool", output.Text, 0, 0) is not double percent) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (token.IsCancellationRequested || !_mediaInfoAnalysisInProgress || _activeAnalysisStage != 1) return;
                RpuProgressBar.Visibility = Visibility.Visible;
                RpuProgressBar.IsIndeterminate = false;
                RpuProgressBar.Value = Math.Clamp(percent, 0, 100);
                StatusProgressText.Text = $"{percent:0} %";
                RpuProgressText.Text = T("Analyzing RPU …");
                SetMediaInfoProgressBadge(T("Analyzing RPU …"));
            }));
        };
        processes.OutputReceived += doviProgressHandler;
        try
        {
            SetOperationRunning(true);
            SetMediaInfoInputBusy(true);
            InputPath.IsEnabled = BrowseButton.IsEnabled = true;
            AnalyzeVideoButton.IsEnabled = false;
            _mediaInfoAnalysisPath = Path.GetFullPath(path);
            _currentVideoAnalysis = null;
            // Clear all previous analysis output before starting a new run.
            AnalysisResults.Clear(); UpdateDetachMediaInfoButton();
            SaveMediaInfoButton.IsEnabled = false;
            AnalysisDetectionStatus.Text = string.Empty;
            AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
            DolbyVisionProfile5Notice.Text = string.Empty;
            DolbyVisionProfile5Notice.Visibility = Visibility.Collapsed;
            ActiveAreaVisualPanel.Visibility = Visibility.Collapsed;
            SetMediaInfoFooterCompleted(false);
            ActiveAreaMismatchNotice.Text = string.Empty;
            ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
            ActiveAreaTopShade.Visibility = Visibility.Collapsed;
            ActiveAreaBottomShade.Visibility = Visibility.Collapsed;
            ActiveAreaLeftShade.Visibility = Visibility.Collapsed;
            ActiveAreaRightShade.Visibility = Visibility.Collapsed;
            AnalysisStagesPanel.Visibility = Visibility.Visible;
            _rpuStageAbsent = false;
            SetAnalysisStages(0);
            RpuProgressBar.Visibility = Visibility.Visible;
            RpuProgressBar.IsIndeterminate = true;
            RpuProgressBar.Value = 0;
            RpuProgressText.Text = T("Reading video information …");
            StatusProgressText.Text = string.Empty;
            _activeAnalysisStage = 0;
            ReadyBadge.Visibility = Visibility.Visible;
            SetMediaInfoProgressBadge(T("Reading video information …"));
            RpuEditPanelSetBusy(true); RpuProgressBar.Visibility = Visibility.Visible; RpuProgressBar.IsIndeterminate = true;
            RpuProgressText.Text = T("Analyzing Video …");
            SetMediaInfoProgressBadge(T("Analyzing Video …"));
            GlobalStatus.Visibility = Visibility.Collapsed;
            GlobalStatus.Text = T("MediaInfo running …");
            ModuleStatus.Text = T("MediaInfo analysis running …");
            var analyzer = new VideoAnalyzer(new ToolLocator(), processes, _currentModule);
            bool rpuStageFailed = false;
            var a = await _videoSession.GetAsync(analyzer, path, token, ffprobeStatus: status => Dispatcher.Invoke(() => { if (!token.IsCancellationRequested && _currentModule == "MediaInfo" && InputPath.Text.Trim() == path) ApplyAnalysisVideoStatus(status); }),
                analysisStatus: status => Dispatcher.Invoke(() => { if (!token.IsCancellationRequested && _currentModule == "MediaInfo" && InputPath.Text.Trim() == path) ApplyAnalysisStatus(status, ref rpuStageFailed); }));
            if (_currentModule != "MediaInfo" || InputPath.Text.Trim() != path) return;
            _currentVideoAnalysis = a;
            // Display the native MediaInfo text without DDVT formatting.
            _commandLineMediaInfoPending = false;
            await RefreshLocalizedMediaInfoReportAsync(path, a.NativeMediaInfoReport);
            if (token.IsCancellationRequested || _currentModule != "MediaInfo" || InputPath.Text.Trim() != path) return;
            UpdateDetachMediaInfoButton();
            RenderVideoDetection(a);
            if (a.DetectedAreaValues is not null)
                UpdateActiveAreaVisual(a);
            else
            {

                ActiveAreaVisualPanel.Visibility = Visibility.Collapsed;
                ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
            }
            SaveMediaInfoButton.IsEnabled = !string.IsNullOrWhiteSpace(AnalysisResults.Text);
            SetAnalysisStages(2, failedStage: a.RpuInspection == RpuInspection.Failed ? 1 : null, rpuAbsent: a.RpuInspection == RpuInspection.NotDetected);
            RpuProgressBar.Visibility = Visibility.Collapsed;
            RpuProgressBar.IsIndeterminate = false;
            RpuProgressBar.Value = 0;
            StatusProgressText.Text = string.Empty;
            ModuleStatus.Text = T("MediaInfo analysis completed.");
            GlobalStatus.Text = string.Empty;
            GlobalStatus.Visibility = Visibility.Collapsed;
            ReadyBadge.Text = string.Empty;
            ReadyBadge.Visibility = a.RpuInspection == RpuInspection.Failed ? Visibility.Visible : Visibility.Collapsed;
            SetMediaInfoFooterCompleted(true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (UnsupportedVideoInputException)
        {
            if (_currentModule != "MediaInfo" || InputPath.Text.Trim() != path) return;
            RpuProgressBar.IsIndeterminate = false;
            RpuProgressBar.Visibility = Visibility.Collapsed;
            StatusProgressText.Text = string.Empty;
            ReadyBadge.Visibility = Visibility.Collapsed;
            DolbyVisionProfile5Notice.Visibility = Visibility.Collapsed;
            ActiveAreaVisualPanel.Visibility = ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
            SetMediaInfoFooterCompleted(true);
            ShowUnsupportedVideoWarning();
        }
        catch (Exception)
        {
            if (_currentModule != "MediaInfo" || InputPath.Text.Trim() != path) return;
            if (_activeAnalysisStage == 0)
            {
                HandleSourceVideoAnalysisFailure(path);
                return;
            }
            string errorMessage = _activeAnalysisStage == 1 ? T("The file could not be recognized as a Dolby Vision RPU.")
                : T("The source video could not be analyzed. Check that the file is a supported video.");

            ModuleStatus.Text = errorMessage;
            GlobalStatus.Visibility = Visibility.Collapsed;
            SaveMediaInfoButton.IsEnabled = false;
            SetAnalysisStages(_activeAnalysisStage, failedStage: _activeAnalysisStage);
            RpuProgressBar.IsIndeterminate = false;
            RpuProgressBar.Visibility = Visibility.Collapsed;
            StatusProgressText.Text = string.Empty;
            RpuProgressText.Text = errorMessage;
            ShowMediaInfoFailureStatus("⚠ " + errorMessage);
            GlobalStatus.Text = T("MediaInfo analysis failed.");
            ToolMessageDialog.Show(this,
                T("The MediaInfo analysis failed.\n\nDetails:\n{0}", errorMessage),
                T("MediaInfo error"), ToolMessageKind.Error);
        }
        finally
        {
            if (_fileAnalysisCancellation == cancellation) _fileAnalysisCancellation = null;
            processes.OutputReceived -= doviProgressHandler;
            RpuEditPanelSetBusy(false);
            if (RpuProgressBar.Visibility == Visibility.Visible) RpuProgressBar.IsIndeterminate = false;
            SetOperationRunning(false);
            SetMediaInfoInputBusy(false);
            _mediaInfoAnalysisInProgress = false;
        }
    }

    private void SaveMediaInfo_Click(object sender, RoutedEventArgs e)
    {
        var sourcePath = InputPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath) || string.IsNullOrWhiteSpace(AnalysisResults.Text))
            return;

        string fileName = Path.GetFileNameWithoutExtension(sourcePath) + "_[MediaInfo].txt";
        var dialog = new SaveFileDialog
        {
            Title = T("Save MediaInfo output"),
            Filter = T("Text files (*.txt)") + "|*.txt|" + T("All files") + " (*.*)" + "|*.*",
            DefaultExt = ".txt",
            AddExtension = true,
            InitialDirectory = OutputFolderPreference.GetInitialDirectory(sourcePath),
            FileName = fileName,
            OverwritePrompt = false
        };

        if (dialog.ShowDialog(this) != true) return;
        if (ConfirmOutputFiles(new[] { dialog.FileName }, sourcePath) is null) return;
        if (!OutputFolderPreference.RememberSelectedPath(dialog.FileName, sourcePath))
            ToolMessageDialog.ShowFolderSaveWarning(this);
        var operationLog = new AnalysisDebugLog(sourcePath, "MediaInfo", "Save MediaInfo report");
        operationLog.Write("Operation started", $"Destination: {dialog.FileName}");
        try
        {
            File.WriteAllText(dialog.FileName, AnalysisResults.Text, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            operationLog.Write("Operation finished", $"Saved: {dialog.FileName}\nBytes: {new FileInfo(dialog.FileName).Length}");
            ModuleStatus.Text = T("MediaInfo saved: {0}", dialog.FileName);
            GlobalStatus.Visibility = Visibility.Collapsed;
            GlobalStatus.Text = T("MediaInfo file saved successfully.");
        }
        catch (Exception ex)
        {
            operationLog.Write("Operation failed", ex.ToString());
            ToolMessageDialog.Show(this,
                T("The MediaInfo file could not be saved.\n\nDetails:\n{0}", ex.Message),
                T("Save failed"), ToolMessageKind.Error);
        }
    }

    private async void AnalyzeActiveArea_Click(object sender, RoutedEventArgs e)
    {
        string module = _currentModule, path = InputPath.Text.Trim();
        await _analysisQueue.Enqueue(async () =>
        {
            if (_currentModule == module && InputPath.Text.Trim() == path) await AnalyzeActiveAreaCoreAsync();
        });
    }

    private async Task AnalyzeActiveAreaCoreAsync(bool rawConfirmed = false)
    {
        bool injector = _currentModule == "Injector";
        var original = injector ? _injectorVideo : _currentVideoAnalysis;
        if ((!injector && _currentModule != "MediaInfo") || _activeOperationCount > 0 || original is null) return;
        string path = InputPath.Text.Trim();
        if (BluRayIsoMounts.IsMissingIso(path))
        {
            SetInputWarning(SourceInputWarning, T("The source ISO cannot be processed because it is no longer at its original location. Select the ISO again."));
            return;
        }
        using var mountAccess = BluRayIsoMounts.Acquire(path);
        if (!File.Exists(mountAccess.Path)) return;
        if (!CheckOperationSpace(Array.Empty<string>(), mountAccess.Path)) return;
        bool rawStream = VideoAnalyzer.IsRawElementaryStreamPath(path);
        if (rawStream && !rawConfirmed)
        {
            var prompt = new RawFrameCountPrompt() { Owner = this };
            if (prompt.ShowDialog() != true) return;
        }
        using var cancellation = _fileAnalysisCancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        _mediaInfoAnalysisInProgress = true;
        _letterboxBadgeActive = true;
        bool areaCompleted = false;
        AnalysisDebugLog? operationLog = null;
        try
        {
            SetOperationRunning(true);
            if (injector) { InputPath.IsEnabled = false; BrowseButton.IsEnabled = false; }
            else SetMediaInfoInputBusy(true);
            SetMediaInfoFooterCompleted(false);
            AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
            ActiveAreaVisualPanel.Visibility = Visibility.Collapsed;
            SetAnalysisStages(injector ? 0 : 2);
            RpuProgressBar.Visibility = Visibility.Visible;
            // Cropdetect reports the completed samples for the current scan.
            // as determinate progress, keeping the count in sync at the right.
            RpuProgressBar.IsIndeterminate = false;
            RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
            RpuProgressBar.Value = 0;
            StatusProgressText.Text = rawStream ? "0 / 10" : "0 / 60";
            // Keep the progress layout identical to the automatic Video/RPU run:
            // progress details belong in the green badge, with no text above the bar.
            RpuProgressText.Visibility = Visibility.Collapsed;
            SetMediaInfoProgressBadge(T("Analyzing Active Area …"));

            operationLog = new AnalysisDebugLog(path, _currentModule, "Active Area and letterbox analysis");
            var analyzer = new VideoAnalyzer(new ToolLocator(), new ProcessRunner(operationLog), _currentModule);
            (string FrameCount, double DurationSeconds, string DurationText)? rawTiming = null;
            if (rawStream)
            {
                SetMediaInfoProgressBadge(T("Counting RAW frames and determining duration …"));
                rawTiming = await _videoSession.GetRawTimingAsync(analyzer, path, original.FrameRate, token, status: status => Dispatcher.Invoke(() =>
                {
                    if (!token.IsCancellationRequested && status == "RAW_TIMING|START")
                    {
                        RpuProgressBar.IsIndeterminate = true;
                        SetMediaInfoProgressBadge(T("Counting RAW frames and determining duration …"));
                    }
                }), debugLog: operationLog);
            }
            double durationSeconds = rawTiming?.DurationSeconds ?? original.DurationSeconds;
            var detection = await _videoSession.GetActiveAreaAsync(analyzer, path, durationSeconds,
                injector ? _injectorRpu?.ActiveArea : original.RpuActiveAreaValues, token, status: status => Dispatcher.Invoke(() =>
                {
                    if (token.IsCancellationRequested || !status.StartsWith("CROPDETECT|", StringComparison.Ordinal)) return;
                    var parts = status.Split('|');
                    int current = int.TryParse(parts.ElementAtOrDefault(2), out var c) ? c : 0;
                    int total = int.TryParse(parts.ElementAtOrDefault(3), out var t) ? t : 10;
                    if (status.StartsWith("CROPDETECT|START|", StringComparison.Ordinal))
                    {
                        string position = parts.ElementAtOrDefault(4) ?? string.Empty;
                        RpuProgressBar.IsIndeterminate = false;
                        StatusProgressText.Text = $"{RpuProgressBar.Value:0} %";
                        SetMediaInfoProgressBadge(T("Analyzing Active Area …"));
                    }
                    else if (status.StartsWith("CROPDETECT|DONE|", StringComparison.Ordinal))
                    {
                        RpuProgressBar.IsIndeterminate = false;
                        RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
                        RpuProgressBar.Value = total > 0 ? current * 100.0 / total : 0;
                        StatusProgressText.Text = $"{RpuProgressBar.Value:0} %";
                        SetMediaInfoProgressBadge(T("Analyzing Active Area …"));
                    }
                }), debugLog: operationLog,
                rawFrameCount: rawTiming is null ? null : long.Parse(rawTiming.Value.FrameCount, CultureInfo.InvariantCulture));
            if (ActiveAreaPreviewService.AlwaysRender) await ActiveAreaPreviewService.PrepareAsync(original, path, token);
            operationLog.Write("Operation finished", $"Active Area: {FormatActiveAreaValue(detection.Area)}\nRAW frame count: {rawTiming?.FrameCount ?? "not required"}\nDuration seconds: {durationSeconds}");

            var updated = original with
            {
                FrameCount = rawTiming?.FrameCount ?? original.FrameCount,
                DurationSeconds = durationSeconds,
                RawStreamDuration = rawTiming?.DurationText ?? original.RawStreamDuration,
                DetectedAreaValues = detection.Area,
                DetectedActiveArea = FormatActiveAreaValue(detection.Area),
                HasMultipleActiveAreas = detection.HasMultipleAreas,
                AllSamplesDifferFromRpu = detection.AllSamplesDifferFromRpu
            };
            areaCompleted = true;
            if (injector)
            {
                _injectorVideo = updated;
                CompleteSharedAnalysisStatus();
                DisplayInjectorAnalysis();
                if (AreaMode.SelectedIndex == 1 && !ScanArea.IsEnabled) AreaMode.SelectedIndex = 0;
                return;
            }
            _currentVideoAnalysis = updated;
            // Active Area results remain in the DDVT status and visualization.
            // The native MediaInfo report must remain unchanged.
            UpdateDetachMediaInfoButton();
            UpdateActiveAreaVisual(updated);
            UpdateMediaInfoActionAvailability();
            AnalysisDetectionStatus.Visibility = _currentModule == "Generator" ? Visibility.Collapsed : Visibility.Visible;
            UpdateDolbyVisionWarning(updated);
            SaveMediaInfoButton.IsEnabled = true;
            RpuProgressBar.Visibility = Visibility.Collapsed;
            StatusProgressText.Text = string.Empty;
            SetMediaInfoFooterCompleted(true);
            ReadyBadge.Text = string.Empty;
            ReadyBadge.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            SetOperationOutcome(false, injector ? "Injector" : "MediaInfo");
            operationLog?.Write("Operation failed", ex.ToString());
            if (injector)
            {
                SetAnalysisStages(2, failedStage: 2);
                RpuProgressBar.IsIndeterminate = false;
                RpuProgressBar.Visibility = Visibility.Collapsed;
                StatusProgressText.Text = string.Empty;
                SetErrorBadge();
            }
            else
            {
            _currentVideoAnalysis = original;
            AnalysisDetectionStatus.Visibility = _currentModule == "Generator" ? Visibility.Collapsed : Visibility.Visible;
            UpdateDolbyVisionWarning(original);
            SetErrorBadge();
            RpuProgressBar.Visibility = Visibility.Collapsed;
            StatusProgressText.Text = string.Empty;
            RpuProgressText.Visibility = Visibility.Collapsed;
            SetMediaInfoFooterCompleted(true);
            }
            ToolMessageDialog.Show(this,
                T("The Active Area analysis failed.\n\nDetails:\n{0}", ex.Message),
                T("Active Area error"), ToolMessageKind.Error);
        }
        finally
        {
            _letterboxBadgeActive = false;
            if (_fileAnalysisCancellation == cancellation) _fileAnalysisCancellation = null;
            SetOperationRunning(false);
            if (injector) LockInjector(false); else SetMediaInfoInputBusy(false);
            _mediaInfoAnalysisInProgress = false;
            if (areaCompleted && _activeOperationCount == 0 &&
                _currentModule == (injector ? "Injector" : "MediaInfo") &&
                string.Equals(InputPath.Text.Trim(), path, StringComparison.OrdinalIgnoreCase))
            {
                RestoreFinalizedAnalysisFooter();
                ReadyBadge.Visibility = Visibility.Collapsed;
            }
        }
    }

    private static void AppendActiveAreaResultBlock(List<string> rows, VideoAnalysisResult a, ActiveArea area)
    {
        const int labelWidth = MediaInfoLabelWidth;
        string Field(string label, string value) => $"{label.PadRight(labelWidth)} : {value}";
        rows.Add("");
        rows.Add(T("Active Area"));
        if (a.HasDolbyVision) rows.Add(Field(T("RPU Active Area"), a.RpuActiveArea));
        rows.Add(Field(T("Active Area"), FormatActiveAreaValue(area)));
    }

    private void UpdateDolbyVisionWarning(VideoAnalysisResult analysis)
    {
        bool profile5 = analysis.DolbyVisionProfile.Contains("Profile 5", StringComparison.OrdinalIgnoreCase);
        SetDolbyVisionNoticeStyle(profile5 && !analysis.IsEnhancementLayer);
        string message = analysis.IsEnhancementLayer
            ? T("⚠ This Dolby Vision enhancement layer cannot be played on its own. It must be muxed with an HDR10 base layer for playback.")
            : T("! Dolby Vision Profile 5 has no HDR10 fallback. Dolby Vision support is required for correct HDR playback.");
        if (FolderInputMode) { DolbyVisionProfile5Notice.Visibility = Visibility.Collapsed; return; }
        DolbyVisionProfile5Notice.Text = message;
        DolbyVisionProfile5Notice.Visibility = profile5 || analysis.IsEnhancementLayer
            ? Visibility.Visible : Visibility.Collapsed;
        if (DolbyVisionProfile5Notice.Visibility == Visibility.Visible)
            RemoveDuplicateStatusWarning(DolbyVisionProfile5Notice.Text);
        UpdateMkvToMp4SourceFrame();
    }

    private void SetDolbyVisionNoticeStyle(bool info)
    {
        DolbyVisionNoticeFrame.Style = (Style)FindResource(info ? "DdvtInputInfoBadge" : "DdvtInputWarningBadge");
        DolbyVisionProfile5Notice.Style = (Style)FindResource(info ? "DdvtSourceInfoText" : "DdvtSourceWarningsText");
        DolbyVisionProfile5Notice.Tag = info ? "Info" : null;
        if (DolbyVisionNoticeFrame.Parent is StackPanel host)
        {
            host.Children.Remove(DolbyVisionNoticeFrame);
            UIElement anchor = info ? MkvNoFilesInfoBadge : (UIElement)ActiveAreaMismatchNotice.Parent;
            int index = host.Children.IndexOf(anchor);
            host.Children.Insert(index >= 0 ? index : host.Children.Count, DolbyVisionNoticeFrame);
        }
    }

    private void InsertRawTimingFields(List<string> rows, VideoAnalysisResult analysis)
    {
        const int labelWidth = MediaInfoLabelWidth;
        string Field(string label, string value) => $"{label.PadRight(labelWidth)} : {value}";
        string frameLabel = T("Frame rate").PadRight(labelWidth) + " :";
        int frameRateIndex = rows.FindIndex(row => row.StartsWith(frameLabel, StringComparison.OrdinalIgnoreCase));
        if (frameRateIndex < 0) return;

        string framesLabel = T("Frames").PadRight(labelWidth) + " :";
        string durationLabel = T("Duration").PadRight(labelWidth) + " :";
        rows.RemoveAll(row => row.StartsWith(framesLabel, StringComparison.OrdinalIgnoreCase) ||
                              row.StartsWith(durationLabel, StringComparison.OrdinalIgnoreCase));
        frameRateIndex = rows.FindIndex(row => row.StartsWith(frameLabel, StringComparison.OrdinalIgnoreCase));
        if (frameRateIndex < 0) return;
        rows.Insert(frameRateIndex + 1, Field(T("Frames"), analysis.FrameCount));
        rows.Insert(frameRateIndex + 2, Field(T("Duration"), analysis.RawStreamDuration));
    }

    private static void RemoveActiveAreaResultBlock(List<string> rows)
    {
        int index = rows.FindIndex(row => row.Trim().Equals(T("Active Area"), StringComparison.OrdinalIgnoreCase));
        if (index >= 0) rows.RemoveRange(index, rows.Count - index);
    }

    private static string FormatActiveAreaValue(ActiveArea area) => T("Top: {0} px, Bottom: {1} px, Left: {2} px, Right: {3} px", area.Top, area.Bottom, area.Left, area.Right);

    private bool CanShowLetterbox => _activeOperationCount == 0 && _operationCancellation is null && _activeSceneCutDisplays.Count == 0;

    private void UpdateActiveAreaVisual(VideoAnalysisResult a, bool refreshManualFields = true)
    {
        if (_activeOperationCount > 0) return;
        if (a.DetectedAreaValues is not { } area) return;
        if (_currentModule == "Hybrid")
        {
            var reference = HybridRpuReference();
            a = a with { RpuActiveAreaValues = reference,
                AllSamplesDifferFromRpu = reference is not null && !reference.Matches(area) };
        }
        bool matches = a.RpuActiveAreaValues is null || a.RpuActiveAreaValues.Matches(area);
        var brush = DdvtPalette.Get(matches ? "SuccessText" : "WarningText");
        var rpu = GetEditedL5Area() ?? a.RpuActiveAreaValues;
        SetProportionalActiveArea(a.Resolution, area);
        RestoreActiveAreaPreview(InputPath.Text.Trim());

        ActiveAreaVisualBorder.BorderBrush = StatusFooterBorder.BorderBrush;
        ActiveAreaVisualBorder.Background = System.Windows.Media.Brushes.Black;
        ActiveAreaTopShade.Background = ActiveAreaBottomShade.Background = ActiveAreaLeftShade.Background = ActiveAreaRightShade.Background = DdvtPalette.Get("LetterboxMatte");
        bool usingDetectedBorders =
            (_currentModule == "Injector" && InjectorUseArea?.IsChecked == true && InjectorAreaMode?.SelectedIndex == 0) ||
            (_currentModule == "Hybrid" && HybridAreaEnabled?.IsChecked == true && HybridAreaMode?.SelectedIndex == 0) ||
            (_currentModule == "Generator" && GenArea?.IsChecked == true && GenAreaMode?.SelectedIndex == 0);
        bool automaticMediaInfoTarget = _currentModule == "MediaInfo" &&
            DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders &&
            !a.HasMultipleActiveAreas && GetEditedL5Area() is null;
        usingDetectedBorders |= automaticMediaInfoTarget;
        if (usingDetectedBorders) rpu = area;
        RpuAreaOverlayVisual.SetAreas(a.Resolution, area, rpu);
        bool imaxZero = IsImaxZeroTarget(a);
        SetAreaPixelLabels(imaxZero ? ActiveArea.Zero : area, imaxZero ? ActiveArea.Zero : usingDetectedBorders ? area : rpu);
        bool mismatch = !imaxZero && !usingDetectedBorders && rpu is not null && !area.Matches(rpu);
        bool imax = !imaxZero && !usingDetectedBorders && !mismatch && a.HasMultipleActiveAreas;
        ActiveAreaMismatchNotice.Text = mismatch
            ? T("⚠ RPU Active Area does not match the video Active Area.")
            : imax ? T("⚠ IMAX-style symmetrical picture borders detected.") : string.Empty;
        ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
        ActiveAreaMismatchNotice.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "WarningText");
        string? areaStatus = mismatch || imax ? ActiveAreaMismatchNotice.Text : null;
        bool automaticZero = DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders &&
            area.Matches(ActiveArea.Zero) &&
            ((_currentModule == "Injector" && InjectorUseArea?.IsChecked == true && InjectorAreaMode?.SelectedIndex == 2) ||
             (_currentModule == "Hybrid" && HybridAreaEnabled?.IsChecked == true && HybridAreaMode?.SelectedIndex == 2)) &&
            GetEditedL5Area() is null;
        bool bordersAdjusted = (usingDetectedBorders || automaticZero) && !a.HasMultipleActiveAreas &&
            a.RpuActiveAreaValues is not null && !area.Matches(a.RpuActiveAreaValues);
        if (bordersAdjusted)
            areaStatus = T("⚠ Borders were adjusted to the detected video Active Area because the RPU values differ.");
        if (!imaxZero && _currentModule == "Injector" && a.HasMultipleActiveAreas && !UsesDetectedActiveArea())
            areaStatus = "⚠ " + T("Video borders vary. Automatic transfer is disabled.");
        SetActiveAreaStatusBadge(areaStatus, bordersAdjusted || mismatch, area, a.RpuActiveAreaValues);
        UpdateMkvToMp4SourceFrame();
        ActiveAreaTopShade.Visibility = area.Top > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActiveAreaBottomShade.Visibility = area.Bottom > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActiveAreaLeftShade.Visibility = area.Left > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActiveAreaRightShade.Visibility = area.Right > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_showingRenderedAreaPreview) HideMeasuredPreviewShades();
        ActiveAreaVisualPanel.Visibility = CanShowLetterbox ? Visibility.Visible : Visibility.Collapsed;
        CompletedLetterboxPanel.Visibility = CanShowLetterbox ? Visibility.Visible : Visibility.Collapsed;
        if (refreshManualFields && _currentModule is "Injector" or "Hybrid") RefreshManualAreaStyle();
    }

    private void SetActiveAreaStatusBadge(string? message, bool yellow = false, ActiveArea? measured = null, ActiveArea? reference = null)
    {
        if (ActiveAreaStatusBadge is null) return;
        string display = message ?? string.Empty;
        if (yellow && display.StartsWith("⚠ ", StringComparison.Ordinal))
            display = "! " + display.Substring(2);
        ActiveAreaStatusBadgeText.Text = display;
        ActiveAreaStatusBadge.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
        ActiveAreaStatusBadge.ToolTip = CreateActiveAreaStatusToolTip(display, measured, reference);
        ActiveAreaStatusBadge.Cursor = DdvtInfoCursor.Info;
        ActiveAreaStatusBadgeText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,
            yellow ? "HybridSkippedText" : "WarningText");

    }

    private object? CreateActiveAreaStatusToolTip(string message, ActiveArea? measured, ActiveArea? reference)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;
        var video = L5CurrentVideo();
        measured ??= video?.DetectedAreaValues;
        reference ??= _currentModule == "Hybrid" ? HybridRpuReference() : video?.RpuActiveAreaValues;
        if (measured is null || reference is null) return message;

        var rows = new System.Windows.Controls.StackPanel { Margin = new Thickness(4) };
        void AddRow(string title, ActiveArea values, bool compare)
        {
            var row = new System.Windows.Controls.StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                Margin = new Thickness(0, 3, 0, 3)
            };
            var heading = new System.Windows.Controls.TextBlock
            {
                Text = title + "  ", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
            };
            heading.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextMain");
            row.Children.Add(heading);
            void AddValue(string format, int value, int expected)
            {
                var label = new System.Windows.Controls.TextBlock
                {
                    Text = T(format, value), FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
                };
                label.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,
                    compare && value != expected ? "WarningText" : "SuccessText");
                row.Children.Add(label);
            }
            AddValue("Top: {0} px", values.Top, measured.Top);
            AddValue("Bottom: {0} px", values.Bottom, measured.Bottom);
            AddValue("Left: {0} px", values.Left, measured.Left);
            AddValue("Right: {0} px", values.Right, measured.Right);
            rows.Children.Add(row);
        }
        AddRow(T("Video Active Area"), measured, false);
        AddRow(T("RPU Active Area"), reference, true);
        return new System.Windows.Controls.ToolTip { Content = rows };
    }

    private void SetMediaInfoInputBusy(bool busy)
    {
        InputPath.IsEnabled = !busy;
        BrowseButton.IsEnabled = !busy;
        ClearButton.IsEnabled = !busy;
        AnalyzeVideoButton.IsEnabled = !busy && _currentVideoAnalysis is not null;
        UpdateMediaInfoActionAvailability(busy);
    }

    private void UpdateMediaInfoActionAvailability(bool busy = false)
    {
        bool fileReady = !busy && _activeOperationCount == 0 && BluRayIsoMounts.CanAccess(InputPath.Text.Trim());
        var analysis = _currentVideoAnalysis;
        SceneCutsButton.IsEnabled = fileReady && !BluRayPlaylists.IsBluRayInput(InputPath.Text.Trim()) &&
            (analysis?.HasDolbyVision == true || analysis?.HasHdr10Plus == true) &&
            string.Equals(_mediaInfoAnalysisPath, InputPath.Text.Trim(), StringComparison.OrdinalIgnoreCase);
        bool isDv = analysis is not null &&
            (!string.IsNullOrWhiteSpace(analysis.DolbyVisionProfile) && !analysis.DolbyVisionProfile.Equals("N/A", StringComparison.OrdinalIgnoreCase));
        bool hasHdr10Plus = analysis is not null && analysis.HdrFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase);
        bool hasHdr10 = analysis is not null &&
            analysis.HasHdr10Base && !hasHdr10Plus;

        bool onlyHdr10 = hasHdr10 && !isDv;
        bool onlyHdr10Plus = hasHdr10Plus && !isDv && !hasHdr10;
        bool hdr10WithDolbyVision = hasHdr10 && isDv;
        bool hdr10PlusWithDolbyVision = hasHdr10Plus && isDv;
        bool supportedCombination = onlyHdr10 || onlyHdr10Plus || hdr10WithDolbyVision || hdr10PlusWithDolbyVision;

        // All plot actions remain disabled for formats outside the four supported
        // HDR10 / HDR10+ and Dolby Vision combinations requested for this module.
        BitratePlotButton.IsEnabled = fileReady && supportedCombination;
        DvPlotButton.IsEnabled = fileReady && (hdr10WithDolbyVision || hdr10PlusWithDolbyVision);
        HdrPlotButton.IsEnabled = fileReady && supportedCombination && analysis?.IsRawElementaryStream == false;
        Hdr10PlusPlotButton.IsEnabled = fileReady && (onlyHdr10Plus || hdr10PlusWithDolbyVision);
        SceneCutsTextButton.IsEnabled = fileReady && (isDv || analysis?.HasHdr10Plus == true) && !BluRayPlaylists.IsBluRayInput(InputPath.Text.Trim());
    }

    private async void BitratePlot_Click(object sender, RoutedEventArgs e)
    {
        string? output = ShowPlotSaveDialog("_[Video Bitrate Plot].png");
        if (output is null) return;
        await RunMediaInfoActionAsync(T("Creating video bitrate plot …"), output,
            (operations, file, destination, token) => operations.CreateBitratePlotAsync(file, destination, token));
    }

    private async void DvPlot_Click(object sender, RoutedEventArgs e)
    {
        string? output = ShowPlotSaveDialog("_[DV L1 Plot].png");
        if (output is null) return;
        await RunMediaInfoActionsAsync(T("Creating Dolby Vision plot …"), output,
            (operations, file, destination, token) => operations.CreateDolbyVisionPlotAsync(file, destination, token));
    }

    private async void SceneCutsText_Click(object sender, RoutedEventArgs e)
    {
        string input = InputPath.Text.Trim();
        if (!File.Exists(input)) return;
        string? output = ShowOutputSaveDialog("_[RPU Scene Cuts].txt", T("Save RPU scene cuts text file as"),
            T("Text files (*.txt)") + "|*.txt|" + T("All files") + " (*.*)" + "|*.*", ".txt");
        if (output is null) return;
        await RunMediaInfoActionAsync(T("Exporting scene cuts …"), output,
            (operations, file, destination, token) => operations.CreateSceneCutsTextAsync(file, destination, token));
    }
    private async void HdrPlot_Click(object sender, RoutedEventArgs e)
    {

        string? output = ShowPlotSaveDialog("_[HDR Plot].png");
        if (output is null) return;
        await RunMediaInfoActionAsync(T("Creating HDR plot …"), output,
            (operations, file, destination, token) => operations.CreateHdrPlotAsync(file, destination, token, _currentVideoAnalysis));
    }

    private async void Hdr10PlusPlot_Click(object sender, RoutedEventArgs e)
    {
        string? output = ShowPlotSaveDialog("_[HDR10+ Plot].png");
        if (output is null) return;
        await RunMediaInfoActionAsync(T("Creating HDR10+ plot …"), output,
            (operations, file, destination, token) => operations.CreateHdr10PlusPlotAsync(file, destination, token, _currentVideoAnalysis));
    }

    private string? ShowPlotSaveDialog(string suffix) =>
        ShowOutputSaveDialog(suffix, T("Save plot as"),
            T("PNG image (*.png)") + "|*.png|" + T("All files") + " (*.*)" + "|*.*", ".png");

    private string? ShowOutputSaveDialog(string suffix, string title, string filter, string extension, Action<bool>? onApproval = null)
    {
        string input = InputPath.Text.Trim();
        if (!File.Exists(input)) return null;
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = filter,
            DefaultExt = extension,
            AddExtension = true,
            InitialDirectory = OutputFolderPreference.GetInitialDirectory(input),
            FileName = Path.GetFileNameWithoutExtension(input) + suffix,
            OverwritePrompt = false,
            CheckPathExists = true
        };
        if (dialog.ShowDialog(this) != true) return null;
        var plotOutputs = new List<string> { dialog.FileName };
        var approvedPaths = ConfirmOutputFiles(plotOutputs, input);
        if (approvedPaths is null) return null;
        onApproval?.Invoke(approvedPaths.Contains(dialog.FileName));
        if (!OutputFolderPreference.RememberSelectedPath(dialog.FileName, input))
            ToolMessageDialog.ShowFolderSaveWarning(this);
        return dialog.FileName;
    }

    private Task RunMediaInfoActionAsync(string progressMessage, string outputPath,
        Func<MediaInfoOperations, string, string, CancellationToken, Task<string>> action) =>
        RunMediaInfoActionsAsync(progressMessage, outputPath,
            async (operations, file, destination, token) => new[] { await action(operations, file, destination, token) });

    private async Task RunMediaInfoActionsAsync(string progressMessage, string outputPath,
        Func<MediaInfoOperations, string, string, CancellationToken, Task<IReadOnlyList<string>>> action)
    {
        string input = InputPath.Text.Trim();
        if (_activeOperationCount > 0 || !File.Exists(input)) return;
        if (!CheckOperationSpace(new[] { outputPath }, input)) return;
        using var operation = BeginCancelableOperation();
        bool isBitratePlot = progressMessage == T("Creating video bitrate plot …");
        _mediaInfoOperationBadgeText = GetMediaInfoOperationBadge(progressMessage);
        var previousFooter = CaptureMediaInfoFooter();
        AnalysisDebugLog? operationLog = null;
        _mediaInfoOperationInProgress = true;
        SetOperationRunning(true);
        SetMediaInfoInputBusy(true);
        ReadyBadge.Visibility = Visibility.Visible;
        ReadyBadge.Text = "● " + _mediaInfoOperationBadgeText;
        ReadyBadge.ToolTip = null;
        if (_currentModule == "MediaInfo")
        {
            AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
            DolbyVisionProfile5Notice.Visibility = Visibility.Collapsed;
            ActiveAreaVisualPanel.Visibility = Visibility.Collapsed;
            ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
            SetMediaInfoFooterCompleted(false);
            AnalysisStagesPanel.Visibility = Visibility.Collapsed;
            CompletedLetterboxPanel.Visibility = Visibility.Collapsed;
            RpuProgressBar.Visibility = Visibility.Visible;
            StatusProgressPanel.Visibility = Visibility.Visible;
            RpuProgressBar.IsIndeterminate = true;
            RpuProgressText.Visibility = Visibility.Collapsed;
            SetMediaInfoProgressBadge(_mediaInfoOperationBadgeText);
            StatusProgressText.Text = string.Empty;
        }
        try
        {
            operationLog = new AnalysisDebugLog(input, "MediaInfo", progressMessage);
            operationLog.Write("Operation started", $"{progressMessage}\nOutput: {outputPath}");
            var processes = new ProcessRunner(operationLog);
            if (!isBitratePlot) TrackToolProgress(processes, _currentVideoAnalysis, operation.Token);
            else TrackProcessStages(processes, operation.Token);
            var operations = new MediaInfoOperations(new ToolLocator(), processes, ffmpegOutput: message =>
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_currentModule == "MediaInfo" && _mediaInfoOperationInProgress)
                    {
                        if (isBitratePlot && message.StartsWith("Progress:", StringComparison.OrdinalIgnoreCase))
                            UpdateRpuProgress(message);
                        // Keep the operation name in the badge. FFmpeg and dovi_tool
                        // report progress for individual subprocesses, not for the
                        // complete plot operation.
                        if (isBitratePlot) SetMediaInfoProgressBadge(_mediaInfoOperationBadgeText ?? progressMessage);
                    }
                })));
            var outputs = await action(operations, input, outputPath, operation.Token);
            string pathList = string.Join(Environment.NewLine, outputs);
            operationLog.Write("Operation finished", pathList);
            SetOperationOutcome(true, operation.Module);
            previousFooter = previousFooter with { ReadyBadgeToolTip = pathList };
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) { ModuleStatus.Text = T("Cancelled"); }
        catch (MadVrBugReportException ex)
        {
            operationLog?.Write("Operation failed", ex.Message);
            ToolMessageDialog.Show(this, ex.Message, T("Error"), ToolMessageKind.Error);
        }
        catch (Exception ex)
        {
            SetOperationOutcome(false, operation.Module);
            operationLog?.Write("Operation failed", ex.ToString());
            ToolMessageDialog.Show(this,
                T("The MediaInfo action failed.\n\nDetails:\n{0}", ex.Message),
                T("MediaInfo action failed"), ToolMessageKind.Error);
        }
        finally
        {
            _mediaInfoOperationInProgress = false;
            _mediaInfoOperationBadgeText = null;
            SetOperationRunning(false);
            if (_currentModule == "MediaInfo")
            {
                RpuProgressBar.IsIndeterminate = false;
                RpuProgressBar.Visibility = Visibility.Collapsed;
                SetMediaInfoInputBusy(false);
                if (_finishedStatusModule == _currentModule) ApplyFinishedStatusBadge(); else RestoreMediaInfoFooter(previousFooter);
            }
            else _mediaInfoFooterRestorePending = previousFooter;
        }
    }




    private void UpdateRpuProgressFill()
    {
        if (RpuProgressBar.Template?.FindName("ProgressFill", RpuProgressBar) is not Border fill) return;
        double range = RpuProgressBar.Maximum - RpuProgressBar.Minimum;
        double fraction = range > 0
            ? Math.Clamp((RpuProgressBar.Value - RpuProgressBar.Minimum) / range, 0, 1)
            : 0;
        double availableWidth = Math.Max(0, RpuProgressBar.ActualWidth -
            RpuProgressBar.BorderThickness.Left - RpuProgressBar.BorderThickness.Right);
        fill.Width = availableWidth * fraction;
    }

    private static void AddVideoTrackHeaderFields(List<string> rows, MediaTrackInfo track, int index, VideoAnalysisResult analysis, Func<string, object?, string> field, Action? afterFormat)
    {
        var values = track.Fields;
        string Get(string key) => values.GetValueOrDefault(key, string.Empty);
        string width = NormalizePixelDimension(Get("Width"));
        string height = NormalizePixelDimension(Get("Height"));
        string resolution = !string.IsNullOrWhiteSpace(width) && !string.IsNullOrWhiteSpace(height)
            ? width + " × " + height
            : "N/A";
        string format = track.DetectedFormat;
        if (string.IsNullOrWhiteSpace(format) || format == "N/A") format = analysis.DetectedFormat;
        if (format.Equals("Dolby Vision", StringComparison.OrdinalIgnoreCase) && analysis.StreamLayout?.IsDualLayer == true && index < analysis.StreamLayout.AllVideoStreams.Count && analysis.StreamLayout.AllVideoStreams[index].Index == analysis.StreamLayout.BaseLayerIndex)
            format = "N/A";
        string bitDepth = Get("BitDepth_String");
        bitDepth = bitDepth.Replace(" bits", "Bit", StringComparison.OrdinalIgnoreCase).Replace(" bit", "Bit", StringComparison.OrdinalIgnoreCase);
        string chroma = Get("ChromaSubsampling");
        if (string.IsNullOrWhiteSpace(chroma))
            chroma = System.Text.RegularExpressions.Regex.Replace(Get("ChromaSubsampling_String"), @"\s*\(.*?\)", string.Empty).Trim();
        string codec = string.Join("-", new[] { Get("Format"), bitDepth, Get("ColorSpace"), chroma }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
        if (string.IsNullOrWhiteSpace(format) || format == VideoAnalyzer.UnrecognizedFormat)
            format = VideoAnalyzer.GetVideoCodecName(codec);
        if (afterFormat is not null && analysis.HasDolbyVision &&
            !format.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase))
            format = format == "N/A"
                ? "Dolby Vision" : format + " & Dolby Vision";
        if (!analysis.IsRawElementaryStream) rows.Add(field(T("ID"), Get("ID")));
        rows.Add(field(T("Video format"), format));
        afterFormat?.Invoke();
        rows.Add(field(T("Resolution"), resolution));
        rows.Add(field(T("Codec"), string.IsNullOrWhiteSpace(codec) ? "N/A" : codec));
        rows.Add(field(T("Frame rate"), Get("FrameRate_String")));
        rows.Add(field(T("Frames"), string.IsNullOrWhiteSpace(Get("FrameCount")) ? "N/A" : Get("FrameCount")));
    }

    private static string NormalizePixelDimension(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var digits = new string(value.Where(char.IsDigit).ToArray());
        return digits.Length > 0 ? digits : value.Trim();
    }

    private static void AddVideoTrackFields(List<string> rows, MediaTrackInfo track, Func<string, object?, string> field)
    {
        string[] order =
        {
            "Duration_String2", "StreamSize_String", "BitRate_Mode/String", "BitRate_String",
            "BitRate_Maximum_String", "BitsPixel_Frame", "DisplayAspectRatio_String",
            "FrameRate_Mode_String", "FrameRate_String", "ColorSpace", "ChromaSubsampling_String",
            "ColorRange", "BitDepth_String", "ScanType_String", "MaxCLL_String", "MaxFALL_String",
            "MasteringDisplay_ColorPrimaries", "MasteringDisplay_Luminance",
            "colour_primaries", "transfer_characteristics", "matrix_coefficients",
            "Default/String", "Forced/String"
        };
        string Label(string key) => key switch
        {
            "Duration_String2" => T("Duration"),
            "StreamSize_String" => T("Stream size"),
            "BitRate_Mode/String" => T("Bit rate mode"),
            "BitRate_String" => T("Bit rate"),
            "BitRate_Maximum_String" => T("Maximum bit rate"),
            "BitsPixel_Frame" => "Bits/(Pixel*Frame)",
            "DisplayAspectRatio_String" => T("Display aspect ratio"),
            "FrameRate_Mode_String" => T("Frame rate mode"),
            "FrameRate_String" => T("Frame rate"),
            "ColorSpace" => T("Color space"),
            "ChromaSubsampling_String" => T("Chroma subsampling"),
            "ColorRange" => T("Color range"),
            "BitDepth_String" => T("Bit depth"),
            "ScanType_String" => T("Scan type"),
            "MaxCLL_String" => T("MaxCLL"),
            "MaxFALL_String" => T("MaxFALL"),
            "MasteringDisplay_ColorPrimaries" => T("Mastering display primaries"),
            "MasteringDisplay_Luminance" => T("Mastering display luminance"),
            "colour_primaries" => T("Color primaries"),
            "transfer_characteristics" => T("Transfer characteristics"),
            "matrix_coefficients" => T("Matrix coefficients"),
            "Default/String" => T("Default"),
            "Forced/String" => T("Forced"),
            "Title" => T("Title"),
            _ => key
        };
        foreach (string key in order)
        {
            if (!track.Fields.TryGetValue(key, out string? raw) || string.IsNullOrWhiteSpace(raw)) continue;
            string value = raw.Trim();
            if (value.Equals("N/A", StringComparison.OrdinalIgnoreCase) || value.Equals("null", StringComparison.OrdinalIgnoreCase)) continue;
            if (LanguageCatalog.Current.Code != "en")
            {
                value = System.Text.RegularExpressions.Regex.Replace(value, @"\bYes\b", _ => T("Yes"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                value = System.Text.RegularExpressions.Regex.Replace(value, @"\bNo\b", _ => T("No"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (key == "FrameRate_Mode_String" && value.Equals("Constant", StringComparison.OrdinalIgnoreCase)) value = T("Constant");
                if (key == "ScanType_String" && value.Equals("Progressive", StringComparison.OrdinalIgnoreCase)) value = T("Progressive");
                if (key == "ColorRange" && value.Equals("Limited", StringComparison.OrdinalIgnoreCase)) value = T("Limited");
            }
            rows.Add(field(Label(key), value));
        }
    }

    private static void AddTrackFields(List<string> rows, MediaTrackInfo track, Func<string, object?, string> field)
    {
        bool subtitle = track.Fields.ContainsKey("ElementCount") ||
            (track.Fields.TryGetValue("CodecID", out var codecId) && codecId.StartsWith("S_", StringComparison.OrdinalIgnoreCase));
        string[] order = subtitle
            ? new[] { "ID", "Format", "Duration_String2", "StreamSize_String", "BitRate_String", "ElementCount", "CodecID", "Title", "Language/String", "Default/String", "Forced/String", "ServiceKind_String" }
            : new[] { "ID", "Format", "Format/Info", "Duration_String2", "StreamSize_String", "BitRate_Mode/String", "BitRate_String", "BitRate_Maximum_String", "FrameRate_String", "BitDepth_String", "CodecID", "Title", "Language/String", "Channels_String", "ChannelLayout", "SamplingRate_String", "Compression_Mode/String", "Default/String", "Forced/String", "ServiceKind_String" };

        string Label(string key) => key switch
        {
            "Format/Info" => T("Format info"),
            "CodecID" => T("Codec ID"),
            "Duration_String2" => T("Duration"),
            "StreamSize_String" => T("Stream size"),
            "BitRate_Mode/String" => T("Bit rate mode"),
            "BitRate_String" => T("Bit rate"),
            "BitRate_Maximum_String" => T("Maximum bit rate"),
            "FrameRate_String" => T("Frame rate"),
            "BitDepth_String" => T("Bit depth"),
            "Channels_String" => T("Channels"),
            "ChannelLayout" => T("Channel layout"),
            "SamplingRate_String" => T("Sampling rate"),
            "Compression_Mode/String" => T("Compression mode"),
            "ElementCount" => T("Element count"),
            "Default/String" => T("Default"),
            "Forced/String" => T("Forced"),
            "ServiceKind_String" => T("Service kind"),
            "Language/String" => T("Language"),
            "Title" => T("Title"),
            _ => key
        };

        foreach (string key in order)
        {
            if (!track.Fields.TryGetValue(key, out string? raw) || string.IsNullOrWhiteSpace(raw)) continue;
            string value = raw.Trim();
            if (value.Equals("N/A", StringComparison.OrdinalIgnoreCase) || value.Equals("null", StringComparison.OrdinalIgnoreCase)) continue;
            if (LanguageCatalog.Current.Code != "en")
            {
                if (key == "ServiceKind_String")
                    value = System.Text.RegularExpressions.Regex.Replace(value, @"\bHearing Impaired\b", _ => T("Hearing Impaired"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                value = System.Text.RegularExpressions.Regex.Replace(value, @"\bYes\b", _ => T("Yes"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                value = System.Text.RegularExpressions.Regex.Replace(value, @"\bNo\b", _ => T("No"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (key == "BitRate_Mode/String" && value.Equals("Constant", StringComparison.OrdinalIgnoreCase)) value = T("Constant");
            }
            rows.Add(field(Label(key), value));
        }
    }

    private async void InjectorStart_Click(object sender, RoutedEventArgs e)
    {
        if (!CanInject()) return;
        string input = InputPath.Text.Trim(), dv = InjectorRpuPath.Text.Trim(), hdr = InjectorHdr10PlusPath.Text.Trim();
        if (input.Length == 0 || !File.Exists(input)) { SetInputWarning(SourceInputWarning, T("Please select a supported input ({0}).", "MKV / MP4")); return; }
        if (dv.Length == 0 && hdr.Length == 0 && (InjectorCustomEnabled.IsChecked != true || string.IsNullOrWhiteSpace(_injectorCustomJsonPath)) && (!CanUseInjectorL6 || InjectorL6Enabled.IsChecked != true || InjectorL6Mode.SelectedIndex == 0)) { SetInputWarning(InjectorRpuWarning, T("Select at least one Dolby Vision input or HDR10+ JSON file.")); return; }
        if (InjectorCustomEnabled.IsChecked == true && (!FileInputRules.IsJson(_injectorCustomJsonPath) || !File.Exists(_injectorCustomJsonPath.Trim())))
        {
            SetInputWarning(InjectorCustomWarning, T("Please select a supported input ({0}).", "JSON · RPU edits"));
            return;
        }
        bool succeeded = false; bool started = false; AnalysisDebugLog? log = null;
        try
        {
            using var operation = BeginCancelableOperation();
            var token = operation.Token;
            var tools = new ToolLocator();
            if (!await EnsureInjectorAnalysisAsync() || _injectorVideo is null || (InjectorUseArea.IsChecked == true && InjectorAreaMode.SelectedIndex == 0 && _injectorVideo.DetectedAreaValues is null))
                throw new InvalidOperationException(T("Source Active Area analysis is not available."));
            var dvExt = Path.GetExtension(dv).ToLowerInvariant();
            string? rpu = dvExt == ".bin" ? dv : null;
            string? xml = dvExt == ".xml" ? dv : null;
            string? el = dvExt is ".hevc" or ".h265" ? dv : null;
            if (hdr.Length > 0)
            {
                if (!File.Exists(hdr) || !hdr.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(T("Select an existing HDR10+ JSON file."));
                await AnalyzeHdr10PlusJsonAsync(hdr, tools, new ProcessRunner(), token);
            }
            ActiveArea? area = (dv.Length == 0 && !(CanGenerateInjectorDv && InjectorGenerateDv.IsChecked == true)) || ((dvExt is ".hevc" or ".h265") && InstallFullEl.IsChecked == true && _injectorIsP7El)
                ? null : GetInjectorArea(_injectorVideo.DetectedAreaValues);
            int delay = 0;
            if (UseDelay.IsChecked == true)
                int.TryParse(InjectorDelay.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out delay);
            string output = RpuOutputPath.Text.Trim(); if (output.Length == 0) throw new InvalidOperationException(T("Please specify an output path."));
            var approved = ConfirmOutputFiles(new[] { output }, input, dv, hdr, InjectorCustomEnabled.IsChecked == true ? _injectorCustomJsonPath.Trim() : null);
            if (approved is null) return;
            log = new AnalysisDebugLog(input, "Injector", "Video metadata injection");
            SetOperationRunning(true); started = true; LockInjector(true);
            ConfigureWorkflowFooter(T("INJECTION"));
            WorkflowStatus(1, T("Injector running …"), true);
            var request = new InjectorRequest(input, output, rpu, hdr.Length == 0 ? null : hdr, area, delay, el, xml, CanRemoveInjectorHdr10Plus && RemoveHdr10Plus.IsChecked == true, _injectorDvProfile, _injectorIsP7El && InstallFullEl.IsChecked == true, (ElInjectionMethod)Math.Max(0, ElInjectionMode.SelectedIndex),
                TargetFps: InjectorChangeFps.IsChecked != true ? null : InjectorFps.SelectedIndex switch { 1 => "24000/1001", 2 => "24", 3 => "25", _ => null },
                L6Mode: CanUseInjectorL6 && InjectorL6Enabled.IsChecked == true ? InjectorL6Mode.SelectedIndex : 0, FixSceneCuts: InjectorSceneFix.IsChecked == true,
                CustomJson: InjectorCustomEnabled.IsChecked != true || string.IsNullOrWhiteSpace(_injectorCustomJsonPath) ? null : _injectorCustomJsonPath.Trim(), CustomLast: InjectorCustomOrder.SelectedIndex == 1,
                MuxContainer: InjectorMux.IsChecked == true,
                HdrToDvConfig: CanGenerateInjectorDv && InjectorGenerateDv.IsChecked == true && dv.Length == 0 && _injectorVideo is not null
                    ? DemuxWorkflow.GenerationConfig(_injectorVideo, InjectorCm.SelectedIndex == 0) : null, VideoAnalysis: _injectorVideo);
            var runner = new ProcessRunner(log) { CaptureFileToolProgress = true, ReportFfmpegProgress = true };
            TrackOperationBadge(runner, token);
            int phase = 0;
            double displayed = 0;
            long frameTotal = ProgressFrames(_injectorVideo);
            double duration = _injectorVideo?.DurationSeconds ?? 0;
            void ShowProgress(double value)
            {
                displayed = Math.Max(displayed, Math.Clamp(value, 0, 99));
                RpuProgressBar.Visibility = Visibility.Visible;
                StatusProgressPanel.Visibility = Visibility.Visible;
                RpuProgressBar.IsIndeterminate = false;
                RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
                RpuProgressBar.Value = displayed;
                StatusProgressText.Text = $"{displayed:0} %";
            }
            ShowProgress(0);
            runner.OutputReceived += (_, update) =>
            {
                int currentPhase = Volatile.Read(ref phase);
                string tool = Path.GetFileNameWithoutExtension(update.ExecutablePath).ToLowerInvariant();
                if (OutputFrame(tool, update.Text) is long frame)
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (_currentModule == "Injector" && _operationCancellation?.Token == token &&
                            !token.IsCancellationRequested && Volatile.Read(ref phase) == currentPhase)
                            ShowFfmpegFrame(frame, frameTotal);
                    });
                double? progress = ReadToolProgress(tool, update.Text, frameTotal, duration);
                if (progress is not double percent) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (Volatile.Read(ref phase) != currentPhase || _currentModule != "Injector" || token.IsCancellationRequested) return;
                    ShowProgress(currentPhase switch { 0 => percent * .25, 1 => 25 + percent * .5, _ => 75 + percent * .24 });
                }));
            };
            var result = await new InjectorWorkflow(tools, runner).RunAsync(request, token, () =>
            {
                Dispatcher.Invoke(() => { Volatile.Write(ref phase, 2); WorkflowStatus(2, T("Muxing output …"), true); ShowProgress(75); });
            }, overwriteApproved: approved.Contains(Path.GetFullPath(output)),
            metadataStarted: () => Dispatcher.Invoke(() => { Volatile.Write(ref phase, 1); SetMediaInfoProgressBadge(T("Injecting metadata …")); ShowProgress(25); }),
            copyProgress: percent => Dispatcher.Invoke(() => ShowProgress(75 + percent * .24)));
            RpuProgressBar.IsIndeterminate = false;
            RpuProgressBar.Value = 100;
            StatusProgressText.Text = "100 %";
            GlobalStatus.Text = T("Injector completed successfully."); ModuleStatus.Text = T("Completed successfully: ") + result.OutputPath; succeeded = true;
            SetOperationOutcome(true, operation.Module);
        }
        catch (OperationCanceledException) { ModuleStatus.Text = T("Cancelled"); WorkflowStatus(1, T("Cancelled")); }
        catch (Exception ex)
        {
            log?.Write("Operation failed", ex.ToString()); ModuleStatus.Text = ex.Message;
            WorkflowStatus(1, T("Injector failed."), error: true);
            SetOperationOutcome(false, "Injector");
            ToolMessageDialog.Show(this, T("The metadata could not be injected.\n\nDetails:\n{0}", ex.Message), T("Injector error"), ToolMessageKind.Error);
        }
        finally { if (started) { LockInjector(false); SetOperationRunning(false); if (succeeded && !RenderModuleResults()) WorkflowStatus(3, GlobalStatus.Text); } }
    }
    private void SetAnalysisStages(int activeStage, bool completed = false, int? failedStage = null, bool waiting = false, bool rpuAbsent = false)
    {
        if (_currentModule == "Hybrid" && HybridBatchView.Visibility == Visibility.Visible)
        {
            AnalysisStagesPanel.Visibility = Visibility.Collapsed;
            return;
        }
        if (rpuAbsent) RpuStageLabel.Text = T("RPU not present");
        else if (RpuStageLabel.Text == T("RPU not present")) RpuStageLabel.Text = T("RPU");
        AnalysisStagesPanel.Visibility = Visibility.Visible;
        var stages = new[]
        {
            (Card: VideoStageCard, Icon: VideoStageIcon, Label: VideoStageLabel),
            (Card: RpuStageCard, Icon: RpuStageIcon, Label: RpuStageLabel),
        };
        for (int i = 0; i < stages.Length; i++)
        {
            var (card, icon, label) = stages[i];
            bool failed = failedStage == i;
            bool absent = i == 1 && rpuAbsent;
            bool done = !failed && !absent && (completed || i < activeStage);
            bool active = !waiting && !completed && !failed && !absent && i == activeStage;
            card.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, failed ? "WarningBorder" : done ? "SuccessBorder" : active ? "BadgeWorkingBorder" : "BadgeIdleBorder");
            card.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, failed ? "WarningBackground" : done ? "SuccessBackground" : active ? "ActiveStatusBackground" : "InactiveStatusBackground");
            icon.Text = failed ? "!" : done ? "✓" : active ? "●" : "○";
            icon.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, failed ? "WarningText" : done ? "SuccessText" : active ? "BadgeWorkingText" : "BadgeIdleText");
            label.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, failed ? "WarningText" : done ? "SuccessText" : active ? "BadgeWorkingText" : "BadgeIdleText");
        }
        if (!completed && activeStage >= 0) _activeAnalysisStage = activeStage;
        if (_analysisDisplayOwned) ApplyAnalysisStageLayout();
    }

    private void UpdateRpuProgress(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        // dovi_tool/indicatif versions differ: accept explicit percentages or frame counters.
        var clean = Regex.Replace(line, "\\x1B\\[[0-?]*[ -/]*[@-~]", string.Empty).Trim();
        var percent = Regex.Match(clean, @"(?<!\d)(\d{1,3}(?:[.,]\d+)?)\s*%");
        if (percent.Success && double.TryParse(percent.Groups[1].Value.Replace(',', '.'), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var pct))
        {
            pct = Math.Clamp(pct, 0, 100);
            RpuProgressBar.IsIndeterminate = false;
            RpuProgressBar.Value = pct;
            RpuProgressText.Text = T("Processing …");
            StatusProgressText.Text = $"{pct:0.#} %";
            return;
        }
        var frames = Regex.Match(clean, @"(?<!\d)(\d+)\s*/\s*(\d+)(?!\d)");
        if (frames.Success && double.TryParse(frames.Groups[1].Value, out var current) &&
            double.TryParse(frames.Groups[2].Value, out var total) && total > 0)
        {
            var pctFrames = Math.Clamp(current / total * 100, 0, 100);
            RpuProgressBar.IsIndeterminate = false;
            RpuProgressBar.Value = pctFrames;
            RpuProgressText.Text = T("Processing …");
            StatusProgressText.Text = $"{current:0}/{total:0}";
            return;
        }
        // Keep a visible animated indicator if dovi_tool emits progress text without a numeric ratio.
        if (clean.Length > 0)
        {
            RpuProgressText.Text = clean.Length > 70 ? clean[..70] + "…" : clean;
            StatusProgressText.Text = string.Empty;
        }
    }

    private bool _analysisFooterFinalized;

    private void SetMediaInfoFooterCompleted(bool completed)
    {
        if (completed && (IsCurrentModuleSceneCutRunning() || _mediaInfoOperationInProgress)) return;
        // A completed source must not hide another file's ongoing analysis.
        if (completed && _analysisGroups.Values.Any(group => group.Running))
        {
            _analysisFooterFinalized = false;
            int generation = ++_analysisDisplayGeneration;
            Dispatcher.BeginInvoke(new Action(() => _ = RefreshAnalysisDisplayAsync(generation, false)));
            return;
        }
        Grid.SetRow(WorkflowInfoText, 1);
        Grid.SetRowSpan(WorkflowInfoText, 1);
        WorkflowInfoText.Visibility = Visibility.Collapsed;
        QueueIdleBadge();
        _analysisFooterFinalized = completed;
        if (!completed && !_letterboxBadgeActive && !_mediaInfoOperationInProgress) SetActiveAreaStatusBadge(null);

        AnalysisStatusHeaderContent.Visibility = completed && _currentModule is not ("Hybrid" or "Injector" or "Generator")
            ? Visibility.Collapsed : Visibility.Visible;
        AnalysisStagesPanel.Visibility = completed ? Visibility.Collapsed : Visibility.Visible;
        CompletedLetterboxPanel.Visibility = completed && CanShowLetterbox ? Visibility.Visible : Visibility.Collapsed;
        RpuProgressText.Visibility = Visibility.Collapsed;
        StatusProgressPanel.Visibility = completed ? Visibility.Collapsed : Visibility.Visible;
    }

    private MediaInfoFooterSnapshot CaptureMediaInfoFooter() => new(
        AnalysisStatusHeaderContent.Visibility,
        AnalysisDetectionStatus.Visibility,
        AnalysisStagesPanel.Visibility,
        CompletedLetterboxPanel.Visibility,
        DolbyVisionProfile5Notice.Visibility,
        ActiveAreaVisualPanel.Visibility,
        ActiveAreaMismatchNotice.Visibility,
        StatusProgressPanel.Visibility,
        RpuProgressBar.Visibility,
        RpuProgressBar.IsIndeterminate,
        RpuProgressBar.Value,
        RpuProgressText.Visibility,
        RpuProgressText.Text,
        StatusProgressText.Text,
        ReadyBadge.Visibility,
        ReadyBadge.Text,
        ReadyBadge.ToolTip);

    private void RestoreMediaInfoFooter(MediaInfoFooterSnapshot state)
    {
        AnalysisStatusHeaderContent.Visibility = state.Header;
        AnalysisDetectionStatus.Visibility = _currentModule == "Generator" ? Visibility.Collapsed : state.Detection;
        AnalysisStagesPanel.Visibility = state.Stages;
        CompletedLetterboxPanel.Visibility = CanShowLetterbox ? state.Completed : Visibility.Collapsed;
        DolbyVisionProfile5Notice.Visibility = state.Profile5Notice;
        ActiveAreaVisualPanel.Visibility = CanShowLetterbox ? state.ActiveAreaVisual : Visibility.Collapsed;
        ActiveAreaMismatchNotice.Visibility = state.ActiveAreaWarning;
        StatusProgressPanel.Visibility = state.ProgressPanel;
        RpuProgressBar.Visibility = state.ProgressBar;
        RpuProgressBar.IsIndeterminate = state.ProgressIndeterminate;
        RpuProgressBar.Value = state.ProgressValue;
        RpuProgressText.Visibility = state.ProgressTextVisibility;
        RpuProgressText.Text = state.ProgressText;
        StatusProgressText.Text = state.ProgressCounterText;
        ReadyBadge.Visibility = state.ReadyBadgeVisibility;
        ReadyBadge.Text = state.ReadyBadgeText;
        QueueIdleBadge();
        ReadyBadge.ToolTip = state.ReadyBadgeToolTip;
        UpdateMkvToMp4SourceFrame();
    }

    private void SetMediaInfoProgressBadge(string message)
    {
        if (IsCurrentModuleSceneCutRunning() && string.Equals(message, T("● Ready"), StringComparison.Ordinal)) return;
        ResetBadgeColors();
        if (_operationCancellation?.IsCancellationRequested == true || _demuxCancellation?.IsCancellationRequested == true)
        {
            ReadyBadge.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "CancelText");
            ReadyBadgeBorder.Background = (System.Windows.Media.Brush)FindResource("DdvtCancelRed");
            ReadyBadgeBorder.BorderBrush = (System.Windows.Media.Brush)FindResource("DdvtCancelRedEdge");
        }
        if (_currentModule == "MediaInfo" && _analysisFooterFinalized && !_mediaInfoOperationInProgress) return;
        ReadyBadge.Visibility = Visibility.Visible;
        string clean = Regex.Replace(message, "\\x1B\\[[0-?]*[ -/]*[@-~]", string.Empty).Trim();
        // Keep the badge tied to the active Video/RPU phase even when tool
        // output or stage detail callbacks arrive between phase transitions.
        if (_letterboxBadgeActive)
            clean = T("Analyzing Active Area …");
        else if ((_currentModule is "MediaInfo" or "Injector") && _mediaInfoAnalysisInProgress && _activeAnalysisStage == 0)
            clean = T("Analyzing Video …");
        else if (_currentModule == "MediaInfo" && _mediaInfoAnalysisInProgress && _activeAnalysisStage == 1)
            clean = T("Analyzing RPU …");
        else if (_mediaInfoOperationInProgress && !string.IsNullOrWhiteSpace(_mediaInfoOperationBadgeText))
            clean = _mediaInfoOperationBadgeText;
        // Tool progress values (including ffprobe's bitrate scan percentage)
        // describe work inside the current step, not the user-facing status.
        // Keep the badge descriptive while either analysis or a MediaInfo
        // action is running.
        if (_mediaInfoAnalysisInProgress &&
            Regex.IsMatch(clean, @"^(?:Progress|Process)\b.*%", RegexOptions.IgnoreCase))
            clean = T("Analyzing Video …");
        if (clean.StartsWith("●", StringComparison.Ordinal)) clean = clean[1..].TrimStart();
        ReadyBadge.Text = clean == T("Choose or drop a file") || clean.Length == 0
            ? T("● Ready") : "● " + clean;
        ApplyStatusBadgeInfoStyle(clean);
        // The shared top-right status badge follows the MediaInfo palette.
        // Batch row badges retain their separate working-state colors.
    }

    private string GetMediaInfoOperationBadge(string progressMessage)
    {
        if (progressMessage == T("Creating video bitrate plot …"))
            return T("Analyzing Bitrate …");
        if (progressMessage == T("Exporting scene cuts …")) return T("Analyzing Scene cuts …");
        if (progressMessage == T("Creating Dolby Vision plot …"))
            return T("Analyzing Dolby Vision …");
        if (progressMessage == T("Creating HDR10+ plot …"))
            return progressMessage;
        if (progressMessage == T("Creating HDR plot …"))
            return T("Analyzing HDR …");
        return progressMessage;
    }

    private void StatusFooterBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Status content may wrap or trim, but never determine the footer width.
        double badgeWidth = Math.Max(0, e.NewSize.Width - 20);
        StatusRightBadges.MaxWidth = badgeWidth;
        ReadyBadge.MaxWidth = Math.Max(0, badgeWidth - 24);
        RpuProgressText.MaxWidth = Math.Max(0, badgeWidth - 24);
        WorkflowInfoText.MaxWidth = Math.Max(0, badgeWidth - 24);
        HybridOverallBadge.MaxWidth = badgeWidth;
        UpdateProcessStageWidth();
    }

    private void StatusRightBadges_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (StatusRightBadges is null || ReadyBadge is null || CancelOperationButton is null) return;
        double cancelWidth = CancelOperationButton.Visibility == Visibility.Visible ? CancelOperationButton.ActualWidth + 10 : 0;
        if (double.IsFinite(StatusRightBadges.MaxWidth))
            ReadyBadge.MaxWidth = Math.Max(0, StatusRightBadges.MaxWidth - cancelWidth - 40);
        UpdateProcessStageWidth();
    }

    private void UpdateProcessStageWidth()
    {
        if (ProcessStagesViewbox is null || StatusFooterGrid is null || StatusRightBadges is null) return;
        if (_processStageModule == "Generator")
        {
            // Keep the generator cards at a stable, text-sized width. The changing
            // status badge on the right must not stretch the three cards.
            var labels = new[] { ProcessStageFirstText, ProcessStageSecondText, ProcessStageThirdText };
            double textWidth = 0;
            foreach (var label in labels)
            {
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                textWidth = Math.Max(textWidth, label.DesiredSize.Width);
            }
            double naturalWidth = 3 * (textWidth + 60) + 40;
            double available = Math.Max(0, StatusFooterGrid.ActualWidth - StatusRightBadges.ActualWidth - 10);
            ProcessStagesViewbox.Width = Math.Min(naturalWidth, available);
            return;
        }
        ProcessStagesViewbox.Width = Math.Max(0, StatusFooterGrid.ActualWidth - StatusRightBadges.ActualWidth - 10);
    }

    private void RpuEditPanelSetBusy(bool busy)
    {
        RpuOperation.IsEnabled = !busy;
        RpuValue1.IsEnabled = !busy; RpuValue2.IsEnabled = !busy;
        RpuValue3.IsEnabled = !busy; RpuValue4.IsEnabled = !busy;
        RpuOutputPath.IsEnabled = !busy; RpuJsonPath.IsEnabled = !busy;
        InjectorRpuPath.IsEnabled = !busy; InjectorHdr10PlusPath.IsEnabled = !busy;
    }

    private void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_currentModule == "Generator") { if (GeneratorHdrMode) _ = RunHdrLabAsync(); else _ = RunGeneratorAsync(); }
        else if ((_currentModule is "Remover" or "MKVtoMP4")) _ = RunRemovalAsync();
        else if (_currentModule == "Demuxer") _ = ExportDemuxAsync();
        else if (_currentModule == "Injector") InjectorStart_Click(sender, e);
        else if (_currentModule == "Options") ShowOptions();

        
    }
    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_activeOperationCount > 0) return;
        string module = _currentModule;
        ResetToolForLanguageChange();
        _moduleSources.Clear();
        _sourceViewModule = null;
        _beforeWorkflow = null;
        ResetGenerator();
        _removalAnalysis?.Cancel();
        _removalSource = null;
        _removalFiles = [];
        _removalFolder = "";
        RemovalFolder.Clear();
        _removalOptionsSource = null;
        if (module == "MKVtoMP4")
        {
            _mp4AudioUserOverride = false;
            _mp4AudioForced = false;
            ConvertAudio.IsEnabled = true;
            _updatingMp4Audio = true;
            try { ConvertAudio.IsChecked = false; }
            finally { _updatingMp4Audio = false; }
        }
        Mp4Audio.SelectedIndex = 0;
        RemoveHdr.IsChecked = RemoveDv.IsChecked = false;
        GenDisplayEnabled.IsChecked = GenFilterEnabled.IsChecked = false;
        GenL9.IsChecked = GenValidateXml.IsChecked = GenCustomTrim.IsChecked = GenOriginalRpu.IsChecked = false; GenTrimPath.Clear(); GenOriginalPath.Clear();
        GenArea.IsChecked = true;
        GenFrames.IsChecked = GenXml.IsChecked = false;
        GenPlot.IsChecked = true;
        GenDisplay.SelectedIndex = GenFilter.SelectedIndex = 0;
        _hybridDvInitialized = _hybridHdrInitialized = false;
        _preferredHybridDv = null;
        _hybridDvExplicit = _hybridHdrExplicit = false;
        _appliedSceneCutDelays.Clear();
        HybridDelayEnabled.IsChecked = HybridFpsEnabled.IsChecked = false;
        HybridFps.SelectedIndex = HybridAreaMode.SelectedIndex = 0;
        HybridDv.IsChecked = HybridMux.IsChecked = true;
        HybridSceneFix.IsChecked = true;
        HybridHdr.IsChecked = HybridAreaEnabled.IsChecked = HybridL6Enabled.IsChecked = false;
        HybridLeft.Text = HybridTop.Text = HybridRight.Text = HybridBottom.Text = "0";
        HybridL6.SelectedIndex = 0;
        _manualAreaSource = null;
        InjectorUseArea.IsChecked = true;
        InjectorAreaMode.SelectedIndex = 0;
        AreaLeft.Text = AreaTop.Text = AreaRight.Text = AreaBottom.Text = "0";
        InjectorGenerateDv.IsChecked = InjectorChangeFps.IsChecked = InjectorL6Enabled.IsChecked = InjectorCustomEnabled.IsChecked = false;
        InjectorFps.SelectedIndex = InjectorL6Mode.SelectedIndex = 1;
        InjectorMux.IsChecked = true;
        InjectorSceneFix.IsChecked = true;
        InjectorCustomOrder.SelectedIndex = 0;
        UseDelay.IsChecked = RemoveHdr10Plus.IsChecked = false;
        if (module == "MediaInfo") ShowMediaInfo(resetResults: true);
        else if (module == "Home") ShowHome();
        else ShowModule(module);
    }
    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        if (key == "Logs") ShowLogs(); else if (key == "About") ShowAbout(); else NavigateToModule(key);
    }
    private void Help_Click(object sender, RoutedEventArgs e)
    {
        var windows = Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible).ToArray();
        string page = windows.OfType<L5EditorWindow>().Any() ? "L5Editor"
            : windows.OfType<HybridPairingWindow>().Any() ? "PairAssignment" : _currentModule;
        DdvtHelpWindow.Show(this, page);
    }
    private void Home_Click(object sender, RoutedEventArgs e) { HighlightNavigation("Home"); ShowHome(); }
    private void Hybrid_Click(object sender, RoutedEventArgs e) => NavigateToModule("Hybrid");
    private void Demuxer_Click(object sender, RoutedEventArgs e) => NavigateToModule("Demuxer");
    private void Injector_Click(object sender, RoutedEventArgs e) => NavigateToModule("Injector");
    private void Generator_Click(object sender, RoutedEventArgs e) => NavigateToModule("Generator");
    private void Remover_Click(object sender, RoutedEventArgs e) => NavigateToModule("Remover");
    private void MediaInfo_Click(object sender, RoutedEventArgs e) => NavigateToModule("MediaInfo");
    private void MKVtoMP4_Click(object sender, RoutedEventArgs e) => NavigateToModule("MKVtoMP4");
    private void Options_Click(object sender, RoutedEventArgs e) => ShowModule("Options");
    private void Logs_Click(object sender, RoutedEventArgs e) => ShowLogs();
    private void About_Click(object sender, RoutedEventArgs e) => ShowAbout();
    private void ResetToolForLanguageChange()
    {
        _currentModule = "Home";
        _currentVideoAnalysis = null;
        _mediaInfoAnalysisPath = null;
        _outputPathUserEdited = false;
        _settingDefaultOutputPath = false;
        // Clear all input paths when resetting the tool for a language change.
        _fileAnalysisCancellation?.Cancel();
        _demuxAnalysisCancellation?.Cancel();
        CancelInjectorAnalysis();
        CancelHdrValidation();
        ResetHybridAnalysis();
        ResetHybridBatchNoticeTracking();
        _hybridResetting = true;
        _resettingFileInput = true;
        _restoringSharedSource = true;
        try
        {
            _sharedSourceVideo = null;
            _videoSession.Clear();
            _mediaInfoFooterRestorePending = null;
            _demuxSource = null;
            HomeSourcePath.Clear();
            InputPath.Clear();
            HybridSource.Clear();
            HybridOutput.Clear();
            HybridDelay.Text = "0";
            InjectorCustomJson.Clear();
            _injectorCustomJsonPath = string.Empty;
        }
        finally
        {
            _restoringSharedSource = false;
            _resettingFileInput = false;
            _hybridResetting = false;
        }
        InjectorRpuPath.Clear();
        InjectorHdr10PlusPath.Clear();
        RpuOutputPath.Clear();
        RpuJsonPath.Clear();
        RpuValue1.Text = RpuValue2.Text = RpuValue3.Text = RpuValue4.Text = "0";
        InjectorDelay.Text = "0";
        RpuOperation.SelectedIndex = 0;
        AnalysisResults.Clear(); UpdateDetachMediaInfoButton();
        SaveMediaInfoButton.IsEnabled = false;
        AnalysisDetectionStatus.Text = string.Empty;
        AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
        DolbyVisionProfile5Notice.Text = string.Empty;
        DolbyVisionProfile5Notice.Visibility = Visibility.Collapsed;
        ActiveAreaVisualPanel.Visibility = Visibility.Collapsed;
        ActiveAreaMismatchNotice.Text = string.Empty;
        ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
        ActiveAreaTopShade.Visibility = Visibility.Collapsed;
        ActiveAreaBottomShade.Visibility = Visibility.Collapsed;
        ActiveAreaLeftShade.Visibility = Visibility.Collapsed;
        ActiveAreaRightShade.Visibility = Visibility.Collapsed;
        AnalysisStagesPanel.Visibility = Visibility.Collapsed;
        CompletedLetterboxPanel.Visibility = Visibility.Collapsed;
        AnalysisStatusHeaderContent.Visibility = Visibility.Visible;
        StatusProgressPanel.Visibility = Visibility.Collapsed;
        RpuProgressBar.Visibility = Visibility.Collapsed;
        RpuProgressBar.IsIndeterminate = false;
        RpuProgressBar.Value = 0;
        RpuProgressText.Text = string.Empty;
        StatusProgressText.Text = string.Empty;
        ModuleStatus.Text = string.Empty;
        GlobalStatus.Text = string.Empty;
        RpuEditPanelSetBusy(false);
    }

    private Action? _restoreIdleStatus;
    private string? _idleStatusModule, _idleStatusInput;
    private long _statusOperationVersion;

    private void ClearStatusInformation()
    {
        WorkflowInfoText.Text = GlobalStatus.Text = ModuleStatus.Text = string.Empty;
        WorkflowInfoText.Visibility = GlobalStatus.Visibility = ModuleStatus.Visibility = Visibility.Collapsed;
        AnalysisDetectionStatus.Inlines.Clear();
        AnalysisDetectionStatus.Visibility = DolbyVisionProfile5Notice.Visibility = Visibility.Collapsed;
        ActiveAreaMismatchNotice.Visibility = ActiveAreaVisualPanel.Visibility = Visibility.Collapsed;
        CompletedLetterboxPanel.Visibility = SceneCutStatusPanel.Visibility = Visibility.Collapsed;
    }
    private void BeginStatusOperation()
    {
        _finishedStatusModule = null;
        ResetProcessStages(_currentModule);
        _statusOperationVersion++;
        _idleStatusModule = _currentModule;
        _idleStatusInput = InputPath.Text;
        // Source analysis supplies its own fresh result when it finishes.
        _restoreIdleStatus = _mediaInfoAnalysisInProgress || _letterboxBadgeActive ? null : CaptureOperationStatus();
        ClearStatusInformation();
        StatusProgressPanel.Visibility = RpuProgressBar.Visibility = RpuProgressText.Visibility = Visibility.Collapsed;
        ReadyBadge.Visibility = Visibility.Collapsed;
        SetMediaInfoFooterCompleted(false);
        Grid.SetColumn(AnalysisDetectionStatus, 1);
        AnalysisDetectionStatus.Margin = new Thickness(0);
    }

    private void EndStatusOperation()
    {
        QueueIdleBadge();
        var restore = _restoreIdleStatus;
        string? module = _idleStatusModule, input = _idleStatusInput;
        long version = _statusOperationVersion;
        _restoreIdleStatus = null;
        _idleStatusModule = _idleStatusInput = null;
        if (restore is null && module is not ("Hybrid" or "Injector" or "Generator")) return;
        // Let the operation's finally block finish updating its controls first.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
        {
            if (_activeOperationCount == 0 && _statusOperationVersion == version && _currentModule == module && InputPath.Text == input)
            {
                if (_finishedStatusModule == module) { ApplyFinishedStatusBadge(); return; }
                if (!RenderModuleResults()) restore?.Invoke();
            }
        }));
    }
    private void SetOperationRunning(bool running)
    {
        int previous = _activeOperationCount;
        if (running && previous == 0) BeginStatusOperation();
        _activeOperationCount = Math.Max(0, previous + (running ? 1 : -1));
        if (!running && previous > 0 && _activeOperationCount == 0) EndStatusOperation();
        bool busy = _activeOperationCount > 0;
        if (!busy) FinishProcessStages();
        if (HybridPairButton is not null) UpdateHybridPairButtonPulse();
        if (HybridReset is not null) HybridReset.IsEnabled = !busy;
        if (busy && HybridStart is not null) HybridStart.IsEnabled = false;
        else if (!busy) UpdateHybridAvailability();
        RefreshSceneCutStatus();
        NavDemuxer.IsEnabled = true;
        TileDemuxer.IsEnabled = true;
        LanguageSelector.IsEnabled = !busy;
        GeneratorTypeSwitch.IsEnabled = !busy;
    }

}



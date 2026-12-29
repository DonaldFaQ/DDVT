using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Text.Json.Nodes;
using DDVT.Toolset.Core.Settings;
using Microsoft.Win32;

namespace DDVT.Toolset;

public partial class MainWindow
{

    private bool _optionsSaveError;
    private bool _mkvUpdateAvailable, _toolsUpdateAvailable;
    private bool _missingMkvTools, _missingOtherTools;
    private int _missingToolsRefresh;
    private readonly Dictionary<string, System.Windows.Shapes.Ellipse> _optionsUpdateDots = new();
    private static bool SimulateAllUpdateLights =>
        Environment.GetEnvironmentVariable("DDVT_SIMULATE_ALL_UPDATE_LIGHTS") == "1";
    private Action<string>? _selectOptionsCategory;

    private void RefreshOptionsUpdateDots()
    {
        if (NavOptionsUpdateDot is not null)
        {
            NavOptionsUpdateText.Text = T(!_toolsUpdateAvailable && !_mkvUpdateAvailable &&
                (_missingMkvTools || _missingOtherTools) ? "Tools missing" : "Updates available");
            NavOptionsUpdateDot.Visibility = SimulateAllUpdateLights || _mkvUpdateAvailable ||
                _toolsUpdateAvailable || _missingMkvTools || _missingOtherTools ? Visibility.Visible : Visibility.Hidden;
        }
        if (_optionsUpdateDots.TryGetValue("Folders", out var folders))
            folders.Visibility = SimulateAllUpdateLights || _mkvUpdateAvailable || _missingMkvTools ? Visibility.Visible : Visibility.Hidden;
        if (_optionsUpdateDots.TryGetValue("Tools", out var tools))
            tools.Visibility = SimulateAllUpdateLights || _toolsUpdateAvailable || _missingOtherTools ? Visibility.Visible : Visibility.Hidden;
    }

    private async Task RefreshMissingToolIndicatorsAsync()
    {
        int generation = ++_missingToolsRefresh;
        await Task.Delay(350);
        if (generation != _missingToolsRefresh) return;
        var missing = await Task.Run(() =>
        {
            var locator = new DDVT.Toolset.Core.Tools.ToolLocator();
            string directory = DDVT.Toolset.Core.Tools.MkvToolNixUpdater.TargetDirectory(
                AppSettings.LoadModule("Options")["Mkv"]?.ToString());
            bool mkv = new[] { "mkvmerge.exe", "mkvextract.exe" }.Any(name => !File.Exists(Path.Combine(directory, name)));
            bool tools = DDVT.Toolset.Core.Tools.ToolUpdates.All.SelectMany(tool => tool.Files)
                .Distinct(StringComparer.OrdinalIgnoreCase).Any(name => locator.Find(name) is null);
            return (mkv, tools);
        });
        if (generation != _missingToolsRefresh) return;
        (_missingMkvTools, _missingOtherTools) = missing;
        RefreshOptionsUpdateDots();
    }

    private void OpenOptionsCategory(string category)
    {
        ShowOptions();
        _selectOptionsCategory?.Invoke(category);
    }
    private string _selectedOptionsCategory = "Analysis";

    private ToggleButton? _plotDesign;
    private ToggleButton? _renderVideoPreview;
    private ComboBox? _automaticSceneCutMode;

    private void ShowOptions()
    {
        _currentModule = "Options";
        SetPanels(OptionsPanel);
        StatusFooterBorder.Visibility = Visibility.Collapsed;
        HighlightNavigation("Options");
        OptionsPanel.Children.Clear();
        TextShadowRules.SetDisabled(OptionsPanel, true);

        _optionsSaveError = false;
        var initializationError = AppSettings.EnsureOptions();
        if (initializationError != null) OptionsError(initializationError);
        var data = AppSettings.LoadModule("Options");
        string Read(string key, string fallback) => data[key]?.ToString() ?? fallback;
        var navigation = new StackPanel { Width = 240 };
        var navDock = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(navigation, Dock.Top);
        navDock.Children.Add(navigation);
        var navFrame = new Border
        {
            Child = navDock, Margin = new Thickness(0,0,12,0), Padding = new Thickness(10),
            BorderThickness = new Thickness(0,0,1,0)
        };
        navFrame.SetResourceReference(Border.BackgroundProperty, "ThemeBrush_DA03131D");
        navFrame.SetResourceReference(Border.BorderBrushProperty, "ThemeBrush_0B526A");
        var pages = new StackPanel();
        var layout = new Grid { Margin = new Thickness(0,12,0,0) };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(pages, 1);
        layout.Children.Add(navFrame);
        layout.Children.Add(pages);
        _optionsUpdateDots.Clear();
        var categories = new List<(Button Button, Border Page, string Label)>();
        StackPanel group = OptionsPanel;
        void SelectCategory(Border selected, string label)
        {
            _selectedOptionsCategory = label;
            foreach (var (button, page, _) in categories)
            {
                bool active = page == selected;
                page.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                button.SetResourceReference(Control.BackgroundProperty, active ? "Panel2" : "ClearSurface");
                button.SetResourceReference(Control.BorderBrushProperty, active ? "Accent" : "ClearSurface");
                button.SetResourceReference(Control.ForegroundProperty, "TextMain");
            }
        }
        void Heading(string label, string help)
        {
            group = new StackPanel();
            var page = new Border { Style = (Style)FindResource("DdvtModuleSection"), Child = group,
                Visibility = Visibility.Collapsed };
            pages.Children.Add(page);
            object content = T(label);
            if (label is "Folders" or "Tools")
            {
                var row = new DockPanel { Width = 190, LastChildFill = true };
                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = 11, Height = 11, Fill = System.Windows.Media.Brushes.LimeGreen,
                    Stroke = System.Windows.Media.Brushes.PaleGreen, StrokeThickness = 1,
                    VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect
                    { BlurRadius = 14, ShadowDepth = 0, Opacity = 1 }
                };
                System.Windows.Data.BindingOperations.SetBinding(dot.Effect,
                    System.Windows.Media.Effects.DropShadowEffect.ColorProperty,
                    new System.Windows.Data.Binding("Fill.Color") { Source = dot });
                if (label is "Folders" or "Tools")
                {
                    dot.IsVisibleChanged += (_, e) =>
                    {
                        if ((bool)e.NewValue)
                        {
                            var pulse = new System.Windows.Media.Animation.DoubleAnimation(1, 0.35,
                                TimeSpan.FromMilliseconds(700))
                            { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
                            dot.BeginAnimation(UIElement.OpacityProperty, pulse);
                        }
                        else dot.BeginAnimation(UIElement.OpacityProperty, null);
                    };
                }
                DockPanel.SetDock(dot, Dock.Right);
                row.Children.Add(dot);
                row.Children.Add(new TextBlock { Text = T(label), VerticalAlignment = VerticalAlignment.Center });
                _optionsUpdateDots[label] = dot;
                content = row;
            }
            var button = new Button { Content = content, ToolTip = T(help), Style = (Style)FindResource("NavButton") };
            navigation.Children.Add(button);
            categories.Add((button, page, label));
            button.Click += (_, _) => SelectCategory(page, label);
        }
        var optionsTitle = new TextBlock { Text = T("Options"), FontSize = 16,
            FontWeight = FontWeights.Bold };
        optionsTitle.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        OptionsPanel.Children.Add(optionsTitle);
        OptionsPanel.Children.Add(layout);
        Heading("Folders", "Configure temporary storage, output and the MKVToolNix installation directory.");
        var rememberOutput = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Remember last save folder"),
            IsChecked = OutputFolderPreference.RememberLastDirectory,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = new ToolTip { Content = new TextBlock
            {
                Text = T("When enabled, the last manually selected save folder is used throughout this session. Selecting the source folder again disables this shared folder preference and uses each source's folder. When disabled, every save dialog starts in the configured output folder."),
                TextWrapping = TextWrapping.Wrap, MaxWidth = 430
            } }
        };
        ToolTipService.SetShowDuration(rememberOutput, 30000);
        BindOptionToggle(rememberOutput, "RememberLastOutputFolder");
        rememberOutput.Checked += (_, _) => OutputFolderPreference.ResetSession();
        rememberOutput.Unchecked += (_, _) => OutputFolderPreference.ResetSession();
        Action? refreshTempCache = null;
        foreach (var (key, label, fallback) in new (string,string,string)[]
        {
            ("Temp", "Temporary folder", ""),
            ("Output", "Preferred output folder", ""),
            ("Mkv", "MKVToolNix folder", "")
        })
        {
            if (key != "Temp")
                group.Children.Add(new Border { Height = 1, Background = (System.Windows.Media.Brush)FindResource("AccentDark"), Opacity = .5 });
            var row = new DockPanel();
            var box = new TextBox { Text = key == "Temp" ? (string.IsNullOrWhiteSpace(Read(key, fallback)) ? System.IO.Path.Combine(DDVT.Toolset.Core.Settings.AppSettings.ExecutableDirectory, "temp") : Read(key, fallback)) : key == "Mkv" ? DDVT.Toolset.Core.Tools.MkvToolNixUpdater.TargetDirectory(Read(key, fallback)) : Read(key, fallback), MinHeight = 36,
                Style = (Style)FindResource("DdvtNumericInput"), ToolTip = T("Leave empty to use the default folder.") };
            group.Children.Add(new TextBlock { Text = T(label), FontSize = 12, Margin = new Thickness(0,10,0,10) });
            var browse = new Button { Content = T("Browse…"), Margin = new Thickness(5), MinWidth = 100,
                ToolTip = OptionTooltips.Text("OptionBrowse") };
            browse.Click += (_, _) =>
            {
                var dialog = new OpenFolderDialog { Title = T(label) };
                if (Directory.Exists(box.Text)) dialog.InitialDirectory = box.Text;
                if (dialog.ShowDialog(this) == true) box.Text = dialog.FolderName;
            };
            var reset = new FileResetButton
            {
                Style = (Style)FindResource("DdvtFileResetButton"), Width = 40, Height = 40, Margin = new Thickness(5),
                ToolTip = OptionTooltips.Text("OptionReset"),
                ResetAction = () => box.Text = key == "Temp"
                    ? System.IO.Path.Combine(DDVT.Toolset.Core.Settings.AppSettings.ExecutableDirectory, "temp")
                    : key == "Mkv" ? DDVT.Toolset.Core.Tools.MkvToolNixUpdater.TargetDirectory(null) : fallback
            };
            DockPanel.SetDock(reset, Dock.Right);
            DockPanel.SetDock(browse, Dock.Right);
            row.Children.Add(reset); row.Children.Add(browse); row.Children.Add(box);
            group.Children.Add(row);
            if (key == "Temp") refreshTempCache = AddSessionTempCacheOptions(group);
            if (key == "Output") group.Children.Add(rememberOutput);
            if (key == "Mkv") AddMkvFolderHeader(group, box);
            box.TextChanged += (_, _) =>
            {
                SaveOption(key, box.Text.Trim());
                if (key == "Temp") refreshTempCache?.Invoke();
                if (key == "Output") OutputFolderPreference.ResetSession();
                if (key == "Mkv") _ = RefreshMissingToolIndicatorsAsync();
            };
        }
        Heading("Tools", "Inspect and manage installed command-line tools.");
        _toolsOptionsGroup = group;
        AddToolsGroup(group);
        Heading("Analysis", "Configure video, Active Area and scene-cut analysis.");
        void OptionGroup(StackPanel target, string title) => target.Children.Add(new TextBlock
        {
            Text = T(title), Style = (Style)FindResource("DdvtOptionGroupTitle"),
            Margin = new Thickness(0,20,0,0)
        });
        OptionGroup(group, "Scene cuts");

        var autoCuts = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Automatic scene-cut analysis"),
            IsChecked = bool.TryParse(Read("AutomaticSceneCuts", "False"), out bool auto) && auto,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = OptionTooltips.Text("OptionAuto")
        };

        BindOptionToggle(autoCuts, "AutomaticSceneCuts");

        _automaticSceneCutMode = new ComboBox
        {
            Style = (Style)FindResource("DdvtComboBox"), Margin = new Thickness(10,10,10,0),
            ToolTip = T("Automatic scene-cut analysis")
        };
        _automaticSceneCutMode.Items.Add(T("Container only"));
        _automaticSceneCutMode.Items.Add(T("Always"));
        _automaticSceneCutMode.SelectedIndex = Read("AutomaticSceneCutMode", "Container") == "Always" ? 1 : 0;
        var mode = _automaticSceneCutMode;
        mode.SelectionChanged += (_, _) => SaveOption("AutomaticSceneCutMode", mode.SelectedIndex == 1 ? "Always" : "Container");
        void UpdateSceneCutMode() => mode.Visibility = autoCuts.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        autoCuts.Checked += (_,_) => UpdateSceneCutMode();
        autoCuts.Unchecked += (_,_) => UpdateSceneCutMode();
        UpdateSceneCutMode();
        group.Children.Add(autoCuts);
        group.Children.Add(mode);
        var variableSearch = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Variable scene-cut search"),
            IsChecked = !bool.TryParse(Read("VariableSceneCutSearch", "True"), out bool variable) || variable,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("When enabled, the search starts with a small frame radius and expands it if needed. When disabled, the full configured search range is used immediately.")
        };
        BindOptionToggle(variableSearch, "VariableSceneCutSearch");
        group.Children.Add(variableSearch);
        var searchPanel = new StackPanel { Margin = new Thickness(10,10,10,0) };
        var searchTitle = new TextBlock { Text = T("Scene-cut search range (frames)") };
        var searchValue = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 65,
            TextAlignment = TextAlignment.Right };
        var searchSlider = new Slider {
            Minimum = 100, Maximum = 10000, TickFrequency = 100, IsSnapToTickEnabled = true,
            SmallChange = 100, LargeChange = 1000, Margin = new Thickness(0,0,10,0),
            Foreground = (System.Windows.Media.Brush)FindResource("Accent"),
            ToolTip = T("Search up to this many frames before and after each metadata scene cut.")
        };
        searchTitle.ToolTip = searchValue.ToolTip = searchSlider.ToolTip; searchSlider.Value = int.TryParse(Read("SceneCutSearchFrames", "1000"), out int range)
            ? Math.Clamp(range, 100, 10000) : 1000;
        searchValue.Text = ((int)searchSlider.Value).ToString();
        searchSlider.ValueChanged += (_, e) => {
            int value = (int)e.NewValue;
            searchValue.Text = value.ToString();
            SaveOption("SceneCutSearchFrames", value);
        };
        var searchRow = new DockPanel();
        DockPanel.SetDock(searchValue, Dock.Right);
        searchRow.Children.Add(searchValue);
        searchRow.Children.Add(searchSlider);
        searchPanel.Children.Add(searchTitle);
        searchPanel.Children.Add(searchRow);
        group.Children.Add(searchPanel);
        StackPanel analysisGroup = group;
        Heading("Processing", "Configure stream reuse and parallel batch processing.");
        StackPanel processingGroup = group;
        var tunnel = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Fast mode"),
            IsChecked = !bool.TryParse(Read("FastMode", "True"), out bool fast) || fast,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("When enabled, reuse extracted video streams to speed up multiple outputs. When disabled, prefer the workflow that uses the least temporary disk space.")
        };
        BindOptionToggle(tunnel, "FastMode");
        string videoEndHelp = T("Audio tracks are often longer than the video. When enabled, mkvmerge cuts audio and subtitles at the point where the video ends. When disabled, the remaining tracks can continue to their end.");
        var videoEnd = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Stop muxing when the video ends"),
            IsChecked = !bool.TryParse(Read("StopAfterVideoEnds", "True"), out bool stopAtEnd) || stopAtEnd,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = new ToolTip { Content = new TextBlock { Text = videoEndHelp, TextWrapping = TextWrapping.Wrap, MaxWidth = 430 } }
        };
        ToolTipService.SetShowDuration(videoEnd, 30000);
        BindOptionToggle(videoEnd, "StopAfterVideoEnds");
        var discardSingles = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Discard HDR10+ single-file pairs"),
            IsChecked = !bool.TryParse(Read("DiscardSingleHdr10PlusPairs", "True"), out bool discard) || discard,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = new ToolTip { Content = new TextBlock { Text = T("When enabled, HDR10+ videos without a matching partner remain unassigned. When disabled, they are added as single-file pairs for Dolby Vision generation from HDR10+."), TextWrapping = TextWrapping.Wrap, MaxWidth = 430 } }
        };
        ToolTipService.SetShowDuration(discardSingles, 30000);
        BindOptionToggle(discardSingles, "DiscardSingleHdr10PlusPairs");
        var batchPanel = new StackPanel { Margin = new Thickness(10,10,10,0) };
        string batchHelp = T("Sets how many files are processed at the same time in batch mode. Higher values can increase throughput, but may overload the CPU and storage drives and reduce system responsiveness.");
        var batchTitle = new TextBlock { Text = T("Parallel batch processing"), ToolTip = batchHelp };
        var batchValue = new TextBlock { MinWidth = 40, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, ToolTip = batchHelp };
        var batchSlider = new Slider { Minimum = 1, Maximum = 10, TickFrequency = 1, IsSnapToTickEnabled = true,
            SmallChange = 1, LargeChange = 1, Margin = new Thickness(0,0,10,0),
            Foreground = (System.Windows.Media.Brush)FindResource("Accent"), ToolTip = batchHelp };
        batchSlider.Value = int.TryParse(Read("BatchParallelism", "1"), out int batchCount) ? Math.Clamp(batchCount, 1, 10) : 1;
        batchValue.Text = ((int)batchSlider.Value).ToString();
        batchSlider.ValueChanged += (_, e) => { batchValue.Text = ((int)e.NewValue).ToString(); SaveOption("BatchParallelism", (int)e.NewValue); };
        var batchRow = new DockPanel();
        DockPanel.SetDock(batchValue, Dock.Right);
        batchRow.Children.Add(batchValue); batchRow.Children.Add(batchSlider);
        batchPanel.Children.Add(batchTitle); batchPanel.Children.Add(batchRow);
        var parallelPanel = new StackPanel { Margin = new Thickness(10,10,10,0) };
        string qualityHelp = T("Sets the number of Active Area measurements for MKV and MP4. Fast uses 10, Standard 30 and Accurate 60. RAW streams always use 10. Maximum parallel FFmpeg processes: 10, 15 and 20 respectively.");
        Slider parallelSlider = null!;
        string borderHelp = T("When enabled, detected video borders are preselected for RPU editing if they differ from the RPU. A yellow notice explains the adjustment. When disabled, the original RPU borders are retained. The scan type controls how many frames are sampled.");
        var borderToggle = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Automatically configure borders"),
            IsChecked = ProcessingSettings.AutoConfigureBorders, HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = new ToolTip { Content = new TextBlock { Text = borderHelp, TextWrapping = TextWrapping.Wrap, MaxWidth = 430 } }
        };
        ToolTipService.SetShowDuration(borderToggle, 30000);
        BindOptionToggle(borderToggle, "AutoConfigureBorders");
        borderToggle.Checked += (_, _) => { _injectorAreaDefaultKey = null; _hybridAreaDefaultKey = null; };
        borderToggle.Unchecked += (_, _) => { _injectorAreaDefaultKey = null; _hybridAreaDefaultKey = null; };
        var qualitySegments = new UniformGrid { Rows = 1, Columns = 3 };
        var qualitySwitch = new Border
        {
            Child = qualitySegments, CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1), Padding = new Thickness(3),
            Margin = new Thickness(0,10,0,0)
        };
        qualitySwitch.SetResourceReference(Border.BackgroundProperty, "ThemeBrush_0A1D2E");
        qualitySwitch.SetResourceReference(Border.BorderBrushProperty, "ThemeBrush_285369");
        int selectedQuality = ProcessingSettings.ActiveAreaQuality;
        foreach (var (label, index) in new[] { ("Fast", 0), ("Standard", 1), ("Accurate", 2) })
        {
            var button = new RadioButton
            {
                Style = (Style)FindResource("DdvtSegmentSelectorItem"), Content = T(label),
                GroupName = "ActiveAreaQuality", IsChecked = index == selectedQuality,
                ToolTip = qualityHelp, Margin = new Thickness(0)
            };
            int quality = index;
            button.Click += (_, _) =>
            {
                if (quality == selectedQuality) return;
                selectedQuality = quality;
                SaveOption("ActiveAreaQuality", quality);
                // ValueChanged persists and applies any reduction caused by the new limit.
                parallelSlider.Maximum = ProcessingSettings.ActiveAreaParallelLimit(quality);
            };

            qualitySegments.Children.Add(button);
        }
        parallelPanel.Children.Add(borderToggle);
        parallelPanel.Children.Add(qualitySwitch);
        parallelPanel.Children.Add(new TextBlock { Text = T("Parallel FFmpeg processes"), Margin = new Thickness(0,10,0,0) });
        var parallelValue = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 40,
            TextAlignment = TextAlignment.Right };
        parallelSlider = new Slider
        {
            Minimum = 1, Maximum = ProcessingSettings.ActiveAreaParallelLimit(selectedQuality), TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 1,
            Margin = new Thickness(0,0,10,0), Foreground = (System.Windows.Media.Brush)FindResource("Accent"),
            ToolTip = T("Maximum number of simultaneous FFmpeg processes for Active Area analysis.")
        };
        parallelSlider.Value = int.TryParse(Read("FfmpegParallelism", "10"), out int parallel) ? Math.Clamp(parallel, 1, (int)parallelSlider.Maximum) : Math.Min(10, (int)parallelSlider.Maximum);
        parallelValue.Text = ((int)parallelSlider.Value).ToString();
        parallelSlider.ValueChanged += (_, e) =>
        {
            int value = (int)e.NewValue;
            parallelValue.Text = value.ToString();
            DDVT.Toolset.Core.Analysis.ActiveAreaConcurrency.Configure(value);
            SaveOption("FfmpegParallelism", value);
        };
        var parallelRow = new DockPanel();
        DockPanel.SetDock(parallelValue, Dock.Right);
        parallelRow.Children.Add(parallelValue);
        parallelRow.Children.Add(parallelSlider);
        parallelPanel.Children.Add(parallelRow);
        void ProcessingHeading(string title) => OptionGroup(processingGroup, title);
        ProcessingHeading("Processing");
        processingGroup.Children.Add(tunnel);
        var profile5Sdr = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Render Dolby Vision Profile 5 screenshots in SDR"),
            IsChecked = ProcessingSettings.RenderDolbyVisionProfile5ScreenshotsInSdr,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = new ToolTip { Content = new TextBlock { Text = T("When enabled, libplacebo converts Dolby Vision Profile 5 screenshots to SDR. This tone mapping takes longer than saving without SDR conversion."), TextWrapping = TextWrapping.Wrap, MaxWidth = 430 } }
        };
        ToolTipService.SetShowDuration(profile5Sdr, 30000);
        BindOptionToggle(profile5Sdr, "RenderDolbyVisionProfile5ScreenshotsInSdr");

        ProcessingHeading("Muxing");
        processingGroup.Children.Add(videoEnd);
        ProcessingHeading("Hybrid · Batch processing");
        ToggleButton AddHybridPreference(string key, string title, string help)
        {
            var toggle = new ToggleButton
            {
                Style = (Style)FindResource("Rocker"), Content = T(title),
                IsChecked = bool.TryParse(Read(key, "False"), out bool enabled) && enabled,
                HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
                ToolTip = new ToolTip { Content = new TextBlock { Text = T(help), TextWrapping = TextWrapping.Wrap, MaxWidth = 430 } }
            };
            ToolTipService.SetShowDuration(toggle, 30000);
            BindOptionToggle(toggle, key);
            processingGroup.Children.Add(toggle);
            return toggle;
        }
        AddHybridPreference("PreferHybridBatchSourceDv", "Prefer source video Dolby Vision",
            "In Hybrid batch processing, keep the source video's Dolby Vision when both videos contain it. The metadata video's Dolby Vision is ignored. An explicit selection in Hybrid takes priority. If source Dolby Vision is unavailable, the usual fallback applies.");
        AddHybridPreference("PreferHybridBatchSourceHdr", "Prefer source video HDR10+",
            "In Hybrid batch processing, keep the source video's HDR10+ when both videos contain it. The metadata video's HDR10+ is ignored. An explicit selection in Hybrid takes priority. If source HDR10+ is unavailable, the usual fallback applies.");
        ProcessingHeading("Hybrid · Pair assignment");
        processingGroup.Children.Add(discardSingles);
        ProcessingHeading("Parallel batch processing");
        processingGroup.Children.Add(batchPanel);
        OptionGroup(analysisGroup, "HDR Plot");
        var hdrMethod = new ComboBox
        {
            Style = (Style)FindResource("DdvtComboBox"), Margin = new Thickness(5),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = new ToolTip { Content = new TextBlock
            {
                Text = T("Select the preferred HDR plot analysis method. If it fails, DDVT tries the next available method. CM Analyze converts the video to temporary ProRes and may take hours and require substantial disk space."),
                TextWrapping = TextWrapping.Wrap, MaxWidth = 430
            } }
        };
        ToolTipService.SetShowDuration(hdrMethod, 30000);
        foreach (var item in new[] {
            ("HdrAnalyzer", "HDR Analyzer (very fast, CUDA support)"),
            ("FFmpeg", "FFmpeg (slow, slightly more accurate)"),
            ("CmAnalyze", "cm_analyze (certified Dolby tool, extremely slow, requires ProRes conversion)") })
            hdrMethod.Items.Add(new ComboBoxItem { Content = T(item.Item2), Tag = item.Item1 });
        hdrMethod.SelectedIndex = ProcessingSettings.HdrPlotAnalysisMethod switch { "FFmpeg" => 1, "CmAnalyze" => 2, _ => 0 };
        hdrMethod.SelectionChanged += (_, _) =>
        {
            if (hdrMethod.SelectedItem is ComboBoxItem item) SaveOption("HdrPlotAnalysisMethod", (string)item.Tag);
        };
        analysisGroup.Children.Add(new TextBlock { Text = T("HDR plot analysis method"), Style = (Style)FindResource("DdvtHeadingDescription") });
        analysisGroup.Children.Add(hdrMethod);
        var hdrVariant = new ComboBox
        {
            Style = (Style)FindResource("DdvtComboBox"), Margin = new Thickness(5),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = new ToolTip { Content = new TextBlock
            {
                Text = T("Choose what the HDR plot shows. Purple is the average perceived luminance of the frame. The comparison adds the average of the brightest RGB channel per pixel in light units after PQ decoding. Pixel peak shows the brightest individual pixel. Extra curves may require an FFmpeg pass with HDR Analyzer or CM Analyze."),
                TextWrapping = TextWrapping.Wrap, MaxWidth = 430
            } }
        };
        ToolTipService.SetShowDuration(hdrVariant, 30000);
        foreach (var item in new[] {
            ("Average", "Luminance only (purple)", "Shows the weighted average luminance of all pixels in each frame. This is the fast default view."),
            ("AverageAndLegacy", "Luminance vs. MaxRGB average (purple / light blue)", "Compares weighted luminance with the brightest RGB channel per pixel, averaged after PQ decoding. Light blue can be higher for saturated colors."),
            ("AverageAndPeak", "Luminance and pixel peak (purple / light blue)", "Shows the frame average in purple and the brightest individual pixel in light blue. A single bright pixel can raise the peak.") })
        {
            var choice = new ComboBoxItem { Content = T(item.Item2), Tag = item.Item1,
                ToolTip = new ToolTip { Content = new TextBlock { Text = T(item.Item3), TextWrapping = TextWrapping.Wrap, MaxWidth = 430 } } };
            ToolTipService.SetShowDuration(choice, 30000);
            hdrVariant.Items.Add(choice);
        }
        hdrVariant.SelectedIndex = ProcessingSettings.HdrPlotLegacyComparison ? 1 : ProcessingSettings.HdrPlotPixelPeak ? 2 : 0;
        hdrVariant.SelectionChanged += (_, _) =>
        {
            if (hdrVariant.SelectedItem is ComboBoxItem item) SaveOption("HdrPlotVariant", (string)item.Tag);
        };
        analysisGroup.Children.Add(new TextBlock { Text = T("HDR plot variant") });
        analysisGroup.Children.Add(hdrVariant);
        OptionGroup(analysisGroup, "MediaInfo");
        var translateMediaInfo = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Translate MediaInfo report"),
            IsChecked = !bool.TryParse(Read("TranslateMediaInfoReport", "True"), out bool translateReport) || translateReport,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = new ToolTip
            {
                Content = new TextBlock
                {
                    Text = T("When enabled, the MediaInfo report uses the selected DDVT language if a MediaInfo translation is available. When disabled, reports are always in English."),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 430
                }
            }
        };
        ToolTipService.SetShowDuration(translateMediaInfo, 30000);
        BindOptionToggle(translateMediaInfo, "TranslateMediaInfoReport");
        analysisGroup.Children.Add(translateMediaInfo);
        OptionGroup(analysisGroup, "Active Area");
        analysisGroup.Children.Add(parallelPanel);
        _plotDesign = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"),
            Content = T("Plot design in DDVT style"),
            IsChecked = Read("PlotDesign", "DDVT") == "DDVT",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = OptionTooltips.Text("OptionPlot"),
            Margin = new Thickness(0,10,0,0)
        };
        var plot = _plotDesign;
        plot.Checked += (_, _) => SaveOption("PlotDesign", "DDVT");
        plot.Unchecked += (_, _) => SaveOption("PlotDesign", "Standard");
        processingGroup.Children.Insert(processingGroup.Children.IndexOf(tunnel) + 1, plot);

        var l5BufferPanel = new StackPanel { Margin = new Thickness(10,10,10,0) };
        string l5BufferHelp = T("Sets the maximum number of frames pre-rendered around the current position in the L5 Editor. Each monitor keeps its own buffer. Zero disables pre-rendering. Higher values use more memory and processing time.");
        var l5BufferTitle = new TextBlock { Text = T("L5 Editor frame buffer (frames)") };
        var l5BufferValue = new TextBlock { MinWidth = 65, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var l5BufferSlider = new Slider { Style = (Style)FindResource("DdvtSlider"), Minimum = 0, Maximum = 120,
            TickFrequency = 1, SmallChange = 1, LargeChange = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0,0,10,0) };
        foreach (var element in new FrameworkElement[] { l5BufferTitle, l5BufferValue, l5BufferSlider })
        {
            element.ToolTip = new ToolTip { Content = new TextBlock { Text = l5BufferHelp, TextWrapping = TextWrapping.Wrap, MaxWidth = 430 } };
            ToolTipService.SetShowDuration(element, 30000);
        }
        l5BufferSlider.Value = ProcessingSettings.L5FrameBufferFrames;
        l5BufferValue.Text = ((int)l5BufferSlider.Value).ToString();
        l5BufferSlider.ValueChanged += (_, e) => { l5BufferValue.Text = ((int)e.NewValue).ToString(); SaveOption("L5FrameBufferFrames", (int)e.NewValue); };
        var l5BufferRow = new DockPanel();
        DockPanel.SetDock(l5BufferValue, Dock.Right);
        l5BufferRow.Children.Add(l5BufferValue); l5BufferRow.Children.Add(l5BufferSlider);
        l5BufferPanel.Children.Add(l5BufferTitle); l5BufferPanel.Children.Add(l5BufferRow);
        OptionGroup(analysisGroup, "L5 Editor");
        analysisGroup.Children.Add(l5BufferPanel);
        var comparisonPanel = new StackPanel { Margin = new Thickness(10,10,10,0) };
        string comparisonHelp = T("Sets the maximum number of screenshots in a comparison. In dual-monitor mode each selected frame produces a pair.");
        var comparisonTitle = new TextBlock { Text = T("Number of companion screenshots"), ToolTip = comparisonHelp };
        var comparisonValue = new TextBlock { MinWidth = 45, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var comparisonSlider = new Slider { Style = (Style)FindResource("DdvtSlider"), Minimum = 4, Maximum = 40,
            TickFrequency = 4, SmallChange = 4, LargeChange = 4, IsSnapToTickEnabled = true,
            Value = ProcessingSettings.ScreenshotComparisonCount, ToolTip = comparisonHelp, Margin = new Thickness(0,0,10,0) };
        comparisonValue.ToolTip = comparisonHelp; comparisonValue.Text = ((int)comparisonSlider.Value).ToString();
        comparisonSlider.ValueChanged += (_, e) => { comparisonValue.Text = ((int)e.NewValue).ToString(); SaveOption("ScreenshotComparisonCount", (int)e.NewValue); };
        var comparisonRow = new DockPanel();
        DockPanel.SetDock(comparisonValue, Dock.Right);
        comparisonRow.Children.Add(comparisonValue); comparisonRow.Children.Add(comparisonSlider);
        comparisonPanel.Children.Add(comparisonTitle); comparisonPanel.Children.Add(comparisonRow);

        _renderVideoPreview = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Always render video preview"),
            IsChecked = bool.TryParse(Read("RenderVideoPreview", "False"), out bool render) && render,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = OptionTooltips.Text("OptionPreview"), Margin = new Thickness(0,10,0,0)
        };
        BindOptionToggle(_renderVideoPreview, "RenderVideoPreview");
        OptionGroup(analysisGroup, "Video preview");
        analysisGroup.Children.Add(_renderVideoPreview);
        OptionGroup(processingGroup, "Screenshots");
        processingGroup.Children.Add(comparisonPanel);
        processingGroup.Children.Add(profile5Sdr);
        var headerEditor = new StackPanel { Margin = new Thickness(10,10,10,0) };
        string headerHelp = T("Choose the order of up to six screenshot badges. None hides a slot. Badges without available data are also omitted.");
        headerEditor.Children.Add(new TextBlock { Text = T("Edit screenshot header"), ToolTip = headerHelp,
            Margin = new Thickness(0,0,0,5) });
        string HeaderFieldHelp(string id) => T(id switch
        {
            "None" => "Hide this slot. Empty slots move to the right.",
            "Resolution" => "Show the video width and height in pixels.",
            "Bitrate" => "Show the bitrate of the current frame. The badge is omitted if the frame size is unavailable.",
            "Time" => "Show the current playback time and total video duration.",
            "Frame" => "Show the current frame number and total frame count.",
            "ToneMapping" => "Show the HDR-to-SDR conversion and the tone-mapping method when used.",
            "DynamicRange" => "Show the detected HDR and Dolby Vision format badges.",
            _ => "Choose a screenshot header field."
        });
        ToolTip HeaderTip(string id) => new()
        {
            Content = new TextBlock { Text = HeaderFieldHelp(id), TextWrapping = TextWrapping.Wrap, MaxWidth = 430 }
        };
        var headerGrid = new Grid();
        var headerFields = ScreenshotHeaderSettings.Fields;
        var headerMenus = new List<ComboBox>();
        bool updatingHeader = false;
        for (int i = 0; i < headerFields.Length; i++)
        {
            int slot = i;
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var menu = new ComboBox { Style = (Style)FindResource("DdvtComboBox"),
                Margin = new Thickness(0,0,5,0), ToolTip = headerHelp, MinWidth = 0 };
            foreach (var choice in ScreenshotHeaderSettings.Choices)
                menu.Items.Add(new ComboBoxItem { Content = T(choice.Label), Tag = choice.Id, ToolTip = HeaderTip(choice.Id) });
            menu.SelectedIndex = Array.FindIndex(ScreenshotHeaderSettings.Choices, c => c.Id == headerFields[slot]);
            menu.ToolTip = HeaderTip(headerFields[slot]);
            ToolTipService.SetShowDuration(menu, 30000);
            headerMenus.Add(menu);
            Grid.SetColumn(menu, slot);
            headerGrid.Children.Add(menu);
            menu.SelectionChanged += (_, _) =>
            {
                if (updatingHeader || menu.SelectedItem is not ComboBoxItem { Tag: string selected }) return;
                string previous = headerFields[slot];
                updatingHeader = true;
                try
                {
                    if (selected != "None")
                        for (int j = 0; j < headerFields.Length; j++)
                            if (j != slot && headerFields[j] == selected)
                            {
                                headerFields[j] = previous;
                                headerMenus[j].SelectedIndex = Array.FindIndex(ScreenshotHeaderSettings.Choices, c => c.Id == previous);
                            }
                    headerFields[slot] = selected;
                    headerFields = headerFields.Where(id => id != "None")
                        .Concat(headerFields.Where(id => id == "None")).ToArray();
                    for (int j = 0; j < headerFields.Length; j++)
                        headerMenus[j].SelectedIndex = Array.FindIndex(ScreenshotHeaderSettings.Choices, c => c.Id == headerFields[j]);
                    for (int j = 0; j < headerFields.Length; j++) headerMenus[j].ToolTip = HeaderTip(headerFields[j]);
                    SaveOption("ScreenshotHeaderFields", string.Join(",", headerFields));
                }
                finally { updatingHeader = false; }
            };
        }
        headerEditor.Children.Add(headerGrid);
        processingGroup.Children.Add(headerEditor);
        Heading("Design", "Configure the application theme and plot appearance.");
        string effectDesign = Read("ColorTheme", "Standard");
        bool updatingEffects = false;
        var glassToggle = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Glass effects"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("Enable depth and tinted edges on controls. Static and hover gloss can be adjusted independently.")
        };
        var metadataBorderToggle = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Animated badge border for metadata badges"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("Enable the animated border and standard info colors for Dolby Vision and HDR10+ badges. When off, the badges retain their green colors.")
        };
        string badgeSpeedHelp = T("Set the time for one border animation cycle. Lower values move faster.");
        var badgeSpeedPanel = new StackPanel { Margin = new Thickness(0,5,0,10) };
        var badgeSpeedLabel = new TextBlock { ToolTip = badgeSpeedHelp };
        var badgeSpeedSlider = new Slider
        {
            Style = (Style)FindResource("DdvtSlider"), Minimum = 0.5, Maximum = 10,
            TickFrequency = 0.5, SmallChange = 0.5, LargeChange = 0.5, IsSnapToTickEnabled = true,
            ToolTip = badgeSpeedHelp, Margin = new Thickness(0,5,0,0)
        };
        var badgeDemo = new TextBlock { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,5,0,0) };
        void RefreshBadgeDemo()
        {
            badgeDemo.Inlines.Clear();
            DetectedValueBadges.Add(badgeDemo.Inlines, "Dolby Vision Profile 8", DetectedValueBadges.Green);
            DetectedValueBadges.Add(badgeDemo.Inlines, "HDR10+", DetectedValueBadges.Green);
        }
        badgeSpeedPanel.Children.Add(badgeSpeedLabel);
        badgeSpeedPanel.Children.Add(badgeSpeedSlider);
        void UpdateBadgeSpeedVisibility()
        {
            badgeSpeedPanel.Visibility = metadataBorderToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            // Recreate after the theme has applied the new badge style.
            Dispatcher.BeginInvoke(new Action(RefreshBadgeDemo));
        }
        void DisplayBadgeSpeed() => badgeSpeedLabel.Text = T("Badge animation duration") + " · " +
            badgeSpeedSlider.Value.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " s";
        var badgeSpeedTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        string? pendingBadgeDesign = null;
        double pendingBadgeDuration = 4;
        void SaveBadgeSpeed()
        {
            badgeSpeedTimer.Stop();
            if (pendingBadgeDesign is not string design) return;
            pendingBadgeDesign = null;
            string? error = ColorThemes.SaveEffect(design, "MetadataBadgeDuration", pendingBadgeDuration);
            if (error is not null) OptionsError(error);
        }
        badgeSpeedTimer.Tick += (_, _) => SaveBadgeSpeed();
        badgeSpeedSlider.ValueChanged += (_, _) =>
        {
            DisplayBadgeSpeed();
            if (updatingEffects) return;
            InfoBadgeAnimatedOutline.SetDuration(badgeSpeedSlider.Value);
            pendingBadgeDesign = effectDesign;
            pendingBadgeDuration = badgeSpeedSlider.Value;
            badgeSpeedTimer.Stop();
            badgeSpeedTimer.Start();
        };
        metadataBorderToggle.Checked += (_, _) => UpdateBadgeSpeedVisibility();
        metadataBorderToggle.Unchecked += (_, _) => UpdateBadgeSpeedVisibility();
        var vectorToggle = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Vector graphics"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("Show the decorative light curves and filmstrip across the application background.")
        };
        var vectorGlowToggle = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Frame and vector glow"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("Apply an accent-colored glow to outer frames and vector lines. The background glow also requires vector graphics.")
        };
        var staticGlossToggle = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Static gloss"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("Show stationary highlights on buttons, status bars and cards.")
        };
        var hoverGlossToggle = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Tile hover gloss"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("Animate a light reflection when hovering over module tiles.")
        };
        var stopGlossToggle = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Stop gloss when changing tiles"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("Stop the previous tile's reflection immediately when the pointer leaves it.")
        };
        var durationLabel = new TextBlock { Margin = new Thickness(0,10,0,0),
            ToolTip = T("Set the duration of the tile hover reflection in seconds. Higher values move more slowly.") };
        var durationSlider = new Slider
        {
            Style = (Style)FindResource("DdvtSlider"), Minimum = 0.7, Maximum = 4.0, TickFrequency = 0.1,
            SmallChange = 0.1, LargeChange = 0.1, IsSnapToTickEnabled = true, Margin = new Thickness(0,5,0,0),
            ToolTip = durationLabel.ToolTip
        };
        var durationTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(350)
        };
        void DisplayDuration() => durationLabel.Text = T("Hover gloss duration") + " · " +
            durationSlider.Value.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " s";
        void SaveDuration()
        {
            durationTimer.Stop();
            string? error = ColorThemes.SaveEffect(effectDesign, "TileHoverDuration", Math.Round(durationSlider.Value, 1));
            if (error is not null) { OptionsError(error); return; }
            ColorThemes.Apply(effectDesign);
        }
        var intensityControls = new Dictionary<string, Slider>();
        var hueControls = new Dictionary<string, Slider>();
        var intensityPanels = new Dictionary<ToggleButton, StackPanel>();
        var flushIntensities = new List<Action>();
        void AddTintLevel(ToggleButton toggle, string key, string label)
        {
            var panel = intensityPanels[toggle];
            string help = T("Adjust the effect tint brightness. Move left for darker shades or right toward neutral white. Zero uses the design accent.");
            var caption = new TextBlock { ToolTip = help, Margin = new Thickness(0,8,0,0) };
            var slider = new Slider
            {
                Style = (Style)FindResource("DdvtSlider"), Minimum = -100, Maximum = 100,
                TickFrequency = 1, SmallChange = 1, LargeChange = 10, IsSnapToTickEnabled = true,
                ToolTip = help, Margin = new Thickness(0,5,0,0)
            };
            hueControls[key] = slider;
            void Caption() => caption.Text = T(label) + $" · {slider.Value:0} %";
            Caption();
            panel.Children.Add(caption);
            panel.Children.Add(slider);
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            string? pendingDesign = null;
            int pendingValue = 0;
            void Flush()
            {
                timer.Stop();
                if (pendingDesign is not string design) return;
                pendingDesign = null;
                string? error = ColorThemes.SaveEffect(design, key, pendingValue);
                if (error is not null) { OptionsError(error); return; }
                ColorThemes.Apply(design);
            }
            flushIntensities.Add(Flush);
            timer.Tick += (_, _) => Flush();
            slider.ValueChanged += (_, _) =>
            {
                Caption();
                if (updatingEffects) return;
                pendingDesign = effectDesign;
                pendingValue = (int)slider.Value;
                timer.Stop();
                timer.Start();
            };
        }
        void AddIntensity(ToggleButton toggle, string key, string label, int maximum, int initial)
        {
            var panel = new StackPanel { Margin = new Thickness(0,5,0,10),
                Visibility = toggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed };
            var caption = new TextBlock { ToolTip = toggle.ToolTip };
            var slider = new Slider
            {
                Style = (Style)FindResource("DdvtSlider"), Minimum = 1, Maximum = maximum,
                TickFrequency = 1, SmallChange = 1, LargeChange = 1, IsSnapToTickEnabled = true,
                Value = initial, ToolTip = toggle.ToolTip, Margin = new Thickness(0,5,0,0)
            };
            intensityControls[key] = slider;
            void Caption() => caption.Text = T(label) + $" · {slider.Value:0} %";
            Caption();
            panel.Children.Add(caption);
            panel.Children.Add(slider);
            toggle.Checked += (_, _) => panel.Visibility = Visibility.Visible;
            toggle.Unchecked += (_, _) => panel.Visibility = Visibility.Collapsed;
            var timer = new System.Windows.Threading.DispatcherTimer
                { Interval = TimeSpan.FromMilliseconds(250) };
            string? pendingDesign = null;
            int pendingValue = initial;
            void Flush()
            {
                timer.Stop();
                if (pendingDesign is not string design) return;
                pendingDesign = null;
                string? error = ColorThemes.SaveEffect(design, key, pendingValue);
                if (error is not null) { OptionsError(error); return; }
                ColorThemes.Apply(design);
            }
            flushIntensities.Add(Flush);
            timer.Tick += (_, _) => Flush();
            slider.ValueChanged += (_, _) =>
            {
                Caption();
                if (updatingEffects) return;
                pendingDesign = effectDesign;
                pendingValue = (int)slider.Value;
                timer.Stop();
                timer.Start();
            };
            intensityPanels[toggle] = panel;
        }
        void UpdateEffects(string id)
        {
            SaveBadgeSpeed();
            foreach (var flush in flushIntensities) flush();
            if (durationTimer.IsEnabled) SaveDuration();
            effectDesign = id;
            var effects = ColorThemes.GetEffects(id);
            updatingEffects = true;
            try
            {
                metadataBorderToggle.IsChecked = effects.AnimatedMetadataBadgeBorder;
                badgeSpeedSlider.Value = effects.MetadataBadgeDuration;
                DisplayBadgeSpeed();
                UpdateBadgeSpeedVisibility();
                vectorToggle.IsChecked = effects.VectorGraphics;
                vectorGlowToggle.IsChecked = effects.VectorGlow;
                vectorGlowToggle.Visibility = Visibility.Visible;
                if (intensityControls.TryGetValue("VectorGlowIntensity", out var vectorSlider)) vectorSlider.Value = effects.VectorGlowIntensity;
                glassToggle.IsChecked = effects.GlassEffects;
                if (hueControls.TryGetValue("GlassTintLevel", out var glassHue)) glassHue.Value = effects.GlassTintLevel;
                if (hueControls.TryGetValue("GlossTintLevel", out var glossHue)) glossHue.Value = effects.GlossTintLevel;
                if (intensityControls.TryGetValue("GlassIntensity", out var glassSlider)) glassSlider.Value = effects.GlassIntensity;
                if (intensityControls.TryGetValue("StaticGlossIntensity", out var glossSlider)) glossSlider.Value = effects.StaticGlossIntensity;

                staticGlossToggle.IsChecked = effects.StaticGloss;
                hoverGlossToggle.IsChecked = effects.TileHoverGloss;
                stopGlossToggle.IsChecked = effects.TileHoverStopOnLeave;
                durationSlider.Value = effects.TileHoverDuration;
                DisplayDuration();
            }
            finally { updatingEffects = false; }
        }
        void BindEffect(ToggleButton toggle, string key)
        {
            void Changed(bool enabled)
            {
                if (updatingEffects) return;
                string? error = ColorThemes.SaveEffect(effectDesign, key, enabled);
                if (error is not null) { OptionsError(error); UpdateEffects(effectDesign); return; }
                ColorThemes.Apply(effectDesign);
            }
            toggle.Checked += (_, _) => Changed(true);
            toggle.Unchecked += (_, _) => Changed(false);
            group.Children.Add(toggle);
        }
        UpdateEffects(effectDesign);
        BindEffect(metadataBorderToggle, "AnimatedMetadataBadgeBorder");
        group.Children.Add(badgeSpeedPanel);
        group.Children.Add(badgeDemo);
        BindEffect(glassToggle, "GlassEffects");
        AddIntensity(glassToggle, "GlassIntensity", "Glass intensity", 100, ColorThemes.GetEffects(effectDesign).GlassIntensity);
        AddTintLevel(glassToggle, "GlassTintLevel", "Glass tint brightness");
        BindEffect(staticGlossToggle, "StaticGloss");
        AddIntensity(staticGlossToggle, "StaticGlossIntensity", "Static gloss intensity", 100, ColorThemes.GetEffects(effectDesign).StaticGlossIntensity);
        AddTintLevel(staticGlossToggle, "GlossTintLevel", "Gloss tint brightness");
        UpdateEffects(effectDesign);


        BindEffect(vectorToggle, "VectorGraphics");
        BindEffect(vectorGlowToggle, "VectorGlow");
        AddIntensity(vectorGlowToggle, "VectorGlowIntensity", "Frame and vector glow intensity", 100, ColorThemes.GetEffects(effectDesign).VectorGlowIntensity);
        void UpdateVectorGlowVisibility()
        {
            vectorGlowToggle.Visibility = Visibility.Visible;
            if (intensityPanels.TryGetValue(vectorGlowToggle, out var panel))
                panel.Visibility = vectorGlowToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }
        vectorToggle.Checked += (_, _) => UpdateVectorGlowVisibility();
        vectorToggle.Unchecked += (_, _) => UpdateVectorGlowVisibility();
        vectorGlowToggle.Checked += (_, _) => UpdateVectorGlowVisibility();
        vectorGlowToggle.Unchecked += (_, _) => UpdateVectorGlowVisibility();
        UpdateVectorGlowVisibility();
        BindEffect(hoverGlossToggle, "TileHoverGloss");
        BindEffect(stopGlossToggle, "TileHoverStopOnLeave");
        group.Children.Add(durationLabel);
        group.Children.Add(durationSlider);
        durationTimer.Tick += (_, _) => SaveDuration();
        durationSlider.ValueChanged += (_, _) =>
        {
            DisplayDuration();
            if (updatingEffects) return;
            durationTimer.Stop();
            durationTimer.Start();
        };
        var shadowPanel = new StackPanel { Margin = new Thickness(0,10,0,10) };
        string shadowHelp = T("Adjust the shadow applied to application text. Glow uses the active design accent color.");
        shadowPanel.Children.Add(new TextBlock { Text = T("Text shadow"), ToolTip = shadowHelp });
        var shadowSlider = new Slider { Minimum = 0, Maximum = 3, TickFrequency = 1, IsSnapToTickEnabled = true,
            SmallChange = 1, LargeChange = 1, ToolTip = shadowHelp, Margin = new Thickness(0,5,0,0),
            Value = ColorThemes.GetTextShadow(Read("ColorTheme", "Standard")) };
        shadowPanel.Children.Add(shadowSlider);
        var shadowLabels = new UniformGrid { Rows = 1, Columns = 4 };
        foreach (string label in new[] { "None", "Subtle", "Strong", "Glow" })
            shadowLabels.Children.Add(new TextBlock { Text = T(label), TextAlignment = TextAlignment.Center });
        shadowPanel.Children.Add(shadowLabels);
        string selectedShadowDesign = Read("ColorTheme", "Standard");
        bool updatingShadow = false;
        shadowSlider.ValueChanged += (_, e) =>
        {
            if (updatingShadow) return;
            int level = (int)e.NewValue;
            string? error = ColorThemes.SaveTextShadow(selectedShadowDesign, level);
            if (error is not null) { OptionsError(error); return; }
            TextShadowSettings.Apply(level);
        };
        group.Children.Add(shadowPanel);
        var colorTheme = new ComboBox
        {
            Style = (Style)FindResource("DdvtComboBox"),
            Margin = new Thickness(0,10,0,0),
            ToolTip = T("Choose the application color design.")
        };
        bool populatingTheme = false;
        void PopulateThemes(string? selected)
        {
            populatingTheme = true;
            try
            {
                colorTheme.Items.Clear();
                string normalized = ColorThemes.Normalize(selected);
                foreach (var (id, label) in ColorThemes.All)
                {
                    var item = new ComboBoxItem { Content = id == "Standard" ? T(label) : label, Tag = id };
                    colorTheme.Items.Add(item);
                    if (id == normalized) colorTheme.SelectedItem = item;
                }
            }
            finally { populatingTheme = false; }
        }
        PopulateThemes(Read("ColorTheme", "Standard"));
        colorTheme.DropDownOpened += (_, _) => PopulateThemes((colorTheme.SelectedItem as ComboBoxItem)?.Tag as string);
        colorTheme.SelectionChanged += (_, _) =>
        {
            if (populatingTheme || colorTheme.SelectedItem is not ComboBoxItem { Tag: string id }) return;
            selectedShadowDesign = id;
            UpdateEffects(id);
            updatingShadow = true;
            try { shadowSlider.Value = ColorThemes.GetTextShadow(id); }
            finally { updatingShadow = false; }
            ColorThemes.Apply(id);
            TextShadowSettings.Apply(ColorThemes.GetTextShadow(id));
            SaveOption("ColorTheme", id);
            ApplyDesignVisuals();
            MainWordmark.InvalidateVisual();
        };
        group.Children.Add(new TextBlock { Text = T("Design"), Style = (Style)FindResource("DdvtOptionGroupTitle"), Margin = new Thickness(0,20,0,0) });
        group.Children.Add(colorTheme);
        var automaticUiScaling = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Automatic UI scaling"),
            IsChecked = bool.TryParse(Read("AutomaticUiScaling", "False"), out bool scalingEnabled) && scalingEnabled,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("Scale the interface to the available screen area. When disabled, Windows DPI scaling remains active.")
        };
        BindOptionToggle(automaticUiScaling, "AutomaticUiScaling");
        automaticUiScaling.Checked += (_, _) => DdvtDisplayScaling.SetEnabled(true);
        automaticUiScaling.Unchecked += (_, _) => DdvtDisplayScaling.SetEnabled(false);
        group.Children.Add(automaticUiScaling);
        var resizeContentScaling = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Scale content when resizing windows"),
            IsChecked = bool.TryParse(Read("ResizeContentScaling", "True"), out bool resizeEnabled) ? resizeEnabled : true,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("Scale text, buttons and badges when a window is resized. When disabled, content keeps its size. Windows DPI scaling remains active.")
        };
        BindOptionToggle(resizeContentScaling, "ResizeContentScaling");
        resizeContentScaling.Checked += (_, _) => DdvtDisplayScaling.SetResizeScaling(true);
        resizeContentScaling.Unchecked += (_, _) => DdvtDisplayScaling.SetResizeScaling(false);
        group.Children.Add(resizeContentScaling);
        var resetWindowSizes = new Button
        {
            Content = T("Reset window sizes"), Margin = new Thickness(5),
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = T("Clear saved window sizes and positions. Defaults will be used the next time windows are opened.")
        };
        resetWindowSizes.Click += (_, _) =>
        {
            string? error = AdaptiveWindowSizing.ResetSavedLayouts();
            if (error is not null) OptionsError(error);
        };
        group.Children.Add(resetWindowSizes);
        var saveDesign = new Button
        {
            Content = DdvtActionIcons.Save(), Style = (Style)FindResource("DdvtIconButton"),
            ToolTip = T("Save current design as JSON")
        };
        saveDesign.Click += (_, _) =>
        {
            foreach (var flush in flushIntensities) flush();
            if (durationTimer.IsEnabled) SaveDuration();
            try
            {
                string directory = ColorThemes.DesignsDirectory;
                Directory.CreateDirectory(directory);
                string baseName = T("Design (copy)");
                string suggested = baseName;
                for (int n = 2; File.Exists(Path.Combine(directory, suggested + ".json")) ||
                     ColorThemes.All.Any(d => string.Equals(d.Id, suggested, StringComparison.OrdinalIgnoreCase)); n++)
                    suggested = baseName + " " + n;
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = T("Save design to file …"), InitialDirectory = directory,
                    FileName = suggested + ".json", DefaultExt = ".json",
                    Filter = T("JSON files") + "|*.json", AddExtension = true, OverwritePrompt = false
                };
                if (dialog.ShowDialog(this) != true) return;
                bool overwrite = File.Exists(dialog.FileName);
                if (overwrite && !ToolMessageDialog.Show(this,
                    T("The output already exists: {0}", dialog.FileName), T("Overwrite"),
                    ToolMessageKind.Question, ToolMessageButtons.YesNo, overwrite: true)) return;
                string? error = ColorThemes.SaveDesignCopy(effectDesign, dialog.FileName, overwrite);
                if (error is not null) { OptionsError(error); return; }
                PopulateThemes(effectDesign);
                ToolMessageDialog.Show(this, T("Design saved to {0}.", dialog.FileName), T("Design"), ToolMessageKind.Information);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { OptionsError(ex.Message); }
        };
        System.Windows.Automation.AutomationProperties.SetName(saveDesign, T("Save current design as JSON"));
        var resetDesign = new Button
        {
            Content = DdvtActionIcons.Reset(), Style = (Style)FindResource("DdvtIconButton"),
            ToolTip = T("Reset current design to default values"), Margin = new Thickness(10,0,0,0)
        };
        System.Windows.Automation.AutomationProperties.SetName(resetDesign, T("Reset current design to default values"));
        resetDesign.Click += (_, _) =>
        {
            if (!ToolMessageDialog.Show(this, T("The current design will be replaced with the default values. Continue?"),
                T("Design"), ToolMessageKind.Question, ToolMessageButtons.YesNo)) return;
            foreach (var flush in flushIntensities) flush();
            if (durationTimer.IsEnabled) SaveDuration();
            string? error = ColorThemes.ResetDesign(effectDesign);
            if (error is not null) { OptionsError(error); return; }
            UpdateEffects(effectDesign);
            updatingShadow = true;
            try { shadowSlider.Value = ColorThemes.GetTextShadow(effectDesign); }
            finally { updatingShadow = false; }
            ColorThemes.Apply(effectDesign);
            ApplyDesignVisuals();
            MainWordmark.InvalidateVisual();
        };
        var designActions = new StackPanel { Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,0,0,10) };
        designActions.Children.Add(saveDesign);
        designActions.Children.Add(resetDesign);
        group.Children.Add(designActions);
        group.Children.Add(new DesignPreviewControl());
        var effectsPanel = new StackPanel();
        var effectsFrame = new Border
        {
            Style = (Style)FindResource("DdvtModuleSection"),
            Child = effectsPanel,
            Margin = new Thickness(0,20,0,0)
        };
        group.Children.Add(effectsFrame);
        effectsPanel.Children.Add(new TextBlock
        {
            Text = T("Effects"), Style = (Style)FindResource("DdvtOptionGroupTitle")
        });
        foreach (var control in new UIElement[] { metadataBorderToggle, badgeSpeedPanel, badgeDemo, glassToggle,
            staticGlossToggle, vectorToggle, vectorGlowToggle, hoverGlossToggle, stopGlossToggle,
            durationLabel, durationSlider, shadowPanel })
        {
            group.Children.Remove(control);
            if (control == metadataBorderToggle) OptionGroup(effectsPanel, "Badges");
            if (control == glassToggle) OptionGroup(effectsPanel, "Glass and graphics");
            if (control == hoverGlossToggle) OptionGroup(effectsPanel, "Gloss");
            if (control == shadowPanel) OptionGroup(effectsPanel, "Text shadow");
            effectsPanel.Children.Add(control);
            if (control is ToggleButton toggle && intensityPanels.TryGetValue(toggle, out var intensity))
                effectsPanel.Children.Add(intensity);
        }
        Heading("Windows functions", "Manage Windows Explorer context menus and application shortcuts.");
        void AddWindowsSwitch(string label, string help, Func<bool> read, Action<bool> write)
        {
            var toggle = new ToggleButton
            {
                Style = (Style)FindResource("Rocker"), Content = T(label), ToolTip = T(help),
                IsChecked = read(), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0)
            };
            bool updating = false;
            void Change(bool enabled)
            {
                if (updating) return;
                try { write(enabled); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or System.Runtime.InteropServices.COMException or System.Reflection.TargetInvocationException)
                {
                    updating = true;
                    try { toggle.IsChecked = read(); }
                    finally { updating = false; }
                    ToolMessageDialog.Show(this, T("Unable to update Windows functions.") + "\n" + ex.Message, T("Options"), ToolMessageKind.Error);
                }
            }
            toggle.Checked += (_, _) => Change(true);
            toggle.Unchecked += (_, _) => Change(false);
            group.Children.Add(toggle);
        }
        OptionGroup(group, "Windows Explorer");
        AddWindowsSwitch("Explorer context menu", "Add DDVT module commands to the Windows Explorer context menu.",
            WindowsIntegration.ShellEnabled, WindowsIntegration.SetShellEnabled);
        OptionGroup(group, "Shortcuts");
        AddWindowsSwitch("Desktop and Start menu shortcuts", "Create DDVT-Toolset shortcuts on the desktop and in the Start menu.",
            WindowsIntegration.ShortcutsEnabled, WindowsIntegration.SetShortcutsEnabled);
        AddWindowsSwitch("Send to DDVT-Toolset", "Add DDVT-Toolset to the Windows Explorer Send to menu so selected files can be opened in DDVT.",
            WindowsIntegration.SendToEnabled, WindowsIntegration.SetSendToEnabled);
        Heading("Extra functions", "Configure additional DDVT functions.");
        OptionGroup(group, "DDVT updates");
        var ddvtUpdatePrompt = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("DDVT update prompt at startup"),
            IsChecked = !bool.TryParse(Read("DdvtUpdatePrompt", "True"), out bool prompt) || prompt,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("Show a confirmation dialog when a DDVT update is available at startup. When disabled, the logo indicator still pulses and opens the dialog on click.")
        };
        BindOptionToggle(ddvtUpdatePrompt, "DdvtUpdatePrompt");
        group.Children.Add(ddvtUpdatePrompt);
        Heading("Diagnostics", "Configure diagnostic output in the session log.");
        OptionGroup(group, "Logs");
        var debug = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Content = T("Detailed debug logging"),
            IsChecked = bool.TryParse(Read("DebugLogging", "False"), out bool enabled) && enabled,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0,10,0,0),
            ToolTip = T("Include detailed tool output and diagnostic information in the session log. Logs may contain file paths and grow large.")
        };
        BindOptionToggle(debug, "DebugLogging");
        group.Children.Add(debug);
        AddSessionSettingsControls(processingGroup, data);
        var rememberSettings = processingGroup.Children[processingGroup.Children.Count - 1];
        processingGroup.Children.Remove(rememberSettings);
        processingGroup.Children.Insert(processingGroup.Children.IndexOf(tunnel) + 1, rememberSettings);
        var defaults = new Button
        {
            Content = T("Default"), Margin = new Thickness(0,10,0,0),
            ToolTip = T("Delete settings and restore application defaults.")
        };
        defaults.Click += (_, _) => RestoreDdvtDefaults();
        DockPanel.SetDock(defaults, Dock.Bottom);
        navDock.Children.Add(defaults);
        // Frame each heading together with its associated controls.
        var optionTitleStyle = (Style)FindResource("DdvtOptionGroupTitle");
        Border OptionSection(TextBlock title, UIElement content)
        {
            title.Margin = new Thickness(0);
            var section = new StackPanel();
            section.Children.Add(title);
            section.Children.Add(content);
            return new Border { Style = (Style)FindResource("DdvtModuleSection"), Child = section };
        }
        TextBlock OptionTitle(string label) => new() { Text = T(label), Style = optionTitleStyle };
        foreach (var (_, page, label) in categories)
        {
            if (page.Child is not StackPanel body) continue;
            page.Child = null;
            page.Style = null;
            page.Padding = new Thickness(0);
            page.Margin = new Thickness(0);
            if (label == "Tools")
            {
                page.Child = OptionSection(OptionTitle(label), body);
                continue;
            }
            var children = body.Children.Cast<UIElement>().ToArray();
            body.Children.Clear();
            TextBlock? title = null;
            var content = new StackPanel();
            void FinishSection()
            {
                if (title is null && content.Children.Count == 0) return;
                body.Children.Add(OptionSection(title ?? OptionTitle(label), content));
                title = null;
                content = new StackPanel();
            }
            foreach (var child in children)
            {
                if (child is TextBlock heading && ReferenceEquals(heading.Style, optionTitleStyle))
                {
                    FinishSection();
                    title = heading;
                }
                else content.Children.Add(child);
            }
            FinishSection();
            page.Child = body;
        }
        NormalizeOptionsSpacing(layout);
        RefreshOptionsUpdateDots();
        _ = RefreshMissingToolIndicatorsAsync();
        _selectOptionsCategory = label =>
        {
            var entry = categories.FirstOrDefault(c => c.Label == label);
            if (entry.Page is not null) SelectCategory(entry.Page, entry.Label);
        };
        var selectedCategory = categories.FirstOrDefault(c => c.Label == _selectedOptionsCategory);
        if (selectedCategory.Page is not null) SelectCategory(selectedCategory.Page, _selectedOptionsCategory);
        else if (categories.Count > 0) SelectCategory(categories[0].Page, "Folders");
    }

    private static void NormalizeOptionsSpacing(FrameworkElement element)
    {
        static void SetChildSpacing(FrameworkElement child)
        {
            // Layout panels only arrange their children. Give visible controls
            // and frames the shared five-DIP margin.
            child.Margin = child is Panel ? new Thickness(0) : new Thickness(5);
            NormalizeOptionsSpacing(child);
        }

        if (element is Border border)
        {
            border.Padding = new Thickness(5);
            if (border.Child is FrameworkElement child) SetChildSpacing(child);
        }
        else if (element is Panel panel)
        {
            foreach (UIElement child in panel.Children)
                if (child is FrameworkElement frameworkChild) SetChildSpacing(frameworkChild);
        }
    }

    private void RestoreDdvtDefaults()
    {
        if (_activeOperationCount != 0) return;
        bool confirmed = ToolMessageDialog.Show(this,
            T("Restore all DDVT options to their original values and delete the settings file?"),
            T("Default"), ToolMessageKind.Question, ToolMessageButtons.YesNo);
        if (!confirmed) return;
        string? error = AppSettings.Reset();
        if (error is not null) { OptionsError(error); return; }
        string? executable = Environment.ProcessPath;
        if (executable is null) { OptionsError(T("Unable to save settings.")); return; }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable) { UseShellExecute = true });
            Close();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            OptionsError(ex.Message);
        }
    }

    private void BindOptionToggle(ToggleButton toggle, string key)
    {
        toggle.Checked += (_, _) => SaveOption(key, true);
        toggle.Unchecked += (_, _) => SaveOption(key, false);
    }

    private void SaveOption<TValue>(string key, TValue value)
    {
        var error = AppSettings.SaveModuleValue("Options", key, value);
        if (error == null)
        {
            if (key == "DebugLogging" && value is bool enabled)
            {
                ProcessingSettings.DebugLogging = enabled;
                UpdateToolConsoleVisibility();
                if (enabled) DDVT.Toolset.Core.Analysis.AnalysisDebugLog.MarkSessionDebug();
            }
            _optionsSaveError = false;
            return;
        }
        if (_optionsSaveError) return;
        _optionsSaveError = true;
        OptionsError(error);
    }
    private void OptionsError(string error) =>
        ToolMessageDialog.Show(this, T("Unable to save settings.") + "\n" + error, T("Options"), ToolMessageKind.Error);

}






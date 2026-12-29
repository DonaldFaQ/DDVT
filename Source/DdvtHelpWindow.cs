using System.Windows;
using System.Windows.Controls;
using static DDVT.Toolset.Core.Settings.LanguageCatalog;

namespace DDVT.Toolset;

internal sealed record HelpPage(string Key, string Label, string Heading, (string Title, string[] Text)[] Sections);

internal sealed class DdvtHelpWindow : Window
{
    internal DdvtHelpWindow(Window owner, string selectedModule, string? glossaryTerm = null)
    {
        Owner = owner;
        Title = "DDVT-Toolset — " + T("DDVT help");
        AdaptiveWindowSizing.Initialize(this);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "TextMain");
        var root = new DockPanel { Margin = new Thickness(10) };
        var close = new Button { Content = T("Close"), MinWidth = 110, Height = 40, IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,10,0,0) };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Bottom); root.Children.Add(close);
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var navigation = new ListBox { BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top };
        navigation.SetResourceReference(Control.ForegroundProperty, "TextMain");
        ScrollViewer.SetHorizontalScrollBarVisibility(navigation, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(navigation, ScrollBarVisibility.Auto);
        var navItemStyle = new Style(typeof(ListBoxItem));
        navItemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 7, 10, 7)));
        navItemStyle.Setters.Add(new Setter(Control.MarginProperty, new Thickness(5)));
        navItemStyle.Setters.Add(new Setter(Control.ForegroundProperty, Application.Current.FindResource("TextMain")));
        navItemStyle.Setters.Add(new Setter(CursorProperty, System.Windows.Input.Cursors.Hand));
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, Application.Current.FindResource("HoverSurface")));
        selected.Setters.Add(new Setter(Control.ForegroundProperty, Application.Current.FindResource("HeadingText")));
        navItemStyle.Triggers.Add(selected);
        navigation.ItemContainerStyle = navItemStyle;
        var navFrame = new Border { Child = navigation, Margin = new Thickness(5), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10) };
        navFrame.SetResourceReference(Border.BackgroundProperty, "Panel");
        navFrame.SetResourceReference(Border.BorderBrushProperty, "AccentDark");
        layout.Children.Add(navFrame);
        var contentHost = new Border { Margin = new Thickness(5), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(10) };
        contentHost.SetResourceReference(Border.BackgroundProperty, "Bg");
        contentHost.SetResourceReference(Border.BorderBrushProperty, "AccentDark");
        Grid.SetColumn(contentHost, 1);
        layout.Children.Add(contentHost);
        var pageViews = new List<FrameworkElement>();
        var pageKeys = new List<string>();
        HelpPage[] pages =
        [
            new HelpPage("Home", "Welcome", "Getting started", [( "Getting started", new[] { "Choose a source video on the welcome page or open a module directly. The shared source remains available when you switch modules." } )]),
            new HelpPage("Hybrid", "Hybrid", "How pair assignment works", HybridPairHelp.Sections),
            new HelpPage("PairAssignment", "Pair assignment", "How pair assignment works", HybridPairHelp.Sections),
            new HelpPage("Demuxer", "Demuxer", "Extract streams", [( "Extract streams", new[] { "Select the source video and the streams to extract. Choose an output location and start the extraction. Available streams depend on the source analysis." } )]),
            new HelpPage("Injector", "Injector", "Inject metadata", [( "Inject metadata", new[] { "Select the source video and the Dolby Vision or HDR10+ metadata to inject. Enable the required options, check the output path and start processing." } )]),
            new HelpPage("Remover", "Remover", "Remove metadata", [( "Remove metadata", new[] { "Choose a video or folder and select which Dolby Vision or HDR10+ metadata to remove. Set the destination before starting." } )]),
            new HelpPage("MKVtoMP4", "MKV to MP4", "Convert containers", [( "Convert containers", new[] { "Choose MKV files or a folder, select the output location and start the MP4 conversion. Review the available options before processing." } )]),
            new HelpPage("Generator", "Generator", "Generate metadata", [( "Generate metadata", new[] { "Select a PQ source video and choose the metadata format to generate. Configure the available generation options and set the output destination." } )]),
            new HelpPage("MediaInfo", "MediaInfo", "Inspect media", [( "Inspect media", new[] { "Select a video to view its media information. Use Active Area and Scene Cut Analysis when you need border measurements or scene alignment." } )]),
            new HelpPage("L5Editor", "L5 Editor", "L5 and scene offset editor", L5EditorHelp.Sections),
            new HelpPage("Glossary", "Glossary", "Technical glossary", []),
            new HelpPage("Options", "Options", "Configure DDVT", [( "Configure DDVT", new[] { "Choose a category to adjust processing, design and Windows integration. The default button restores the original settings after confirmation." } )]),
            new HelpPage("Logs", "Logs", "Review reports", [( "Review reports", new[] { "Open a log to review a session or operation. The context menu lets you copy the file or its contents." } )]),
            new HelpPage("About", "About", "Project information", [( "Project information", new[] { "The About window shows project information and provides access to the license." } )])
        ];
        foreach (var page in pages)
        {
            if (page.Key == "Glossary")
            {
                navigation.Items.Add(T(page.Label));
                pageKeys.Add(page.Key);
                pageViews.Add(GlossaryHelp.CreateView(glossaryTerm));
                continue;
            }
            var content = new StackPanel { Margin = new Thickness(10) };
            var title = new TextBlock { Text = T(page.Heading), FontSize = 23, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0,0,0,10), TextWrapping = TextWrapping.Wrap };
            title.SetResourceReference(TextBlock.ForegroundProperty, "HeadingText");
            content.Children.Add(title);
            if (page.Key == "L5Editor") content.Children.Add(L5EditorHelp.CreateWindowMap());
            foreach (var section in page.Sections.Concat(BeginnerHelp.For(page.Key)).Concat(ModuleOptionHelp.For(page.Key)))
            {
                var body = new StackPanel();
                var label = new TextBlock { Text = T(section.Title), Margin = new Thickness(0,0,0,5) };
                label.SetResourceReference(FrameworkElement.StyleProperty, "DdvtOptionGroupTitle");
                body.Children.Add(label);
                foreach (string paragraph in section.Text)
                {
                    var text = new TextBlock { Text = T(paragraph), TextWrapping = TextWrapping.Wrap,
                        FontSize = 15, LineHeight = 22, Margin = new Thickness(0,5,0,0) };
                    text.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
                    body.Children.Add(text);
                }
                var frame = new Border { Child = body };
                frame.SetResourceReference(FrameworkElement.StyleProperty, "DdvtModuleSection");
                body.Margin = new Thickness(0);
                content.Children.Add(frame);
            }
            var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            scroll.SetResourceReference(FrameworkElement.StyleProperty, "DdvtReportScrollViewer");
            navigation.Items.Add(T(page.Label));
            pageKeys.Add(page.Key);
            pageViews.Add(scroll);
        }
        navigation.SelectionChanged += (_, _) =>
        {
            if (navigation.SelectedIndex >= 0)
                contentHost.Child = pageViews[navigation.SelectedIndex];
        };
        int selectedIndex = pageKeys.IndexOf(selectedModule);
        navigation.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
        root.Children.Add(layout);
        Content = root;
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void EnableDarkTitleBar()
    {
        try
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            int dark = 1;
            _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    internal static void Show(Window owner, string module) => new DdvtHelpWindow(owner, module).ShowDialog();
    internal static void ShowGlossary(Window owner, string term) =>
        new DdvtHelpWindow(owner, "Glossary", term).ShowDialog();
}

internal static class HybridPairHelp
{
    internal static void Show(Window owner) => DdvtHelpWindow.Show(owner, "Hybrid");
    internal static (string Title, string[] Text)[] Sections =>
    [
( "1. Automatic assignment", new[] { "The tool first compares similar file names, then season and episode tags such as S01E01. If no match is found, it compares duration and uses file size to break ties. Different episode tags prevent a match." } ),
        ( "2. Understand the two videos", new[] { "The source video is the carrier for the output. The metadata source video supplies Dolby Vision or HDR10+ metadata. Dolby Vision Profile 5 can only be used as a metadata source. A pair contains at most two videos.",
            "A source with HDR10+ can also form a valid single-file pair. Processing can convert its HDR10+ metadata to Dolby Vision. The single-file setting in Options controls automatic inclusion." } ),
        ( "3. Move and correct files", new[] { "Drag a video by its row to a compatible slot. A highlighted destination shows where it can be dropped. Drop it on New pair to create a pair, or move it to Unassigned files. The other video stays in its pair. An invalid drop returns the video to its original position.",
            "Use the right-click menu to copy or paste a video into a compatible slot. Unassigned files are ignored during processing." } ),
        ( "4. Analyze and confirm", new[] { "Active Area analysis measures video borders for all pairs. Scene Cut Analysis compares metadata scene changes with the source video to estimate frame delay. Scene Cut Analysis is optional; check the warning if it was not confirmed." } ),
        ( "5. Buttons and controls", new[] { "Reset — Restore the automatic assignment.",
            "Trash — Move this video to Unassigned files. It does not delete the file from disk.",
            "Discard invalid pairs — Move videos from invalid pairs to Unassigned files.",
            "Add / remove single-file pairs — Add all eligible HDR10+ single files or return them to Unassigned files.",
            "Use measured values — Restore the measured Active Area or frame delay after manual edits. Use the arrows or mouse wheel to adjust numeric fields.",
            "Pair settings arrow — Expand HDR10+ and Dolby Vision choices for this pair. Global rules uses the module settings. A specific choice overrides the global rules for this pair.",
            "Pair title — Open the source video in the RPU L5 Editor when available.",
            "Cancel — Stop the current analysis. Completed measurements remain cached so you can resume with missing results.",
            "Apply pairs — Confirm the marked valid pairs and return to Hybrid. Invalid marked pairs block confirmation." } )
    ];
}


internal static class BeginnerHelp
{
    private static readonly Dictionary<string, (string Title, string[] Text)[]> Guides = new()
    {
        ["Home"] = [ ( "Choose a source", new[] { "Use File to select a video, or drag a video into the source field. The selected path appears in the field. The trash button clears this input.", "Open a tile to start a workflow. For example, choose MediaInfo to inspect a file before deciding whether to use Hybrid or Injector." } ) ],
        ["Demuxer"] = [ ( "Extract a stream", new[] { "A container such as MKV holds video, audio and metadata. Demuxing saves selected streams as separate files. Start by choosing the source video and wait for its analysis.", "Enable the streams you need, for example BL for the base video or RPU for Dolby Vision metadata. EL is the enhancement layer when present. Select an output location and start. Available choices depend on the file." } ) ],
        ["Injector"] = [ ( "Inject step by step", new[] { "Choose the video that should carry the finished metadata. Then select the Dolby Vision RPU or HDR10+ JSON file for the corresponding option. Check the detected badges to see what the tool found.", "Enable only the edits you need. For example, use the Active Area controls to change borders or Frame Delay to shift metadata by whole frames. Verify the output path before starting." } ) ],
        ["Remover"] = [ ( "Remove selected metadata", new[] { "Select a source file or a folder of videos. Turn on the metadata types you want to remove, such as Dolby Vision or HDR10+. Review the output location before starting.", "Example: To remove Dolby Vision while keeping HDR10+, select only Dolby Vision for removal. Check the detected formats and the resulting file after processing." } ) ],
        ["MKVtoMP4"] = [ ( "Convert an MKV", new[] { "Select an MKV file or a folder. The container is the file wrapper around video, audio and other streams. This operation creates an MP4 container from the selected input.", "Review the available options and destination, then start. For a folder, check the batch results afterward to see which files were completed or skipped." } ) ],
        ["Generator"] = [ ( "Generate metadata", new[] { "Choose a PQ source video. Select RPU for Dolby Vision or HDR10+ in the format selector. The available settings change with the selected format.", "Review the analysis and output options. Choose a destination and start generation. A plot or additional metadata output can be selected when the corresponding option is available." } ) ],
        ["MediaInfo"] = [ ( "Read the report", new[] { "Select or drop a video and wait for the report. Video describes the picture stream, Audio lists sound tracks, and the metadata sections show formats detected in the file.", "Use the compact-view button to focus on the report. Press it again to restore the previous window size. Scroll horizontally for long lines.", "Active Area measures picture borders. Scenecuts compares scene changes to help determine a frame delay. These analyses need the corresponding video and metadata to be available." } ) ],
        ["Options"] = [ ( "Change a setting", new[] { "Select a category in the left list. Read the tooltip by resting the pointer on a switch. Changes affect the corresponding feature the next time it is used.", "For design, choose a preset and check the preview. For processing, review the explanations before changing performance or batch settings. The Default button asks for confirmation before resetting settings." } ) ],
        ["Logs"] = [ ( "Find a session", new[] { "Open Logs and select a report from the list. Read the operation name and time to identify the session. Batch reports also show individual pair results and skipped operations.", "Right-click a log for copying the file or its text. Crashlog entries identify a tool crash. Include the relevant log when reporting a problem." } ) ],
        ["About"] = [ ( "Project and license", new[] { "The About window shows information about DDVT. Open the license link to read the GNU license. Use the project link in the navigation to visit the repository." } ) ],
        ["Hybrid"] = [ ( "Example: two releases", new[] { "Suppose you have Movie.HDR.mkv and Movie.DV.mkv. Put the HDR video in Source video and the DV video in Metadata source video. Check that both are the same cut and have compatible duration before processing.", "A green pair frame indicates a valid assignment. An orange frame means something is missing or incompatible. Hover over the setting arrow to read its explanation. Select files for processing in the Hybrid batch list." } ) ]
    };
    internal static IEnumerable<(string Title, string[] Text)> For(string module) =>
        Guides.TryGetValue(module, out var sections) ? sections : [];
}

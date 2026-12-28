using System.Windows;
using System.Windows.Controls;
using static DDVT.Toolset.Core.Settings.LanguageCatalog;

namespace DDVT.Toolset;

internal static class L5EditorHelp
{
    internal static (string Title, string[] Text)[] Sections =>
    [
        ("Purpose and workflow", [
            "The L5 Editor lets you inspect picture borders, compare frames and determine a metadata offset. In Hybrid, monitor 1 is the source to be processed and monitor 2 can provide reference metadata. In Injector, the picture comes from the source video and the metadata inputs supply the scene cuts.",
            "Open the editor from the video preview. Check the detected dimensions and format badges, inspect the picture, then adjust Active Area or compare scene cuts. Applying changes requires the corresponding metadata input and the available editing action.",
            "The single-monitor view shows one picture. In the two-monitor view, each source has its own frame position and progress bar. Grey hatched Cropped Area regions are generated display space outside the picture." ]),
        ("Window map and preview controls", [
            "1 · Format badges: identify detected formats, resolution and frame information above the picture. The displayed badges depend on the source.",
            "2 · Screenshot: save the current picture with its overlay. In two-monitor mode both views can be captured. The screenshot comparison control selects a set of frames using brightness and contrast; its count is configured in Options.",
            "3 · Frame controls: enter a frame number and press Enter, drag the slider, or use the outward arrows to step one frame backward or forward. The scale marks positions in frames.",
            "4 · Lock: close it to move both monitors while retaining the configured delay. Open it to navigate independently. Scene-cut arrow buttons explicitly move only their target monitor and ignore the lock." ]),
        ("Active Area and delay", [
            "5 · Top, Bottom, Left and Right are border sizes in pixels. They describe the active picture in the RPU. Change the values directly or use the numeric controls. The preview distinguishes measured video borders from the target values.",
            "6 · Delay is monitor 1 minus monitor 2. If monitor 1 is at frame 100 and monitor 2 at 1100, the delay is -1000 frames. Reversing the positions gives +1000 frames. The display also shows milliseconds when timing is available.",
            "In the single-monitor scene view, an editable delay shifts the selected scene cut by that number of frames. Use the mouse wheel or type a value and press Enter.",
            "7 · Apply to RPU transfers the edited values to the selected RPU workflow. The tooltip explains the current action. When compatible sources are available outside Hybrid, Send to Hybrid can transfer both videos, Active Area and delay. The Hybrid script itself hides this handoff." ]),
        ("Toolbar buttons", [
            "8 · Zoom reset returns the preview to its normal scale. The eye toggles video border labels. The reset arrow restores the detected video borders. Rescan video preview starts a new preview scan.",
            "9 · Dolby Vision reads RPU scene cuts. The HDR10+ symbol reads HDR10+ scene cuts when that metadata is available. Both buttons can appear when both formats are present. In Injector, the RPU and HDR10+ JSON inputs are used for their respective lists.",
            "The comparison switch enables screenshot comparison. Available controls vary with the mode and detected source. During an operation, the progress bar shows its measured progress when available." ]),
        ("Scene cuts and comparison", [
            "Open the RPU or HDR10+ scene-cut list using the corresponding button. If both lists are available, HDR10+ appears on the left and RPU on the right. Click a frame to navigate to its scene cut.",
            "In two-monitor mode, a closed lock retains the delay when navigating from either list. The individual left and right arrows copy the listed frame to the indicated monitor independently of the lock.",
            "When different files have comparable metadata, matching RPU lists are compared first, then matching HDR10+ lists. If only different formats are available, RPU and HDR10+ can be compared. Unused lists remain neutral. Matching cuts are green, differing cuts yellow or orange, and the selected frame blue.",
            "Automatic analysis checks up to five usable reference cuts near the beginning and five near the end. FFmpeg searches around those cuts and expands the search radius if needed. A constant delay requires sufficient, consistent matches on both sides." ]),
        ("Measurement points", [
            "Mark a frame in each monitor to create a measurement pair. The list records both frame numbers and their difference. Select a frame number to navigate. With the lock open only that monitor moves, and with the lock closed both move to the selected frame.",
            "The arrows on each measurement row show the other monitor's frame on the indicated side. Notes can be edited directly. The trash button on a row removes that point; the header trash removes all points.",
            "Save writes the measurement data and current Active Area and delay to a text file. Even without measurement points, the current values can be saved. Points for the same sources are retained within the session." ]),
        ("Warnings and special cases", [
            "A Dolby Vision Profile 7 warning advises against editing because the RPU may be tailored to the enhancement layer. The warning belongs to the source being edited. Monitor 2 is a reference.",
            "Check warnings when detected borders differ from the RPU or when borders vary. IMAX-style changes can make a single fixed Active Area unsuitable. Review the measured values before applying edits.",
            "Profile 5 uses a fast preview during navigation. The optional SDR screenshot setting uses libplacebo for tone mapping when enabled and can take longer. With it disabled the screenshot is saved without SDR tone mapping." ])
    ];

    internal static FrameworkElement CreateWindowMap()
    {
        var map = new StackPanel();
        void Chip(Panel host, string label, double height = 28)
        {
            var text = new TextBlock { Text = T(label), TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
            var border = new Border { Child = text, MinHeight = height, Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(3), CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1) };
            border.SetResourceReference(Border.BackgroundProperty, "ThemeBrush_092638");
            border.SetResourceReference(Border.BorderBrushProperty, "SuccessBorder");
            host.Children.Add(border);
        }
        Chip(map, "1 · Format badges / source");
        var screens = new Grid();
        screens.ColumnDefinitions.Add(new ColumnDefinition());
        screens.ColumnDefinitions.Add(new ColumnDefinition());
        var first = new Grid();
        Chip(first, "1 · Monitor 1", 85);
        var screenshot = L5EditorWindow.CreateScreenshotButton();
        screenshot.Margin = new Thickness(0, 3, 5, 0);
        screenshot.IsHitTestVisible = false;
        screenshot.Focusable = false;
        first.Children.Add(screenshot);
        screens.Children.Add(first);
        var second = new StackPanel();
        Chip(second, "4 · Lock · Monitor 2 (optional)", 85);
        Grid.SetColumn(second, 1);
        screens.Children.Add(second);
        map.Children.Add(screens);
        Chip(map, "2 · Screenshot · Comparison");
        Chip(map, "3 · Frame slider · Frame number · Step arrows");
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var jump = L5EditorWindow.CreateFrameJumpButton();
        jump.IsHitTestVisible = false; jump.Focusable = false;
        navigation.Children.Add(jump);
        map.Children.Add(navigation);
        Chip(map, "5 · Top · Bottom · Left · Right");
        Chip(map, "6 · Delay · 7 · Apply to RPU / Send to Hybrid");
        Chip(map, "8 · Zoom reset · Eye · Reset · Rescan · 9 · HDR10+ / RPU");
        var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var rpu = L5EditorWindow.CreateRpuSceneButton();
        rpu.IsHitTestVisible = false; rpu.Focusable = false;
        tools.Children.Add(rpu);
        map.Children.Add(tools);
        Chip(map, "10 · Scene-cut lists / Measurement points");
        var frame = new Border { Child = map, Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 10),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            ToolTip = T("Schematic layout. Controls appear according to the source and mode.") };
        frame.SetResourceReference(Border.BorderBrushProperty, "SuccessBorder");
        return frame;
    }
}

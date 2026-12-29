using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

internal static class OptionTooltips
{
    private static readonly Dictionary<string, string> Tips = new(StringComparer.Ordinal)
    {
        ["TileDemuxer"] = "Extract selected video layers, Dolby Vision RPU and HDR10+ JSON from a source.",
        ["InjectorScan"] = "Detect picture borders at sampled video positions and compare them with RPU Level 5 offsets.",
        ["LabelActiveAreaCrop"] = "Edit the RPU Level 5 picture offsets without cropping the video image.",
        ["LabelFrameDelay"] = "Duplicate or remove leading RPU frames to adjust metadata alignment.",
        ["LabelSceneCutFix"] = "Correct RPU scene-cut flags, optionally accounting for a frame delay.",
        ["LabelLevel6Metadata"] = "Edit RPU Level 6 mastering luminance, MaxCLL and MaxFALL values.",
        ["LabelCustomJSON"] = "Apply RPU edits described in a dovi_tool JSON configuration.",
        ["LabelEditRPU"] = "Write the selected RPU edits to a new file.",
        ["DialogYes"] = "Confirm the requested action.",
        ["DialogNo"] = "Decline the requested action and close this dialog.",
        ["DialogOk"] = "Acknowledge the message and close this dialog.",
        ["ScanRaw"] = "Scan the entire raw stream to count frames and determine its duration.",
        ["NavHome"] = "Open the welcome page and select a shared source video.",
        ["NavHybrid"] = "Combine video and metadata sources, align RPU frames, and mux the result.",
        ["NavDemuxer"] = "Extract selected video layers, Dolby Vision RPU and HDR10+ JSON from a source.",
        ["NavInjector"] = "Insert or edit Dolby Vision RPU and HDR10+ metadata in a video.",
        ["NavGenerator"] = "Generate Dolby Vision or HDR10+ metadata from a PQ source.",
        ["NavRemover"] = "Remove selected Dolby Vision or HDR10+ metadata while retaining the video picture.",
        ["NavMediaInfo"] = "Inspect streams, HDR metadata, chapters and detected picture borders.",
        ["NavMKVtoMP4"] = "Remux MKV to MP4 and optionally convert audio and text subtitles.",
        ["NavOptions"] = "Configure tool paths, automatic analysis and processing defaults.",
        ["NavLogs"] = "Inspect session logs and manage saved log files.",
        ["NavAbout"] = "Show project information and license details.",
        ["HomeBrowseButton"] = "Select a source video to share across modules.",
        ["BrowseButton"] = "Select the source file for this module.",
        ["BrowseRemoverFolder"] = "Select a folder containing input files for batch processing.",
        ["HybridBrowse"] = "Select the metadata source video containing the Dolby Vision or HDR10+ data to use.",
        ["BrowseRpuButton"] = "Select Dolby Vision metadata as BIN, XML or HEVC enhancement-layer input.",
        ["BrowseHdrButton"] = "Select an HDR10+ JSON file for injection or Dolby Vision generation.",
        ["HybridBrowseOutput"] = "Choose the destination file for the processed video.",
        ["BrowseOutputButton"] = "Choose the output filename and destination folder.",
        ["RemovalDestination"] = "Choose the output file or destination folder for the selected operation.",
        ["InjectorCustomBrowse"] = "Select a dovi_tool editor JSON file containing custom RPU edits.",
        ["GenDisplayEnabled"] = "Override the mastering display used for Dolby Vision generation, including peak luminance and primaries.",
        ["GenFilterEnabled"] = "Apply the selected FFmpeg hqdn3d denoise strength during analysis to reduce noise in luminance and chrominance.",
        ["GenArea"] = "Write Active Area offsets into generated RPU metadata using detected borders or manual pixel values.",
        ["GenFrames"] = "Analyze every frame when generating Dolby Vision metadata instead of using the default sampling mode.",
        ["GenXml"] = "Save the generated Dolby Vision metadata as XML alongside the RPU.",
        ["GenPlot"] = "Create an L1 plot of the generated Dolby Vision luminance metadata.",
        ["ConvertAudio"] = "Convert audio to the selected E-AC-3, AC-3 or AAC format during MP4 export. When off, audio is copied.",
        ["FakeProfile"] = "Set the supported Dolby Vision Profile 8 stream to Profile 5 signaling for MP4 output.",
        ["RemoveHdr"] = "Remove HDR10+ dynamic metadata from the video.",
        ["RemoveDv"] = "Remove Dolby Vision metadata from the source video where a compatible base layer exists.",
        ["HybridSceneCuts"] = "Compare scene cuts from the metadata source RPU with the source video to estimate frame delay.",
        ["InjectorSceneCuts"] = "Compare scene cuts from the selected Dolby Vision RPU with the source video to estimate frame delay.",
        ["HybridFpsEnabled"] = "Change the output video frame-rate signaling to the selected rate.",
        ["InjectorChangeFps"] = "Change the video frame-rate signaling to the selected rate before muxing.",
        ["HybridDelayEnabled"] = "Shift RPU metadata relative to the source video. Positive values duplicate leading frames; negative values remove leading frames.",
        ["UseDelay"] = "Shift RPU metadata relative to the video. Positive values duplicate leading frames; negative values remove leading frames.",
        ["HybridDv"] = "Keep, import or generate Dolby Vision using the available source metadata. Turning this off removes source Dolby Vision.",
        ["HybridHdr"] = "Keep or import HDR10+ metadata from the selected video source.",
        ["HybridAreaEnabled"] = "Set RPU Level 5 picture offsets from detected source borders or manual values.",
        ["InjectorUseArea"] = "Set RPU Level 5 picture offsets from detected video borders or manual values.",
        ["HybridSceneFix"] = "Correct RPU scene-cut flags after metadata processing.",
        ["InjectorSceneFix"] = "Correct RPU scene-cut flags after metadata processing.",
        ["HybridL6Enabled"] = "Copy Level 6 mastering and light-level metadata from video HDR to RPU or from RPU to video HDR.",
        ["InjectorL6Enabled"] = "Copy Level 6 mastering and light-level metadata from video HDR to RPU or from RPU to video HDR.",
        ["InjectorGenerateDv"] = "Generate Dolby Vision RPU metadata from the selected HDR10+ JSON.",
        ["InstallFullEl"] = "Retain and mux the complete Dolby Vision enhancement layer with the base layer.",
        ["RemoveHdr10Plus"] = "Strip embedded HDR10+ dynamic metadata from the video before injection.",
        ["InjectorCustomEnabled"] = "Apply custom dovi_tool RPU edits from the selected JSON file.",
        ["InjectorMux"] = "Write the processed video into a new container with the source tracks.",
        ["HybridMux"] = "Mux the processed video and retained source tracks into a new container.",
        ["StartInjectorButton"] = "Extract, edit and inject the selected metadata into the source video.",
        ["HybridStart"] = "Process the selected video and metadata sources using the enabled options.",
        ["InjectorResetButton"] = "Reset all Injector inputs and options.",
        ["HybridReset"] = "Reset all Hybrid inputs and options.",
        ["AnalyzeVideoButton"] = "Detect picture borders at sampled video positions and compare them with RPU Level 5 offsets.",
        ["SceneCutsButton"] = "Compare RPU scene-cut frame numbers with video scene changes to determine alignment and delay.",
        ["SaveMediaInfoButton"] = "Save the current MediaInfo report to a text file.",
        ["CompactSaveMediaInfoButton"] = "Save the current MediaInfo report to a text file.",
        ["BitratePlotButton"] = "Analyze video bitrate over time and save a bitrate plot.",
        ["L5PlotButton"] = "Plot Dolby Vision Level 5 active-area offsets across the RPU.",
        ["DvPlotButton"] = "Export Dolby Vision RPU luminance levels and render a plot.",
        ["HdrPlotButton"] = "Create a plot of available HDR luminance metadata.",
        ["Hdr10PlusPlotButton"] = "Extract HDR10+ dynamic metadata and create a plot from its scene values.",
        ["SceneCutsTextButton"] = "Export RPU scene-cut frame numbers to a text file.",
        ["DetachMediaInfoButton"] = "Switch to the compact, scrollable MediaInfo report view.",
        ["CompactRestoreButton"] = "Restore the full window and its previous size.",
        ["RunButton"] = "Start the selected operation with the current inputs and options.",
        ["ClearButton"] = "Reset the current module inputs and options.",
        ["CancelDemux"] = "Cancel the running extraction and clean up temporary files.",
        ["LogsRefresh"] = "Reload the list of saved log files.",
        ["LogsFolder"] = "Open the folder containing saved logs.",
        ["LogsOpen"] = "Open the selected log file in the default application.",
        ["LogsDeleteSelected"] = "Delete the selected log files after confirmation.",
        ["LogsDeleteAll"] = "Delete all saved log files after confirmation.",
        ["Bl"] = "Extract the base layer as a HEVC elementary stream.",
        ["El"] = "Extract the Dolby Vision Profile 7 enhancement layer as HEVC.",
        ["Rpu"] = "Extract Dolby Vision RPU metadata to a BIN file.",
        ["Crop"] = "Set the extracted RPU Level 5 offsets to zero without cropping the video picture.",
        ["SaveHdr"] = "Extract HDR10+ dynamic metadata into a JSON file.",
        ["Skip"] = "Skip HDR10+ validation when extracting or generating metadata.",
        ["Generate"] = "Generate Dolby Vision RPU metadata from HDR10+ JSON.",
        ["FileReset"] = "Clear this input and cancel its analysis. Temporary analysis files are cleaned up.",
        ["ChooseFolder"] = "Choose the output folder for extracted streams and metadata.",
        ["OptionMediaInfoLog"] = "Write MediaInfo analysis details to the session log.",
        ["OptionJsonSupport"] = "Enable custom dovi_tool JSON edits in the Injector.",
        ["OptionSceneFix"] = "Enable RPU scene-cut flag correction by default.",
        ["OptionAuto"] = "Automatically compare RPU scene cuts with video frames after source analysis.",
        ["OptionPreview"] = "Render the video preview after Active Area analysis for use in the border editor.",
        ["OptionPlot"] = "Choose DDVT or standard styling for generated plots.",
        ["OptionInstall"] = "Register the DDVT entries in the Windows Explorer context menu.",
        ["OptionUninstall"] = "Remove the DDVT entries from the Windows Explorer context menu.",
        ["OptionBrowse"] = "Select a folder for this setting.",
        ["OptionReset"] = "Restore the default folder for this setting.",
        ["EditorApply"] = "Demux the video, write the edited Active Area into the RPU and remux the output.",
        ["EditorEye"] = "Show or hide the detected video borders over the RPU editor surface.",
        ["EditorZoom"] = "Reset the preview zoom to its standard scale.",
        ["StepUp"] = "Increase this pixel or frame value by one.",
        ["StepDown"] = "Decrease this pixel or frame value by one.",
        ["Conversion"] = "Keep the original RPU profile or convert to HDR10 or HLG compatible Profile 8.",
        ["ContentMapping"] = "Choose the Dolby Vision Content Mapping version for the generated RPU.",
        ["InjectorFps"] = "Select the output frame rate for video signaling. This changes playback timing without generating new picture frames.",
        ["ElInjectionMode"] = "Choose the EL injection method. Disable AUD NALUs to omit access unit delimiters.",
        ["InjectorAreaMode"] = "Choose whether to keep existing RPU offsets, detect video borders or enter offsets manually.",
        ["InjectorL6Mode"] = "Choose whether Level 6 mastering and light-level values are copied from video to RPU or from RPU to video.",
        ["InjectorCustomOrder"] = "Run the JSON edits before or after the other RPU edits.",
        ["RpuOperation"] = "Choose an RPU edit for Active Area, frame delay, scene cuts or Level 6.",
        ["HybridFps"] = "Select the output frame rate for video signaling. This changes playback timing without generating new picture frames.",
        ["HybridCm"] = "Choose the Dolby Vision Content Mapping version used when generating the RPU.",
        ["InjectorCm"] = "Choose the Dolby Vision Content Mapping version used when generating the RPU.",
        ["HybridDvMode"] = "Choose whether to retain, import or generate Dolby Vision metadata for the output.",
        ["HybridHdrMode"] = "Choose whether to retain source HDR10+ metadata or import it from the metadata video.",
        ["CancelOperationButton"] = "Cancel the running operation and clean up its temporary files.",
        ["HybridAreaMode"] = "Choose whether to keep existing RPU offsets, detect video borders or enter offsets manually.",
        ["AreaMode"] = "Choose whether to keep existing RPU offsets, detect video borders or enter offsets manually.",
        ["HybridL6"] = "Choose whether Level 6 mastering and light-level values are copied from video to RPU or from RPU to video.",
        ["LanguageSelector"] = "Select the interface language.",
    };

    internal static string Original(string name) => Tips[name];
    internal static string Text(string name) => T(Tips[name]);

    internal static void Apply(FrameworkElement root)
    {
        foreach (var (name, text) in Tips)
        {
            if (root.FindName(name) is not FrameworkElement control) continue;
            control.ToolTip = T(text);
            ToolTipService.SetShowOnDisabled(control, true);
        }
        ApplyTiles(root);
    }

    private static void ApplyTiles(DependencyObject root)
    {
        if (root is FileResetButton reset) reset.ToolTip = Text("FileReset");
        if (root is Button { Tag: string tag } button && Tips.TryGetValue("Nav" + tag, out var text))
            button.ToolTip = T(text);
        foreach (object child in LogicalTreeHelper.GetChildren(root))
            if (child is DependencyObject dependency) ApplyTiles(dependency);
    }
}


namespace DDVT.Toolset;

internal static class ModuleOptionHelp
{
    private static (string Title, string[] Text) E(string label, string? tooltip, params string[] notes)
    {
        var text = new List<string>();
        if (tooltip is not null) text.Add(OptionTooltips.Original(tooltip));
        text.AddRange(notes);
        return (label, text.ToArray());
    }

    internal static (string Title, string[] Text)[] For(string module) => module switch
    {
        "Demuxer" => [
            E("BL / EL / RPU", "Bl", "A base layer is the picture stream. An enhancement layer adds Dolby Vision picture information on supported Profile 7 sources. The RPU contains the dynamic metadata."),
            E("EL", "El"),
            E("RPU", "Rpu"),
            E("Crop", "Crop", "The Crop option changes the extracted RPU offsets to zero. Use it when the intended picture has no black bars. The video itself is not cropped."),
            E("HDR10+", "SaveHdr"),
            E("Skip", "Skip"),
            E("Generate", "Generate", "Choose CM 2.9 or CM 4.0 when generating Dolby Vision from HDR10+ JSON. This selects the Content Mapping version of the new RPU."),
            E("Output", "ChooseFolder", "Choose an output folder with enough free space. BL and EL can be large because they contain video data; RPU and JSON contain metadata.")
        ],
        "Injector" => [
            E("Dolby Vision", "BrowseRpuButton"),
            E("Generate", "InjectorGenerateDv", "Choose CM 2.9 or CM 4.0 when generating Dolby Vision from HDR10+ JSON. This selects the Content Mapping version of the new RPU."),
            E("Content Mapping", "InjectorCm"),
            E("EL", "ElInjectionMode", "Use the EL method that matches your playback workflow. Standard is the usual starting point. makeMKV and Disable AUD NALUs change how the enhancement stream is prepared."),
            E("HDR10+", "BrowseHdrButton"),
            E("Active Area", "InjectorAreaMode", "Enter Top, Bottom, Left and Right in pixels. These offsets describe the active picture in the RPU. They do not remove pixels from the video."),
            E("Frame Delay", "UseDelay", "For example, a delay of +2 duplicates the first metadata frame twice. A delay of -2 removes the first two metadata frames. Check scene alignment after changing it."),
            E("Scenecuts", "InjectorSceneCuts"),
            E("Level 6 Metadata", "InjectorL6Mode", "Level 6 describes mastering luminance and light levels such as MaxCLL and MaxFALL. Check the direction carefully: video to RPU copies video values into the metadata; RPU to video does the reverse."),
            E("Custom JSON", "InjectorCustomEnabled", "Custom JSON can contain precise dovi_tool edits. Choose whether these edits run before or after the other RPU changes. Later edits can overwrite earlier values."),
            E("Change FPS", "InjectorFps"),
            E("Mux into new container", "InjectorMux")
        ],
        "Remover" => [
            E("Remove Dolby Vision", "RemoveDv"),
            E("Remove HDR10+", "RemoveHdr"),
            E("Output", "RemovalDestination")
        ],
        "MKVtoMP4" => [
            E("Convert audio", "ConvertAudio", "Audio conversion offers E-AC-3, AC-3 or AAC. With conversion off, compatible audio is copied. Review subtitle compatibility with the destination player."),
            E("Fake Profile 5", "FakeProfile", "Fake Profile 5 changes signaling for supported Profile 8 streams in MP4. Use it only when your playback device requires this signaling."),
            E("Save video in Dual Layer mode", null, "When enabled, save the Dolby Vision base and enhancement layers in separate video tracks. When disabled, save both layers in one video track."),
            E("Output", "RemovalDestination")
        ],
        "Generator" => [
            E("Mastering display", null, "Mastering display identifies the display primaries and peak luminance used for generation. Override it only when you know the intended values, such as P3-D65 at 1000 nits."),
            E("Reduce noise with FFmpeg", null, "Denoising reduces picture noise before analysis. Stronger filtering can suppress small details as well. Start with a low strength and compare the result."),
            E("Edit Active Area", "GenArea", "Enter Top, Bottom, Left and Right in pixels. These offsets describe the active picture in the RPU. They do not remove pixels from the video."),
            E("Analyze L1 metadata for each frame", "GenFrames"),
            E("L1 analysis tuning", null, "L1 describes scene luminance. Balanced is a useful starting point for the tuning control. Moving toward more highlight detail increases mapping; the opposite direction reduces it."),
            E("Analyze Level 6 metadata", null, "Level 6 describes mastering luminance and light levels such as MaxCLL and MaxFALL. Check the direction carefully: video to RPU copies video values into the metadata; RPU to video does the reverse."),
            E("Remove L2 600/1000-nit trims", null, "This removes the 600- and 1000-nit Level 2 trims from the generated metadata. Leave it off unless your workflow requires those trims to be removed."),
            E("Change frame rate", "HybridFps"),
            E("Crop mezzanine", null, "Crop mezzanine changes the generated mezzanine picture using the selected borders. An optional scene-cut TXT supplies scene boundaries for analysis."),
            E("Scene-cut TXT (optional)", null, "Crop mezzanine changes the generated mezzanine picture using the selected borders. An optional scene-cut TXT supplies scene boundaries for analysis."),
            E("Save Dolby Vision XML", "GenXml"),
            E("Create a Dolby Vision L1 plot", "GenPlot", "A plot is a graph for checking the generated metadata. XML is an editable representation. Muxing places the result into a new video container when enabled."),
            E("Mux into new container", "HybridMux"),
            E("HDR10+", null, "For HDR10+ generation, choose scene detection, threshold, minimum scene length and active-picture detection. Crop probes control how many positions are checked for borders.",
                "Create HDR10+ JSON to keep the metadata as a separate file. A plot is for inspection. Create container muxes the generated result into a video container.",
                "Frame sampling and analysis resolution trade detail for speed. Higher sampling intervals can miss cuts, and lower resolution can miss small highlights. Automatic device selection uses CUDA when available and otherwise CPU.")
        ],
        "MediaInfo" => [
            E("Active Area Analysis", "AnalyzeVideoButton"),
            E("Scene Cut Analysis", "SceneCutsButton"),
            E("Save", "SaveMediaInfoButton"),
            E("Bitrate plot", "BitratePlotButton", "A plot visualizes measurements. Bitrate plots show data rate over time; Dolby Vision plots show RPU luminance levels; HDR10+ plots show dynamic scene metadata."),
            E("Dolby Vision", "DvPlotButton"),
            E("L5 Plot", "L5PlotButton"),
            E("HDR", "HdrPlotButton"),
            E("HDR10+", "Hdr10PlusPlotButton"),
            E("Scene cuts", "SceneCutsTextButton"),
            E("Compact view", "DetachMediaInfoButton")
        ],
        "Options" => [
            E("Fast mode", null, "Fast mode reuses extracted streams when possible. Turn it off when temporary disk space is more important than processing time."),
            E("Stop muxing when the video ends", null, "Audio may extend past the video. With this option on, mkvmerge stops other tracks when the video ends. With it off, longer tracks can continue."),
            E("Prefer source video Dolby Vision", null, "A pair-specific choice in Hybrid takes priority over these batch preferences. Global rules uses the preferences and normal fallback rules."),
            E("Prefer source video HDR10+", null, "A pair-specific choice in Hybrid takes priority over these batch preferences. Global rules uses the preferences and normal fallback rules."),
            E("Discard HDR10+ single-file pairs", null, "When this is enabled, unmatched HDR10+ videos remain unassigned. Turn it off to add eligible files as single-file pairs for Dolby Vision generation."),
            E("Parallel batch processing", null, "Parallel batch processing controls how many files run together. Start with one on a busy machine. More jobs need additional CPU, disk bandwidth and temporary space."),
            E("Analysis cache limit (MB)", null, "The analysis cache keeps results for reuse. When its estimated memory limit is reached, cached results are cleared and recalculated as needed. Running analyses continue."),
            E("Active Area", null, "Fast, Standard and Accurate use 10, 30 and 60 measurements for MKV and MP4. RAW uses 10. The selected level also limits concurrent FFmpeg processes to 10, 15 or 20."),
            E("Parallel FFmpeg processes", null, "Fast, Standard and Accurate use 10, 30 and 60 measurements for MKV and MP4. RAW uses 10. The selected level also limits concurrent FFmpeg processes to 10, 15 or 20."),
            E("Always render video preview", "OptionPreview"),
            E("Design", null, "Select a design to change the interface colors and effects. The preview shows the selected appearance. Glass effects and static gloss control the highlights; hover gloss applies to tiles."),
            E("Windows functions", null, "Windows integration controls Explorer context menus, shortcuts and Send to entries. Each switch manages its own entry. Use the same switch to remove it again."),
            E("Folders", null, "Tool paths tell DDVT where external programs are installed. Check the path if a tool is reported missing. Update notices open the corresponding tool settings."),
            E("Default", null, "The default button resets all DDVT options and removes the settings file after confirmation. Save any custom paths you may want to enter again."),
            E("MediaInfo", "OptionMediaInfoLog")
        ],
        "Logs" => [
            E("Refresh", "LogsRefresh"),
            E("Folder", "LogsFolder"),
            E("Open", "LogsOpen"),
            E("Delete selected", "LogsDeleteSelected"),
            E("Delete all", "LogsDeleteAll")
        ],
        _ => []
    };
}

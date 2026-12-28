namespace DDVT.Toolset;

internal sealed record CommandHelpRow(string Option, string Description);
internal sealed record CommandHelpGroup(string Name, CommandHelpRow[] Rows, string Example);

internal static class CommandHelpCatalog
{
    internal static readonly CommandHelpGroup[] Groups =
    [
        new("General", [
            new("/?", "Show command-line help."),
            new("--cli", "Start console mode explicitly."),
            new("-o FILE", "Set the output file or directory. This also starts console mode."),
            new("-module", "Select one module. Without console options, the desktop interface opens."),
            new("-i FILE", "Provide an input file. The first -i selects the source video.")
        ], "DDVT-Toolset.exe -i \"video.mkv\" -inject -i \"RPU.bin\" --delay 12 -o \"output.mkv\""),
        new("MediaInfo", [
            new("-mediainfo", "Open MediaInfo or analyze a source in console mode."),
            new("--playlist PLAYLIST", "Select a Blu-ray MPLS playlist. The longest is used by default."),
            new("--activearea", "Measure the source Active Area."),
            new("--scenecuts", "Compare video and RPU scene cuts."),
            new("-o FILE", "Save the MediaInfo report as TXT or JSON by extension.")
        ], "DDVT-Toolset.exe -mediainfo -i \"video.mkv\" -o \"mediainfo.txt\""),
        new("Hybrid", [
            new("-hybrid", "Combine source and metadata video."),
            new("-i FILE", "Select the additional metadata video with a second -i."),
            new("--dv MODE", "Choose keep, meta, hdr, mhdr or off for Dolby Vision."),
            new("--hdr MODE", "Choose keep, meta or off for HDR10+."),
            new("--cm 29|40", "Select the CM version for Dolby Vision generation."),
            new("--delay N", "Set a signed frame delay."),
            new("--area keep|auto|L,T,R,B", "Keep, measure or manually set the Active Area."),
            new("--fps keep|23.976|24|25", "Set the target frame rate."),
            new("--l6 keep|v2r|r2v", "Keep Level 6 or transfer it between video and RPU."),
            new("--scfix / --no-scfix", "Enable or disable scene-cut correction."),
            new("--raw", "Output raw HEVC.")
        ], "DDVT-Toolset.exe -i \"video.mkv\" -hybrid -i \"metadata.mkv\" --dv meta --hdr meta -o \"hybrid.mkv\""),
        new("Injector", [
            new("-inject", "Inject metadata into the source video."),
            new("-i FILE", "Select additional RPU BIN/XML, enhancement layer or HDR10+ JSON with a second -i."),
            new("--hdr -i FILE", "Select additional HDR10+ JSON."),
            new("--el -i FILE", "Select an enhancement layer."),
            new("--custom -i FILE", "Apply custom RPU editor JSON."),
            new("--last", "Apply the custom RPU edit last."),
            new("--cm 29|40", "Select the CM version for Dolby Vision generation."),
            new("--nohdr", "Remove HDR10+."),
            new("--nodv", "Remove Dolby Vision."),
            new("--delay N", "Set a signed frame delay."),
            new("--area keep|auto|L,T,R,B", "Keep, measure or manually set the Active Area."),
            new("--fps keep|23.976|24|25", "Set the target frame rate."),
            new("--l6 keep|v2r|r2v", "Keep Level 6 or transfer it between video and RPU."),
            new("--scfix / --no-scfix", "Enable or disable scene-cut correction."),
            new("--raw", "Output raw HEVC.")
        ], "DDVT-Toolset.exe -i \"video.mkv\" -inject -i \"RPU.bin\" --delay -12 -o \"output.mkv\""),
        new("Demuxer", [
            new("-demux", "Extract video layers and metadata to an existing folder."),
            new("--bl", "Extract the base layer."),
            new("--el", "Extract the enhancement layer."),
            new("--rpu", "Extract the RPU."),
            new("--hdr", "Extract HDR10+ JSON."),
            new("--gen", "Generate Dolby Vision from HDR10+."),
            new("--conv orig|81|84", "Choose the RPU conversion mode."),
            new("--crop", "Clear RPU borders."),
            new("--cm 29|40", "Select the CM version for Dolby Vision generation."),
            new("--skip", "Skip HDR10+ validation."),
            new("--nohdr", "Remove HDR10+ from the extracted base layer.")
        ], "DDVT-Toolset.exe -i \"video.mkv\" -demux --bl --rpu --hdr -o \"C:\\Output\""),
        new("Remover", [
            new("-remove", "Remove Dolby Vision and HDR10+ by default."),
            new("--dv", "Remove Dolby Vision."),
            new("--hdr", "Remove HDR10+.")
        ], "DDVT-Toolset.exe -i \"video.mkv\" -remove --dv -o \"no-dv.mkv\""),
        new("MKV to MP4", [
            new("-mkvtomp4", "Convert a compatible MKV to MP4."),
            new("--audio copy|eac3|ac3|aac", "Select the audio conversion mode."),
            new("--fakep5", "Enable Fake Profile 5 signaling for supported Profile 8 sources."),
            new("--p7-dual-track", "Save Profile 7 layers in separate video tracks.")
        ], "DDVT-Toolset.exe -i \"video.mkv\" -mkvtomp4 --audio aac -o \"output.mp4\""),
        new("Generator", [
            new("-generate", "Generate Dolby Vision or HDR10+ metadata."),
            new("--type dv|hdr10p", "Select the metadata type."),
            new("--mux", "Mux generated metadata into a container."),
            new("--plot", "Export a metadata plot."),
            new("--xml", "Export Dolby Vision XML."),
            new("--json", "Export HDR10+ JSON alongside a container."),
            new("--area auto|L,T,R,B", "Measure or specify the Active Area."),
            new("--crop", "Crop the DV analysis mezzanine."),
            new("--fps 23.976|24|25", "Set the DV target frame rate."),
            new("--display 20|21|30|31|7|8", "Select the mastering display ID."),
            new("--denoise 1|2|3", "Select FFmpeg noise reduction strength."),
            new("--tune 1|2|3|4|5", "Set the L1 analysis tuning."),
            new("--frames", "Analyze individual frames."),
            new("--l9", "Transfer Level 9 from template."),
            new("--l6", "Analyze Level 6 metadata."),
            new("--nol2", "Remove selected Level 2 trims."),
            new("--validate-xml", "Validate generated XML with Metafier."),
            new("--trim-template FILE", "Use a custom CMv4 trim template JSON."),
            new("--original-rpu FILE", "Transfer generated levels to a frame-aligned original RPU."),
            new("--scenes -i FILE", "Read a scene-cut frame list from a text file."),
            new("--device auto|cpu|cuda", "Select the HDR10+ analysis device."),
            new("--metric hist|hybrid", "Select the HDR10+ scene detection method."),
            new("--threshold N", "Set the HDR10+ scene threshold (0–200)."),
            new("--minlen N", "Set the minimum scene length."),
            new("--probes N", "Set the number of crop probes."),
            new("--sample 1..8", "Set the frame sampling interval."),
            new("--scale 1..4", "Set the analysis resolution scale."),
            new("--no-crop", "Disable active picture detection.")
        ], "DDVT-Toolset.exe -i \"video.mkv\" -generate --type dv --xml -o \"video.bin\"")
    ];

    internal static string Export()
    {
        var lines = new List<string> { T("Command-line help"), "" };
        foreach (var group in Groups)
        {
            lines.Add(T(group.Name).ToUpperInvariant());
            foreach (var row in group.Rows)
            {
                lines.Add("  " + row.Option);
                lines.Add("      " + T(row.Description));
            }
            lines.Add("");
            lines.Add(T("Example") + "  " + group.Example);
            lines.Add("");
        }
        lines.Add(T("Defaults are used when no optional switches are supplied."));
        lines.Add(T("Exit codes: 0 success, 1 error, 2 cancelled."));
        return string.Join(Environment.NewLine, lines);
    }
}

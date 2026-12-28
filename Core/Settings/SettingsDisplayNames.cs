using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DDVT.Toolset.Core.Settings;

internal static class SettingsDisplayNames
{
    internal static readonly Dictionary<string, string> Options = new()
    {
        ["DebugLogging"] = "Detailed debug logging",
        ["FastMode"] = "Fast mode",
        ["StopAfterVideoEnds"] = "Stop muxing when the video ends",
        ["DiscardSingleHdr10PlusPairs"] = "Discard HDR10+ single-file pairs",
        ["PreferHybridBatchSourceDv"] = "Prefer source video Dolby Vision",
        ["PreferHybridBatchSourceHdr"] = "Prefer source video HDR10+",
        ["FfmpegParallelism"] = "Parallel FFmpeg processes",
        ["Temp"] = "Temporary folder",
        ["Mkv"] = "MKVToolNix folder",
        ["Output"] = "Preferred output folder",
        ["RememberLastOutputFolder"] = "Remember last save folder",
        ["AutomaticSceneCuts"] = "Automatic scene-cut analysis",
        ["AutomaticSceneCutMode"] = "Scene-cut analysis mode",
        ["RenderVideoPreview"] = "Always render video preview",
        ["L5FrameBufferFrames"] = "L5 Editor frame buffer (frames)",
        ["TextShadow"] = "Text shadow",
        ["PlotDesign"] = "Plot design",
        ["ColorTheme"] = "Color design",
        ["VariableSceneCutSearch"] = "Variable scene-cut search",
        ["SceneCutSearchFrames"] = "Scene-cut search range (frames)",
        ["BatchParallelism"] = "Parallel batch processing",
        ["ActiveAreaQuality"] = "Active Area analysis quality",
        ["AutoConfigureBorders"] = "Automatically configure borders",
        ["AnalysisCacheLimitMb"] = "Analysis cache limit (MB)",
        ["RememberPositions"] = "Remember last settings",
        ["Mp4BoxBuildMode"] = "MP4Box update build type",
        ["Mp4BoxInstalledMode"] = "Installed MP4Box build type"
    };

    internal static readonly Dictionary<string, string> Modules = new()
    {
        ["MKVtoMP4"] = "MKV to MP4"
    };

    // Discard settings belonging to removed features when reading older files.
    private static readonly string[] RemovedOptions =
    [
        "Lav", "LAV Filters folder", "Avisynth", "AviSynth folder", "MediaInfoLog", "MediaInfo log file",
        "JsonSupport", "Custom JSON support", "SceneFix", "Correct scene changes",
        "ForceFfmpegTunneling", "Force FFmpeg tunneling", "JsonOrder", "Custom JSON order", "Design", "Legacy interface design"
    ];
    private static readonly string[] ModulesWithNoSettings =
        ["Hybrid", "Demuxer", "Injector", "Generator", "Remover", "MediaInfo", "MKVtoMP4"];

    private static void RenameUpdateChecks(JsonObject obj, bool toDisplay)
    {
        string prefix = toDisplay ? "UpdateCheck." : "Check for updates - ";
        string target = toDisplay ? "Check for updates - " : "UpdateCheck.";
        foreach (var entry in obj.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
        {
            string key = target + entry.Key[prefix.Length..];
            if (obj[key] is null) obj[key] = entry.Value?.DeepClone();
            obj.Remove(entry.Key);
        }
    }

    private static void Rename(JsonObject obj, Dictionary<string, string> names, bool toDisplay)
    {
        foreach (var (key, label) in names)
        {
            string from = toDisplay ? key : label;
            string to = toDisplay ? label : key;
            if (obj[from] is not JsonNode value) continue;
            if (obj[to] is null) obj[to] = value.DeepClone();
            obj.Remove(from);
        }
    }

    internal static JsonObject FromFile(JsonObject root)
    {
        if (root["Language"] is JsonValue language && language.TryGetValue<string>(out var text))
        {
            var match = Regex.Match(text, @"\(([a-zA-Z]{2,3}(?:-[a-zA-Z0-9]+)*)\)$");
            if (match.Success) root["Language"] = match.Groups[1].Value;
        }
        if (root["Modules"] is not JsonObject modules)
        {
            if (root["OutputFolder"] is null) return root;
            root["Modules"] = modules = new JsonObject();
        }
        if (modules["Generator"] is null && (modules["SEI Generator"] ?? modules["SeiGenerator"] ?? modules["RPU Generator"]) is JsonNode legacyGenerator)
            modules["Generator"] = legacyGenerator.DeepClone();
        modules.Remove("SEI Generator");
        modules.Remove("SeiGenerator");
        modules.Remove("RPU Generator");
        if (modules["MKVtoMP4"] is null && modules["Mkv"] is JsonNode legacyMkv)
            modules["MKVtoMP4"] = legacyMkv.DeepClone();
        modules.Remove("Mkv");
        modules.Remove("FileInfo");
        if (root["OutputFolder"] is JsonNode legacyOutput)
        {
            modules["Options"] ??= new JsonObject();
            if (modules["Options"] is JsonObject legacyOptions) legacyOptions["Output"] ??= legacyOutput.DeepClone();
            root.Remove("OutputFolder");
        }
        if (modules["Hybrid"] is JsonObject hybrid && hybrid["Hide batch notice"] is JsonNode hide)
        {
            hybrid["HideBatchNotice"] ??= hide.DeepClone();
            hybrid.Remove("Hide batch notice");
        }
        Rename(modules, Modules, false);
        if (modules["Options"] is JsonObject options)
        {
            foreach (string key in RemovedOptions) options.Remove(key);
            if (options["Output folder"] is JsonNode oldOutput)
            {
                options["Output"] ??= oldOutput.DeepClone();
                options.Remove("Output folder");
            }
            Rename(options, Options, false);
            RenameUpdateChecks(options, false);
            if (options["ActiveAreaQuality"] is JsonValue quality && quality.TryGetValue<string>(out var qualityName))
                options["ActiveAreaQuality"] = qualityName switch { "Fast" => 0, "Accurate" => 2, _ => 1 };
            if (options["PlotDesign"]?.ToString() == "DDVT style") options["PlotDesign"] = "DDVT";
            if (options["PlotDesign"]?.ToString() == "Standard style") options["PlotDesign"] = "Standard";
            if (options["AutomaticSceneCutMode"]?.ToString() == "Container only") options["AutomaticSceneCutMode"] = "Container";
        }
        return root;
    }

    internal static JsonObject ToFile(JsonObject source)
    {
        var root = source.DeepClone().AsObject();
        if (root["Language"] is JsonValue language && language.TryGetValue<string>(out var code))
        {
            try { root["Language"] = CultureInfo.GetCultureInfo(code).EnglishName + " (" + code + ")"; }
            catch (CultureNotFoundException) { }
        }
        if (root["Modules"] is not JsonObject modules) return root;
        foreach (string key in ModulesWithNoSettings)
            if (modules[key] is JsonObject section && section.Count == 0) modules.Remove(key);
        if (modules["Options"] is JsonObject options)
        {
            foreach (string key in RemovedOptions) options.Remove(key);
            if (options["PlotDesign"]?.ToString() == "DDVT") options["PlotDesign"] = "DDVT style";
            else if (options["PlotDesign"]?.ToString() == "Standard") options["PlotDesign"] = "Standard style";
            if (options["AutomaticSceneCutMode"]?.ToString() == "Container") options["AutomaticSceneCutMode"] = "Container only";
            if (options["ActiveAreaQuality"] is JsonValue quality && quality.TryGetValue<int>(out int level))
                options["ActiveAreaQuality"] = level switch { 0 => "Fast", 2 => "Accurate", _ => "Standard" };
            Rename(options, Options, true);
            RenameUpdateChecks(options, true);
            var ordered = new JsonObject();
            foreach (string label in Options.Values)
                if (options[label] is JsonNode value) ordered[label] = value.DeepClone();
            foreach (var pair in options)
                if (!ordered.ContainsKey(pair.Key)) ordered[pair.Key] = pair.Value?.DeepClone();
            modules["Options"] = ordered;
        }
        if (modules["Hybrid"] is JsonObject hybrid && hybrid["HideBatchNotice"] is JsonNode hide)
        {
            hybrid["Hide batch notice"] = hide.DeepClone();
            hybrid.Remove("HideBatchNotice");
        }
        Rename(modules, Modules, true);
        return root;
    }
}

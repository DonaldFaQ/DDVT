using System.Text.Json;
using System.Text.Json.Nodes;

namespace DDVT.Toolset.Core.Settings;

/// <summary>One portable settings file for the application and all modules.</summary>
public static class AppSettings
{
    // Full bundle extraction redirects BaseDirectory to a temporary .net directory.
    internal static string ExecutableDirectory { get; } =
        Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
    private static readonly string SettingsPath = Path.Combine(ExecutableDirectory, "DDVT-Toolset.settings");
    private static readonly string LegacySettingsPath = Path.Combine(ExecutableDirectory, "DDVT-Toolset.json");

    static AppSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath) && File.Exists(LegacySettingsPath))
                File.Move(LegacySettingsPath, SettingsPath);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    private static readonly object Gate = new();
    private static JsonObject Read()
    {
        string path = File.Exists(SettingsPath) ? SettingsPath : LegacySettingsPath;
        if (!File.Exists(path)) return new JsonObject();
        return SettingsDisplayNames.FromFile(JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }) as JsonObject ?? throw new JsonException());
    }

    private static JsonObject? TryRead()
    {
        try { return Read(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    public static string? Reset() { lock(Gate) { try { File.Delete(SettingsPath); File.Delete(LegacySettingsPath); return null; } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { return ex.Message; } } }
    public static string? LoadLanguage() => TryRead()?["Language"]?.ToString().Trim();

    public static string? SaveLanguage(string code) =>
        Update(root => root["Language"] = code);

    public static JsonObject LoadModule(string module) =>
        TryRead()?["Modules"]?[module] as JsonObject ?? new JsonObject();
    internal static string? ResetWindowLayouts() => Update(root =>
    {
        var modules = root["Modules"]!.AsObject();
        modules.Remove("Window");
        modules.Remove("AuxiliaryWindows");
    });
    // Apply each embedded standard revision once, preserving non-design settings.
    internal static string? ApplyStandardDesignRevision(string revision)
    {
        if (LoadModule("Options")["StandardDesignRevision"]?.ToString() == revision) return null;
        return Update(root =>
        {
            var options = root["Modules"]!["Options"]!.AsObject();
            foreach (string key in options.Select(p => p.Key)
                .Where(k => k.StartsWith("DesignEffect.", StringComparison.Ordinal)).ToArray())
                options.Remove(key);
            options.Remove("TextShadow");
            options["ColorTheme"] = "Standard";
            options["StandardDesignRevision"] = revision;
        });
    }
    internal static string? ResetStandardDesignOptions() => Update(root =>
    {
        var options = root["Modules"]!["Options"]!.AsObject();
        foreach (string key in options.Select(p => p.Key)
            .Where(k => k.StartsWith("DesignEffect.", StringComparison.Ordinal)).ToArray())
            options.Remove(key);
        options.Remove("TextShadow");
    });
    public static string? EnsureOptions()
    {
        // Include the L5 frame buffer in the portable options schema.
        if (LoadModule("Options") is { } existing &&
            new[] { "Temp", "Mkv", "AutomaticSceneCuts", "VariableSceneCutSearch", "SceneCutSearchFrames", "RenderVideoPreview", "PlotDesign", "ColorTheme", "FfmpegParallelism", "ActiveAreaQuality", "DebugLogging", "FastMode", "StopAfterVideoEnds", "DiscardSingleHdr10PlusPairs", "PreferHybridBatchSourceDv", "PreferHybridBatchSourceHdr", "BatchParallelism", "AnalysisCacheLimitMb", "L5FrameBufferFrames", "AutomaticSceneCutMode", "RememberPositions", "Output", "Mp4BoxBuildMode", "Mp4BoxInstalledMode" }
            .All(key => existing[key] != null) && existing["AutoConfigureBorders"] != null && existing["RememberLastOutputFolder"] != null && existing["HdrPlotAnalysisMethod"] != null && existing["HdrPlotVariant"] != null) return null;
        return Update(root =>
        {
            var options = root["Modules"]!["Options"]!.AsObject();
            options["DebugLogging"] ??= false;
            options["FastMode"] ??= true;
            options["StopAfterVideoEnds"] ??= true;
            options["DiscardSingleHdr10PlusPairs"] ??= true;
            options["PreferHybridBatchSourceDv"] ??= false;
            options["PreferHybridBatchSourceHdr"] ??= false;
            options["BatchParallelism"] ??= 1;
            options["AnalysisCacheLimitMb"] ??= 256;
            options["L5FrameBufferFrames"] ??= 48;
            options["FfmpegParallelism"] ??= 10;
            options["ActiveAreaQuality"] ??= 1;
            options["AutoConfigureBorders"] ??= true;
            options.Remove("UseHdrAnalyzerCuda");
            options["HdrPlotVariant"] ??= "Average";
            options["HdrPlotAnalysisMethod"] ??= bool.TryParse(options["UseCmAnalyzeForHdrPlot"]?.ToString(), out bool oldCm) && oldCm ? "CmAnalyze" : "HdrAnalyzer";
            options.Remove("UseCmAnalyzeForHdrPlot");
            options["RememberLastOutputFolder"] ??= true;
            options["Temp"] ??= "";
            options["Mkv"] ??= "";
            options["AutomaticSceneCuts"] ??= false;
            options["VariableSceneCutSearch"] ??= true;
            options["SceneCutSearchFrames"] ??= 1000;
            options["RenderVideoPreview"] ??= false;

            options["PlotDesign"] ??= "DDVT";
            options["ColorTheme"] ??= "Standard";
            options["AutomaticSceneCutMode"] ??= "Container";
            options["RememberPositions"] ??= false;
            options["Output"] ??= "";
            options["Mp4BoxBuildMode"] ??= "Package";
            options["Mp4BoxInstalledMode"] ??= "Package";
        });
    }
    public static string? SaveModuleValues(string module, IReadOnlyDictionary<string, object> values) =>
        Update(root =>
        {
            var modules = root["Modules"]!.AsObject();
            modules[module] ??= new JsonObject();
            if (modules[module] is not JsonObject section) throw new JsonException();
            foreach (var (key, value) in values) section[key] = JsonSerializer.SerializeToNode(value);
        });
    public static string? SaveModuleValue<T>(string module, string key, T value) =>
        Update(root =>
        {
            var modules = root["Modules"]!.AsObject();
            modules[module] ??= new JsonObject();
            if (modules[module] is not JsonObject section) throw new JsonException();
            section[key] = JsonSerializer.SerializeToNode(value);
        });

    // Re-read before each change so other modules and unknown keys survive a save.
    private static string? Update(Action<JsonObject> change)
    {
        lock (Gate)
        {
            var temp = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var root = Read();
                root["Modules"] ??= new JsonObject();
                if (root["Modules"] is not JsonObject modules) throw new JsonException();
                modules["Options"] ??= new JsonObject();
                change(root);
                string json = SettingsDisplayNames.ToFile(root).ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
                File.WriteAllText(temp, SettingsComments.Add(json));
                File.Move(temp, SettingsPath, overwrite: true);
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                return ex.Message;
            }
            finally
            {
                try { File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}

using System.Collections;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

internal static class ColorThemes
{
    internal static void InitializeStandardDesign()
    {
        using var stream = typeof(ColorThemes).Assembly.GetManifestResourceStream("DDVT.StandardDesign.json")
            ?? throw new InvalidOperationException("Missing standard design resource.");
        string revision = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        string? error = AppSettings.ApplyStandardDesignRevision(revision);
        if (error is not null) System.Diagnostics.Debug.WriteLine(error);
    }
    private sealed record Design(string Name, Dictionary<string, string> Colors);
    internal sealed record DesignEffects(bool GlassEffects, bool StaticGloss, bool TileHoverGloss, bool TileHoverStopOnLeave = true, double TileHoverDuration = 2.5, bool VectorGraphics = true, int GlassIntensity = 60, int StaticGlossIntensity = 70, bool VectorGlow = true, int VectorGlowIntensity = 35, bool AnimatedMetadataBadgeBorder = true, double MetadataBadgeDuration = 4, int GlossTintLevel = 0, int GlassTintLevel = 0);
    private static readonly JsonDocumentOptions DesignJsonOptions = new() { CommentHandling = JsonCommentHandling.Skip };
    private static string FormatDesignJson(string json)
    {
        json = Regex.Replace(json,
            @"(?m)^([ \t]*""(?:GlassEffects|StaticGloss|TileHoverGloss|TileHoverStopOnLeave|VectorGraphics|VectorGlow|AnimatedMetadataBadgeBorder)""[ \t]*:[ \t]*(?:true|false),?)[ \t]*\r?$",
            "$1 // true | false");
        json = Regex.Replace(json,
            @"(?m)^([ \t]*""TextShadow""[ \t]*:[ \t]*""(?:None|Subtle|Strong|Glow)"",?)[ \t]*\r?$",
            "$1 // None | Subtle | Strong | Glow");
        return Regex.Replace(json,
            @"(?m)^([ \t]*""TileHoverDuration""[ \t]*:[ \t]*[0-9]+(?:\.[0-9]+)?,?)[ \t]*\r?$",
            "$1 // 0.7 - 4.0 seconds, step 0.1");
    }
    internal static DesignEffects GetEffects(string? name)
    {
        bool ReadEffect(System.Text.Json.Nodes.JsonObject effects, string key) =>
            effects[key]?.GetValue<bool>() ?? true;
        try
        {
            bool standard = string.IsNullOrEmpty(name) || string.Equals(name, "Standard", StringComparison.OrdinalIgnoreCase);
            string json;
            if (standard)
            {
                using var stream = typeof(ColorThemes).Assembly.GetManifestResourceStream("DDVT.StandardDesign.json");
                if (stream is null) return new(true, true, true);
                using var reader = new StreamReader(stream);
                json = reader.ReadToEnd();
            }
            else
            {
                string? file = FindDesignFile(name!);
                if (file is null) return new(true, true, true);
                json = File.ReadAllText(file);
            }
            var root = System.Text.Json.Nodes.JsonNode.Parse(json, documentOptions: DesignJsonOptions)!.AsObject();
            var effects = root["Effects"] as System.Text.Json.Nodes.JsonObject ?? new();
            bool Value(string key)
            {
                bool fallback = ReadEffect(effects, key);
                if (!standard) return fallback;
                return bool.TryParse(AppSettings.LoadModule("Options")["DesignEffect." + key]?.ToString(), out bool value)
                    ? value : fallback;
            }
            double duration = effects["TileHoverDuration"]?.GetValue<double>() ?? 2.5;
            if (standard && double.TryParse(AppSettings.LoadModule("Options")["DesignEffect.TileHoverDuration"]?.ToString(),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double savedDuration))
                duration = savedDuration;
            int Intensity(string key, int fallback, int maximum)
            {
                int value = int.TryParse(effects[key]?.ToString(), out int configured) ? configured : fallback;
                if (standard && int.TryParse(AppSettings.LoadModule("Options")["DesignEffect." + key]?.ToString(), out int saved))
                    value = saved;
                return Math.Clamp(value, 1, maximum);
            }
            double badgeDuration = double.TryParse(effects["MetadataBadgeDuration"]?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double configuredDuration) ? configuredDuration : 4;
            if (standard && double.TryParse(AppSettings.LoadModule("Options")["DesignEffect.MetadataBadgeDuration"]?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double savedBadgeDuration))
                badgeDuration = savedBadgeDuration;
            int ReadTintLevel(string key)
            {
                string legacyKey = key == "GlassTintLevel" ? "GlassHueShift" : "GlossHueShift";
                int level = int.TryParse(effects[key]?.ToString(), out int configured) ? configured :
                    int.TryParse(effects[legacyKey]?.ToString(), out int legacy) ? (int)Math.Round(legacy / 1.8) : 0;
                if (standard)
                {
                    var options = AppSettings.LoadModule("Options");
                    if (int.TryParse(options["DesignEffect." + key]?.ToString(), out int saved)) level = saved;
                    else if (int.TryParse(options["DesignEffect." + legacyKey]?.ToString(), out int old)) level = (int)Math.Round(old / 1.8);
                }
                return Math.Clamp(level, -100, 100);
            }
            return new(Value("GlassEffects"), Value("StaticGloss"), Value("TileHoverGloss"),
                Value("TileHoverStopOnLeave"), Math.Round(Math.Clamp(duration, 0.7, 4.0), 1), Value("VectorGraphics"),
                Intensity("GlassIntensity", 60, 100), Intensity("StaticGlossIntensity", 70, 100), Value("VectorGlow"), Intensity("VectorGlowIntensity", 35, 100), Value("AnimatedMetadataBadgeBorder"), Math.Round(Math.Clamp(badgeDuration, 0.5, 10) * 2) / 2, ReadTintLevel("GlossTintLevel"), ReadTintLevel("GlassTintLevel"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        { return new(true, true, true); }
    }

    internal static string? ResetDesign(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Equals("Standard", StringComparison.OrdinalIgnoreCase))
            return AppSettings.ResetStandardDesignOptions();
        string? temporary = null;
        try
        {
            string file = FindDesignFile(name) ?? throw new IOException("Design file not found.");
            using var stream = typeof(ColorThemes).Assembly.GetManifestResourceStream("DDVT.StandardDesign.json")
                ?? throw new IOException("Standard design resource not found.");
            using var reader = new StreamReader(stream);
            string json = new Regex(@"""Name""\s*:\s*""Standard""").Replace(reader.ReadToEnd(),
                _ => "\"Name\": " + JsonSerializer.Serialize(name), 1);
            temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, json);
            File.Move(temporary, file, true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { return ex.Message; }
        finally { if (temporary is not null && File.Exists(temporary)) File.Delete(temporary); }
    }
    internal static string? SaveDesignCopy(string sourceName, string filePath, bool overwrite = false)
    {
        try
        {
            string destination = Path.GetFullPath(filePath);
            string directory = Path.GetFullPath(DirectoryPath);
            string name = Path.GetFileNameWithoutExtension(destination).Trim();
            if (!string.Equals(Path.GetDirectoryName(destination), directory, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetExtension(destination), ".json", StringComparison.OrdinalIgnoreCase))
                return T("Save the design in the designs folder.");
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return T("Enter a valid design name.");
            string? existingDesign = FindDesignFile(name);
            if (string.Equals(name, "Standard", StringComparison.OrdinalIgnoreCase) ||
                (existingDesign is not null && !string.Equals(Path.GetFullPath(existingDesign), destination, StringComparison.OrdinalIgnoreCase)) ||
                (File.Exists(destination) && !overwrite))
                return T("A design with this name already exists.");

            var standard = ReadStandardDesign().Colors;
            var source = string.Equals(sourceName, "Standard", StringComparison.OrdinalIgnoreCase)
                ? standard : ReadDesigns().FirstOrDefault(d => string.Equals(d.Name, sourceName, StringComparison.OrdinalIgnoreCase))?.Colors;
            if (source is null) return T("The selected design could not be found.");
            var colors = new System.Text.Json.Nodes.JsonObject();
            foreach (var (key, fallback) in standard)
                colors[key] = source.GetValueOrDefault(key, fallback);
            var effects = GetEffects(sourceName);
            var root = new System.Text.Json.Nodes.JsonObject
            {
                ["Name"] = name,
                ["Effects"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["VectorGraphics"] = effects.VectorGraphics,
                    ["AnimatedMetadataBadgeBorder"] = effects.AnimatedMetadataBadgeBorder,
                    ["MetadataBadgeDuration"] = effects.MetadataBadgeDuration,
                    ["GlossTintLevel"] = effects.GlossTintLevel,
                    ["GlassTintLevel"] = effects.GlassTintLevel,
                    ["VectorGlow"] = effects.VectorGlow,
                    ["VectorGlowIntensity"] = effects.VectorGlowIntensity,
                    ["TextShadow"] = new[] { "None", "Subtle", "Strong", "Glow" }[GetTextShadow(sourceName)],
                    ["GlassEffects"] = effects.GlassEffects,
                    ["GlassIntensity"] = effects.GlassIntensity,
                    ["StaticGloss"] = effects.StaticGloss,
                    ["StaticGlossIntensity"] = effects.StaticGlossIntensity,
                    ["TileHoverGloss"] = effects.TileHoverGloss,
                    ["TileHoverStopOnLeave"] = effects.TileHoverStopOnLeave,
                    ["TileHoverDuration"] = effects.TileHoverDuration
                },
                ["Colors"] = colors
            };
            string json = FormatDesignJson(root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));
            Directory.CreateDirectory(directory);
            if (overwrite && File.Exists(destination))
            {
                string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temporary, json);
                    File.Move(temporary, destination, true);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            else
            {
                using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var writer = new StreamWriter(stream);
                writer.Write(json);
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        { return ex.Message; }
    }

    internal static string DesignsDirectory => DirectoryPath;
    internal static string? SaveGlassEffects(string name, bool glass, bool stationary)
    {
        if (string.IsNullOrEmpty(name) || string.Equals(name, "Standard", StringComparison.OrdinalIgnoreCase))
            return AppSettings.SaveModuleValues("Options", new Dictionary<string, object>
            {
                ["DesignEffect.GlassEffects"] = glass,
                ["DesignEffect.StaticGloss"] = stationary
            });
        string? error = SaveEffect(name, "GlassEffects", glass);
        return error ?? SaveEffect(name, "StaticGloss", stationary);
    }
    internal static string? SaveEffect(string name, string key, object value)
    {
        if (key is not ("GlassEffects" or "StaticGloss" or "TileHoverGloss" or "TileHoverStopOnLeave" or "TileHoverDuration" or "VectorGraphics" or "GlassIntensity" or "StaticGlossIntensity" or "VectorGlow" or "VectorGlowIntensity" or "AnimatedMetadataBadgeBorder" or "MetadataBadgeDuration" or "GlossTintLevel" or "GlassTintLevel")) return "Unknown design effect.";
        if (string.IsNullOrEmpty(name) || string.Equals(name, "Standard", StringComparison.OrdinalIgnoreCase)) return AppSettings.SaveModuleValue("Options", "DesignEffect." + key, value);
        try
        {
            string file = FindDesignFile(name) ?? throw new IOException("Design file not found.");
            string json = File.ReadAllText(file);
            var root = System.Text.Json.Nodes.JsonNode.Parse(json, documentOptions: DesignJsonOptions)!.AsObject();
            var effects = root["Effects"] as System.Text.Json.Nodes.JsonObject;
            if (effects is null)
            {
                effects = new();
                root["Effects"] = effects;
            }
            effects[key] = JsonSerializer.SerializeToNode(value);
            string formatted = FormatDesignJson(root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllText(temp, formatted); File.Move(temp, file, true); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { return ex.Message; }
    }
    private static ResourceDictionary? _standard;
    private static ResourceDictionary? _live;

    internal static SolidColorBrush PlotBrush(string key) => FixedPlotColors.Brushes[key];
    internal static Brush WordmarkBrush { get; private set; } =
        null!;
    private static string DirectoryPath => Path.Combine(AppSettings.ExecutableDirectory, "designs");
    private static readonly Dictionary<string, string> BrushColors = new()
    {
        ["LogYellow"] = "LogYellowColor",
        ["HybridSkippedText"] = "HybridSkippedTextColor",
        ["HybridSkippedBorder"] = "HybridSkippedBorderColor",
        ["HybridSkippedBackground"] = "HybridSkippedBackgroundColor",
        ["SuccessBackground"] = "SuccessBackgroundColor",
        ["SuccessBorder"] = "SuccessBorderColor",
        ["WarningText"] = "WarningTextColor",
        ["ActiveStatusBackground"] = "ActiveStatusBackgroundColor",
        ["HoverSurface"] = "HoverSurfaceColor",
        ["WarningBorder"] = "WarningBorderColor",
        ["InactiveStatusBackground"] = "InactiveStatusBackgroundColor",
        ["SuccessText"] = "SuccessTextColor",
        ["WarningBackground"] = "WarningBackgroundColor",
        ["Ui153342"] = "Ui153342Color",
        ["Ui176075"] = "Ui176075Color",
        ["Ui226878"] = "Ui226878Color",
        ["Ui006D83"] = "Ui006D83Color",
        ["Ui007E9B"] = "Ui007E9BColor",
        ["Ui00D8E8"] = "Ui00D8E8Color",
        ["Ui061E2D"] = "Ui061E2DColor",
        ["Ui063C32"] = "Ui063C32Color",
        ["Ui071724"] = "Ui071724Color",
        ["Ui087C96"] = "Ui087C96Color",
        ["Ui12404D"] = "Ui12404DColor",
        ["Ui126C55"] = "Ui126C55Color",
        ["Ui13B98A"] = "Ui13B98AColor",
        ["Ui238B91"] = "Ui238B91Color",
        ["Ui28788A"] = "Ui28788AColor",
        ["Ui35D89E"] = "Ui35D89EColor",
        ["Ui49371F"] = "Ui49371FColor",
        ["Ui55E6B7"] = "Ui55E6B7Color",
        ["Ui56D8E6"] = "Ui56D8E6Color",
        ["Ui56E6B7"] = "Ui56E6B7Color",
        ["Ui851C29"] = "Ui851C29Color",
        ["UiB8F7E5"] = "UiB8F7E5Color",
        ["UiC58D36"] = "UiC58D36Color",
        ["UiC83D47"] = "UiC83D47Color",
        ["UiDBEAF3"] = "UiDBEAF3Color",
        ["UiDFFFF4"] = "UiDFFFF4Color",
        ["UiE7FFF5"] = "UiE7FFF5Color",
        ["UiFFC04D"] = "UiFFC04DColor",
        ["UiFFFFC04D"] = "UiFFFFC04DColor",
        ["AreaMatchOverlay"] = "AreaMatchOverlayColor",
        ["AreaMismatchOverlay"] = "AreaMismatchOverlayColor",
        ["AreaSelectionOverlay"] = "AreaSelectionOverlayColor",
        ["AreaSelectionBorder"] = "AreaSelectionBorderColor",
        ["AreaLabelBackground"] = "AreaLabelBackgroundColor",
        ["IconHalo"] = "IconHaloColor",
        ["CancelText"] = "CancelTextColor",
        ["FlagWhite"] = "FlagWhiteColor",
        ["LetterboxMatte"] = "LetterboxMatteColor",
        ["CancelFillTop"] = "CancelFillTopColor",
        ["CancelFillBottom"] = "CancelFillBottomColor",
        ["CancelEdge"] = "CancelEdgeColor",
        ["ClearSurface"] = "ClearSurfaceColor",
        ["FlagStripeRed"] = "FlagStripeRedColor",
        ["FlagCantonBlue"] = "FlagCantonBlueColor",
        ["GeneratorSelectorFill"] = "GeneratorSelectorFillColor",
        ["GeneratorSelectorBorder"] = "GeneratorSelectorBorderColor",
        ["GeneratorSelectorText"] = "GeneratorSelectorTextColor",
        ["Bg"] = "BgColor", ["Panel"] = "PanelColor", ["Panel2"] = "Panel2Color",
        ["Accent"] = "AccentColor", ["AccentDark"] = "AccentDarkColor",
        ["TextMain"] = "TextColor", ["TextMuted"] = "MutedColor", ["StatusTitle"] = "StatusTitleColor"
    };

    private static Design ReadStandardDesign()
    {
        using var stream = typeof(ColorThemes).Assembly.GetManifestResourceStream("DDVT.StandardDesign.json")
            ?? throw new InvalidOperationException("Missing standard design resource.");
        using var doc = JsonDocument.Parse(stream, DesignJsonOptions);
        var colors = doc.RootElement.GetProperty("Colors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.Ordinal);
        return new Design("Standard", colors);
    }
    private static List<Design> ReadDesigns()
    {
        var allowedColors = ReadStandardDesign().Colors.Keys.ToHashSet(StringComparer.Ordinal);
        var designs = new List<Design>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Standard" };
        try
        {
            if (!Directory.Exists(DirectoryPath)) return designs;
            foreach (string file in Directory.EnumerateFiles(DirectoryPath, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (new FileInfo(file).Length > 262144) continue;
                    using var json = JsonDocument.Parse(File.ReadAllText(file), DesignJsonOptions);
                    var root = json.RootElement;
                    string? name = root.GetProperty("Name").GetString()?.Trim();
                    if (string.IsNullOrWhiteSpace(name) || !root.TryGetProperty("Colors", out var colors) ||
                        colors.ValueKind != JsonValueKind.Object) continue;
                    var values = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var color in colors.EnumerateObject())
                    {
                        if (!allowedColors.Contains(color.Name)) throw new FormatException();
                        string? value = color.Value.GetString();
                        if (value is null || !Regex.IsMatch(value, @"^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$"))
                            throw new FormatException();
                        values.Add(color.Name, value);
                    }
                    if (values.ContainsKey("SurfaceWindow") && values.ContainsKey("TextPrimary") && values.ContainsKey("BorderDefault") && names.Add(name)) designs.Add(new(name, values));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                                           KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return designs;
    }

    internal static IReadOnlyList<(string Id, string Label)> All =>
        new[] { ("Standard", "Standard") }.Concat(ReadDesigns().Select(d => (d.Name, d.Name))).ToArray();

    private static string? FindDesignFile(string name)
    {
        if (!Directory.Exists(DirectoryPath)) return null;
        foreach (string file in Directory.EnumerateFiles(DirectoryPath, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file), DesignJsonOptions);
                if (doc.RootElement.TryGetProperty("Name", out var n) && string.Equals(n.GetString()?.Trim(), name, StringComparison.OrdinalIgnoreCase)) return file;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        }
        return null;
    }

    internal static int GetTextShadow(string? name)
    {
        static int Level(string? value) => value switch { "None" => 0, "Strong" => 2, "Glow" => 3, _ => 1 };
        try
        {
            bool standard = string.IsNullOrEmpty(name) || string.Equals(name, "Standard", StringComparison.OrdinalIgnoreCase);
            string json;
            if (standard)
            {
                if (int.TryParse(AppSettings.LoadModule("Options")["TextShadow"]?.ToString(), out int level))
                    return Math.Clamp(level, 0, 3);
                using var stream = typeof(ColorThemes).Assembly.GetManifestResourceStream("DDVT.StandardDesign.json");
                if (stream is null) return 0;
                using var reader = new StreamReader(stream);
                json = reader.ReadToEnd();
            }
            else
            {
                string? file = FindDesignFile(name!);
                if (file is null) return 1;
                json = File.ReadAllText(file);
            }
            var root = System.Text.Json.Nodes.JsonNode.Parse(json, documentOptions: DesignJsonOptions)!.AsObject();
            return Level((root["Effects"] as System.Text.Json.Nodes.JsonObject)?["TextShadow"]?.GetValue<string>()
                ?? root["TextShadow"]?.GetValue<string>());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return 1; }
    }
    internal static string? SaveTextShadow(string name, int level)
    {
        level = Math.Clamp(level, 0, 3);
        if (string.IsNullOrEmpty(name) || string.Equals(name, "Standard", StringComparison.OrdinalIgnoreCase)) return AppSettings.SaveModuleValue("Options", "TextShadow", level);
        try
        {
            string file = FindDesignFile(name) ?? throw new IOException("Design file not found.");
            var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file), documentOptions: DesignJsonOptions)!.AsObject();
            var effects = root["Effects"] as System.Text.Json.Nodes.JsonObject;
            if (effects is null) { effects = new(); root["Effects"] = effects; }
            root.Remove("TextShadow");
            effects["TextShadow"] = new[] { "None", "Subtle", "Strong", "Glow" }[level];
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, FormatDesignJson(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })));
                File.Move(temp, file, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return ex.Message; }
    }
    internal static string Normalize(string? id)
    {
        id = id switch { "Bernstein" => "Amber", "Ozean" => "Ocean", "Porzellan" => "Light", "Porcelain" => "Light", _ => id };
        return All.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)).Id ?? "Standard";
    }
    internal static void Apply(string? id)
    {
        id = Normalize(id);
        var resources = Application.Current.Resources.MergedDictionaries;
        _standard ??= resources[0];
        var design = id == "Standard" ? ReadStandardDesign() : ReadDesigns().FirstOrDefault(d => string.Equals(d.Name, id, StringComparison.OrdinalIgnoreCase));
        WordmarkBrush = new LinearGradientBrush((Color)_standard["WordmarkStartColor"], (Color)_standard["WordmarkEndColor"], 0);
        if (design is not null &&
            design.Colors.TryGetValue("WordmarkStart", out var start) &&
            design.Colors.TryGetValue("WordmarkEnd", out var end))
        {
            WordmarkBrush = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(start)!,
                (Color)ColorConverter.ConvertFromString(end)!, 0);
        }

        var dictionary = new ResourceDictionary();
        var originals = new Dictionary<string, Color>(StringComparer.Ordinal);
        var explicitColors = new Dictionary<string, Color>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in _standard)
        {
            if (entry.Key is not string key || entry.Value is not Color original) continue;
            originals[key] = original;
            if (design is not null && design.Colors.TryGetValue((DesignColorNames.For(key)), out string? value))
            {
                var color = (Color)ColorConverter.ConvertFromString(value)!;
                explicitColors[key] = original.A < 255 ? Color.FromArgb(original.A, color.R, color.G, color.B) : color;
            }
        }
        foreach (var (key, original) in originals)
            dictionary[key] = explicitColors.GetValueOrDefault(key, original);        foreach (DictionaryEntry entry in _standard)
        {
            if (entry.Key is not string key || entry.Value is not SolidColorBrush) continue;
            string? colorKey = BrushColors.TryGetValue(key, out var named) ? named :
                key.StartsWith("ThemeBrush_", StringComparison.Ordinal) ? "ThemeColor_" + key[11..] : null;
            if (colorKey is not null && dictionary[colorKey] is Color color)
            {
                var brush = new SolidColorBrush(color);

                dictionary[key] = brush;
            }
        }
        dictionary["HeadingText"] = new SolidColorBrush(design is not null &&
            design.Colors.TryGetValue("AccentPrimary", out string? heading)
            ? (Color)ColorConverter.ConvertFromString(heading)! : ((SolidColorBrush)dictionary["AccentPrimary"]).Color);
        static Color MixGlass(Color source, Color highlight, double amount) => Color.FromRgb(
            (byte)(source.R + (highlight.R - source.R) * amount),
            (byte)(source.G + (highlight.G - source.G) * amount),
            (byte)(source.B + (highlight.B - source.B) * amount));
        Color background = (Color)dictionary["BgColor"];
        var effects = GetEffects(id);
        InfoBadgeAnimatedOutline.SetDuration(effects.MetadataBadgeDuration);
        InfoBadgeAnimatedOutline.SetEnabled(effects.AnimatedMetadataBadgeBorder);
        bool glassEnabled = effects.GlassEffects;
        bool staticGloss = effects.StaticGloss;
        bool hoverGloss = effects.TileHoverGloss;
        double glassStrength = effects.GlassIntensity / 100.0;
        double glossStrength = effects.StaticGlossIntensity / 100.0;
        dictionary["DdvtVectorVisibility"] = effects.VectorGraphics ? Visibility.Visible : Visibility.Collapsed;
        dictionary["DdvtTileHoverEnabled"] = hoverGloss;
        dictionary["DdvtTileHoverStopOnLeave"] = effects.TileHoverStopOnLeave;
        dictionary["DdvtTileHoverDuration"] = effects.TileHoverDuration;
        // Independent design colors for surfaces and badge states.
        var palette = design?.Colors ?? ReadStandardDesign().Colors;
        var defaults = ReadStandardDesign().Colors;
        foreach (string key in new[] { "SurfaceTile", "BadgeIdleBorder", "BadgeIdleText", "BadgeWorkingBorder", "BadgeWorkingText" })
        {
            string value = palette.TryGetValue(key, out var selected) ? selected : defaults[key];
            dictionary[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)!);
        }
        // Design names used by older views resolve to the existing shared brushes.
        dictionary["BadgeSkippedText"] = dictionary["HybridSkippedText"];
        dictionary["BadgeSkippedBorder"] = dictionary["HybridSkippedBorder"];
        dictionary["BadgeSkippedBackground"] = dictionary["HybridSkippedBackground"];
        foreach (string key in new[] { "PlaceholderText" })
        {
            string value = palette.TryGetValue(key, out var own) ? own :
                palette.TryGetValue("TextSecondary", out var secondary) ? secondary : defaults[key];
            dictionary["Palette" + key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)!);
        }
        foreach (var (key, source) in ComponentPalette.Sources)
        {
            string value = key != "SwitchOnBorder" && palette.TryGetValue(key, out var own) ? own :
                palette.TryGetValue(source, out var shared) ? shared : defaults[source];
            dictionary["Palette" + key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)!);
        }
        Color accent = (Color)dictionary["AccentColor"];
        Color AdjustTint(int level) => MixGlass(accent, level < 0 ? Colors.Black : Colors.White, Math.Abs(level) / 100.0);
        Color glossTint = AdjustTint(effects.GlossTintLevel);
        Color glassTint = AdjustTint(effects.GlassTintLevel);
        // Permanent, theme-colored bevel. Glass and gloss remain independent
        // overlays controlled by their existing design settings.
        bool darkSurface = Math.Max(background.R, Math.Max(background.G, background.B)) < 100;
        var bevel = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        bevel.GradientStops.Add(new GradientStop(Color.FromArgb(darkSurface ? (byte)42 : (byte)24, accent.R, accent.G, accent.B), 0));
        bevel.GradientStops.Add(new GradientStop(Colors.Transparent, 0.48));
        bevel.GradientStops.Add(new GradientStop(Color.FromArgb(darkSurface ? (byte)48 : (byte)20, 0, 0, 0), 1));
        bevel.Freeze();
        var bevelEdge = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        bevelEdge.GradientStops.Add(new GradientStop(Color.FromArgb(125, accent.R, accent.G, accent.B), 0));
        bevelEdge.GradientStops.Add(new GradientStop(Color.FromArgb(35, accent.R, accent.G, accent.B), 0.52));
        bevelEdge.GradientStops.Add(new GradientStop(Color.FromArgb(75, accent.R, accent.G, accent.B), 1));
        bevelEdge.Freeze();
        dictionary["DdvtSurfaceBevel"] = bevel;
        dictionary["DdvtSurfaceBevelEdge"] = bevelEdge;
        dictionary["DdvtBackgroundVectorGlow"] = new System.Windows.Media.Effects.DropShadowEffect { Color = accent, ShadowDepth = 0, BlurRadius = 24, Opacity = effects.VectorGraphics && effects.VectorGlow ? effects.VectorGlowIntensity / 100.0 : 0 };
        dictionary["DdvtInputVectorGlow"] = new System.Windows.Media.Effects.DropShadowEffect { Color = accent, ShadowDepth = 0, BlurRadius = 4, Opacity = effects.VectorGlow ? effects.VectorGlowIntensity / 100.0 : 0 };
        dictionary["DdvtFrameGlow"] = new System.Windows.Media.Effects.DropShadowEffect { Color = accent, ShadowDepth = 0, BlurRadius = 4, Opacity = effects.VectorGlow ? effects.VectorGlowIntensity / 100.0 : 0 };
        Color glossHighlight = (Color)dictionary["ThemeColor_A9FFFFFF"];
        Color glossTransparent = (Color)dictionary["ThemeColor_00FFFFFF"];
        SolidColorBrush Flat(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
        var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        bool darkTheme = Math.Max(background.R, Math.Max(background.G, background.B)) < 100;
        Color sheenHighlight = MixGlass(glossTint, Colors.White, darkTheme ? .55 : .35);
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round((darkTheme ? 65 : 48) * glossStrength),
            sheenHighlight.R, sheenHighlight.G, sheenHighlight.B), 0));
        sheen.GradientStops.Add(new GradientStop(Colors.Transparent, .43));
        sheen.GradientStops.Add(new GradientStop(Colors.Transparent, .75));
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(24 * glossStrength), glossTint.R, glossTint.G, glossTint.B), 1));
        sheen.Freeze();
        var glassDepth = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        glassDepth.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(45 * glassStrength), background.R, background.G, background.B), 0));
        glassDepth.GradientStops.Add(new GradientStop(Colors.Transparent, .52));
        glassDepth.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(48 * glassStrength), glassTint.R, glassTint.G, glassTint.B), 1));
        glassDepth.Freeze();
        dictionary["DdvtControlGlassSheen"] = glassEnabled ? glassDepth : Flat(Colors.Transparent);
        dictionary["DdvtControlStaticGloss"] = staticGloss ? sheen : Flat(Colors.Transparent);
        Color startTop = MixGlass(accent, Colors.White, .24);
        Color startBottom = MixGlass(accent, Colors.Black, darkTheme ? .10 : .04);
        var startSurface = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        startSurface.GradientStops.Add(new GradientStop(startTop, 0));
        startSurface.GradientStops.Add(new GradientStop(accent, .46));
        startSurface.GradientStops.Add(new GradientStop(startBottom, 1));
        startSurface.Freeze();
        dictionary["DdvtStartSurface"] = startSurface;
        // The bright start surface needs its own contrast range to keep the shared
        // glass/gloss settings visible against the accent fill.
        var startGlass = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        Color shade = MixGlass(accent, Colors.Black, .65);
        startGlass.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(115 * glassStrength), shade.R, shade.G, shade.B), 0));
        startGlass.GradientStops.Add(new GradientStop(Colors.Transparent, .48));
        startGlass.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(95 * glassStrength), shade.R, shade.G, shade.B), 1));
        startGlass.Freeze();
        var startGloss = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        Color light = MixGlass(glossTint, Colors.White, .75);
        startGloss.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(150 * glossStrength), light.R, light.G, light.B), 0));
        startGloss.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(85 * glossStrength), light.R, light.G, light.B), .27));
        startGloss.GradientStops.Add(new GradientStop(Colors.Transparent, .48));
        startGloss.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        startGloss.Freeze();
        dictionary["DdvtStartGlass"] = glassEnabled ? startGlass : Flat(Colors.Transparent);
        dictionary["DdvtStartGloss"] = staticGloss ? startGloss : Flat(Colors.Transparent);
        // Rotate the shared surface effects across the width of vertical scrollbars.
        static Brush ScrollEffectAcrossWidth(Brush source)
        {
            var rotated = source.CloneCurrentValue();
            rotated.RelativeTransform = new RotateTransform(-90, 0.5, 0.5);
            rotated.Freeze();
            return rotated;
        }
        static Brush RotateHandleEffect(Brush source)
        {
            var rotated = source.CloneCurrentValue();
            rotated.RelativeTransform = new RotateTransform(90, 0.5, 0.5);
            rotated.Freeze();
            return rotated;
        }
        dictionary["DdvtPairHandleGlass"] = RotateHandleEffect((Brush)dictionary["DdvtControlGlassSheen"]);
        dictionary["DdvtPairHandleGloss"] = RotateHandleEffect((Brush)dictionary["DdvtControlStaticGloss"]);
        dictionary["DdvtVerticalScrollGlass"] = ScrollEffectAcrossWidth((Brush)dictionary["DdvtControlGlassSheen"]);
        dictionary["DdvtVerticalScrollGloss"] = ScrollEffectAcrossWidth((Brush)dictionary["DdvtControlStaticGloss"]);
        dictionary["DdvtTileStaticGloss"] = dictionary["DdvtControlStaticGloss"];
        dictionary["DdvtTileGlass"] = dictionary["DdvtControlGlassSheen"];

        // Surfaces share the same optional effects used by control templates.
        Brush Surface(Color color, bool includeGloss = true)
        {
            if (!glassEnabled && (!staticGloss || !includeGloss)) return Flat(color);
            var drawing = new DrawingGroup();
            var bounds = new Rect(0, 0, 1, 1);
            drawing.Children.Add(new GeometryDrawing(Flat(color), null, new RectangleGeometry(bounds)));
            if (glassEnabled) drawing.Children.Add(new GeometryDrawing(glassDepth, null, new RectangleGeometry(bounds)));
            if (staticGloss && includeGloss) drawing.Children.Add(new GeometryDrawing(sheen, null, new RectangleGeometry(bounds)));
            var brush = new DrawingBrush(drawing) { Stretch = Stretch.Fill };
            brush.Freeze();
            return brush;
        }
        Color tileBase = ((SolidColorBrush)dictionary["SurfaceTile"]).Color;
        dictionary["DdvtTileSurface"] = new SolidColorBrush(tileBase);
        dictionary["DdvtTileHover"] = dictionary["PaletteTileHover"];
        dictionary["DdvtCancelRed"] = Flat((Color)dictionary["CancelFillBottomColor"]);
        dictionary["DdvtScrollThumbGlass"] = new SolidColorBrush((Color)dictionary["ThemeColor_193847"]);
        dictionary["DdvtScrollTrackGlass"] = new SolidColorBrush((Color)dictionary["ThemeColor_081925"]);
        dictionary["DdvtPrimaryGlass"] = Flat((Color)dictionary["ThemeColor_00B9CE"]);
        var hoverReflection = new LinearGradientBrush { StartPoint = new Point(0, .3), EndPoint = new Point(1, .7) };
        hoverReflection.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        hoverReflection.GradientStops.Add(new GradientStop(Color.FromArgb(0, glossTransparent.R, glossTransparent.G, glossTransparent.B), .38));
        hoverReflection.GradientStops.Add(new GradientStop(Color.FromArgb(hoverGloss ? (byte)55 : (byte)0, sheenHighlight.R, sheenHighlight.G, sheenHighlight.B), .50));
        hoverReflection.GradientStops.Add(new GradientStop(Color.FromArgb(0, glossTransparent.R, glossTransparent.G, glossTransparent.B), .62));
        hoverReflection.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        hoverReflection.Freeze();
        dictionary["DdvtTileHoverReflection"] = hoverReflection;
        var depth = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        depth.GradientStops.Add(new GradientStop(glassEnabled ? Color.FromArgb((byte)Math.Round(85 * glassStrength), background.R, background.G, background.B) : Colors.Transparent, 0));
        depth.GradientStops.Add(new GradientStop(Colors.Transparent, .55));
        depth.GradientStops.Add(new GradientStop(glassEnabled ? Color.FromArgb((byte)Math.Round(48 * glassStrength), glassTint.R, glassTint.G, glassTint.B) : Colors.Transparent, 1));
        depth.Freeze();
        dictionary["DdvtInputDepth"] = depth;
        dictionary["DdvtInputGloss"] = staticGloss ? sheen : Flat(Colors.Transparent);
        Color placeholder = ((SolidColorBrush)dictionary["PalettePlaceholderText"]).Color;
        dictionary["DdvtPlaceholderDepthText"] = Surface(placeholder, includeGloss: false);
        dictionary["DdvtStatusGlass"] = Surface(((SolidColorBrush)dictionary["Panel"]).Color);
        foreach (string key in new[] { "ActiveStatusBackground", "InactiveStatusBackground", "SuccessBackground", "HybridSkippedBackground" })
            if (dictionary[key] is SolidColorBrush stateBrush)
                dictionary[key + "Glass"] = Surface(stateBrush.Color);
        dictionary["DdvtStageGlass"] = Surface(((SolidColorBrush)dictionary["Panel2"]).Color);
        // C3 is the permanent base finish. Shared effects add to it independently.
        Color progress = ((SolidColorBrush)dictionary["PaletteProgressFill"]).Color;
        Color progressDark = ((SolidColorBrush)dictionary["PaletteProgressFillDark"]).Color;
        double shine = staticGloss ? effects.StaticGlossIntensity / 100.0 : 0;
        double depthStrength = glassEnabled ? effects.GlassIntensity / 100.0 : 0;
        Color progressHighlight = effects.GlossTintLevel == 0 ? Colors.White : MixGlass(glossTint, Colors.White, .35);
        Color BaseLight(double amount)
        {
            Color baseline = MixGlass(progress, Colors.White, amount);
            return MixGlass(baseline, progressHighlight, .12 * shine * (1 - amount));
        }
        var progressGloss = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        progressGloss.GradientStops.Add(new GradientStop(BaseLight(.16), 0));
        progressGloss.GradientStops.Add(new GradientStop(BaseLight(.12), .15));
        progressGloss.GradientStops.Add(new GradientStop(BaseLight(.05), .38));
        progressGloss.GradientStops.Add(new GradientStop(MixGlass(progress, progressHighlight, .10 * shine), .48));
        progressGloss.GradientStops.Add(new GradientStop(MixGlass(progressDark, progress, .12 * shine), .51));
        progressGloss.GradientStops.Add(new GradientStop(MixGlass(progressDark, progress, .72 * (1 - depthStrength)), .78));
        progressGloss.GradientStops.Add(new GradientStop(MixGlass(progress, progressHighlight, .04 + .10 * shine), 1));
        progressGloss.Freeze();
        dictionary["DdvtProgressFill"] = progressGloss;
        dictionary["DdvtProgressTrack"] = Surface(((SolidColorBrush)dictionary["PaletteProgressTrack"]).Color);
        // Preserve references held by generated inlines, then invalidate dynamic
        // resources together, including frozen brushes and template gradients.
        if (_live is not null)
        {
            foreach (string key in dictionary.Keys.Cast<string>().ToArray())
            {
                if (dictionary[key] is SolidColorBrush next &&
                    _live[key] is SolidColorBrush current && !current.IsFrozen)
                {
                    current.Color = next.Color;
                    dictionary[key] = current;
                }
            }
        }
        resources[0] = dictionary;
        _live = dictionary;
        TextShadowSettings.Apply(GetTextShadow(id));
    }
}



















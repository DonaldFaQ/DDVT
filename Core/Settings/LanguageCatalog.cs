using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DDVT.Toolset.Core.Settings;

/// <summary>English source text doubles as the lookup key and built-in fallback.</summary>
internal static class LanguageCatalog
{
    internal sealed record Pack(string Code, string Name, string Region, IReadOnlyDictionary<string, string> Strings);
    private static readonly Regex Placeholder = new(@"\{\d+\}", RegexOptions.CultureInvariant);
    internal static IReadOnlyList<Pack> Languages { get; } = Load();
    internal static Pack Current { get; private set; } = InitialLanguage();

    private static Pack InitialLanguage()
    {
        Pack? Find(string? code) => Languages.FirstOrDefault(p =>
            p.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        var system = CultureInfo.CurrentUICulture;
        return Find(AppSettings.LoadLanguage()) ?? Find(system.Name) ??
            Find(system.TwoLetterISOLanguageName) ?? Languages[0];
    }

    internal static void Select(Pack language) => Current = language;

    public static string T(string english) => Current.Strings.TryGetValue(english, out var text) ? text : english;

    public static string T(string english, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, T(english), values);

    private static bool Valid(string english, string? translation)
    {
        if (string.IsNullOrWhiteSpace(english) || string.IsNullOrWhiteSpace(translation) ||
            translation.Contains('\0') || translation.Contains('|') && !english.Contains('|')) return false;
        // Only simple indexed placeholders are accepted. Do not interpret arbitrary format strings.
        string rest = Placeholder.Replace(translation, "");
        return !rest.Contains('{') && !rest.Contains('}') &&
            Placeholder.Matches(english).Select(m => m.Value).Order()
                .SequenceEqual(Placeholder.Matches(translation).Select(m => m.Value).Order());
    }

    // Strings contains translations. Older packages with module sections remain supported.
    private static void ReadStrings(JsonElement section, Dictionary<string, string> strings)
    {
        foreach (var pair in section.EnumerateObject())
        {
            if (pair.Value.ValueKind == JsonValueKind.Object)
                ReadStrings(pair.Value, strings);
            else if (pair.Value.ValueKind == JsonValueKind.String && pair.Value.GetString() is { } value &&
                     Valid(pair.Name, value))
                strings[pair.Name] = value;
        }
    }

    private static IReadOnlyList<Pack> Load()
    {
        var languages = new List<Pack> { new("en", "English", "US", new Dictionary<string, string>()) };
        string directory = Path.Combine(AppSettings.ExecutableDirectory, "languages");
        if (!Directory.Exists(directory)) return languages;
        string[] files;
        try { files = Directory.GetFiles(directory, "*.localized_text"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return languages; }

        foreach (var path in files.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string code = Path.GetFileNameWithoutExtension(path);
            if (!Regex.IsMatch(code, @"^[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$") ||
                languages.Any(p => p.Code.Equals(code, StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(path));
                if (json.RootElement.ValueKind != JsonValueKind.Object) continue;
                string? name = null;
                if (json.RootElement.TryGetProperty("Language", out var header))
                {
                    if (header.ValueKind == JsonValueKind.String) name = header.GetString();
                    else if (header.ValueKind == JsonValueKind.Object && header.TryGetProperty("Name", out var title) && title.ValueKind == JsonValueKind.String)
                        name = title.GetString();
                }
                string region = code.ToUpperInvariant();
                try
                {
                    var culture = CultureInfo.GetCultureInfo(code);
                    if (string.IsNullOrWhiteSpace(name)) name = culture.NativeName;
                    var specific = culture.IsNeutralCulture ? CultureInfo.CreateSpecificCulture(culture.Name) : culture;
                    region = new RegionInfo(specific.Name).TwoLetterISORegionName;
                }
                catch (ArgumentException) { }
                name = string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) ? code : name.Trim();
                var strings = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var property in json.RootElement.EnumerateObject())
                    if (!property.NameEquals("Language"))
                    {
                        if (property.Value.ValueKind == JsonValueKind.Object) ReadStrings(property.Value, strings);
                        else if (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { } value && Valid(property.Name, value)) strings[property.Name] = value;
                    }
                if (strings.Count > 0) languages.Add(new(code, name, region, strings));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
            {
                // Ignore unreadable language packages.
            }
        }
        return languages;
    }
}

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

public sealed record ChapterTitle(string Language, string Title);

public static class ChapterLanguages
{
    private static readonly Dictionary<string, string> IsoCodes = BuildIsoCodes();

    private static Dictionary<string, string> BuildIsoCodes()
    {
        var codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
        {
            string two = culture.TwoLetterISOLanguageName;
            if (two.Length != 2) continue;
            codes.TryAdd(two, two);
            codes.TryAdd(culture.ThreeLetterISOLanguageName, two);
        }
        foreach (var pair in new Dictionary<string,string> {
            ["ger"]="de", ["fre"]="fr", ["chi"]="zh", ["dut"]="nl", ["cze"]="cs",
            ["gre"]="el", ["rum"]="ro", ["slo"]="sk", ["wel"]="cy", ["alb"]="sq",
            ["arm"]="hy", ["baq"]="eu", ["bur"]="my", ["geo"]="ka", ["ice"]="is",
            ["mac"]="mk", ["mao"]="mi", ["may"]="ms", ["per"]="fa", ["tib"]="bo"
        }) codes[pair.Key] = pair.Value;
        return codes;
    }

    public static string Normalize(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return "und";
        string code = language.Trim().ToLowerInvariant();
        if (IsoCodes.TryGetValue(code, out var shortCode)) return shortCode;
        // Preserve regional distinctions in BCP 47 tags.
        int separator = code.IndexOf('-');
        if (separator > 0 && IsoCodes.TryGetValue(code[..separator], out shortCode))
            return shortCode + code[separator..];
        return code;
    }

    public static async Task<IReadOnlyList<ChapterInfo>> ReadMatroskaAsync(
        string path, ToolLocator tools, ProcessRunner runner, CancellationToken token)
    {
        if (!new[] { ".mkv", ".mka", ".webm", ".mks" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            return Array.Empty<ChapterInfo>();
        string? extract = tools.Find("mkvextract.exe");
        if (extract is null) return Array.Empty<ChapterInfo>();
        using var tempOperation = TempArtifactRegistry.BeginOperation();
        string temp = Path.Combine(tempOperation.DirectoryPath, "chapters.xml");
        try
        {
            var result = await runner.RunAsync(extract, new[] { path, "chapters", temp }, cancellationToken: token);
            if (result.ExitCode != 0 || !File.Exists(temp)) return Array.Empty<ChapterInfo>();
            using var reader = XmlReader.Create(temp, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            var document = XDocument.Load(reader);
            static string Name(XElement e) => e.Name.LocalName;
            static string? Child(XElement e, string name) => e.Elements().FirstOrDefault(c => Name(c) == name)?.Value.Trim();
            var editions = document.Descendants().Where(e => Name(e) == "EditionEntry").ToList();
            var edition = editions.FirstOrDefault(e => Child(e, "EditionFlagDefault") == "1") ?? editions.FirstOrDefault();
            if (edition is null) return Array.Empty<ChapterInfo>();
            var chapters = new List<ChapterInfo>();
            foreach (var atom in edition.Descendants().Where(e => Name(e) == "ChapterAtom"))
            {
                string? stamp = Child(atom, "ChapterTimeStart");
                if (stamp is null) continue;
                int dot = stamp.IndexOf('.');
                if (dot >= 0 && stamp.Length - dot - 1 > 7) stamp = stamp[..(dot + 8)];
                if (!TimeSpan.TryParse(stamp, CultureInfo.InvariantCulture, out var time) || time < TimeSpan.Zero) continue;
                var titles = new List<ChapterTitle>();
                foreach (var display in atom.Elements().Where(e => Name(e) == "ChapterDisplay"))
                {
                    string title = Child(display, "ChapterString") ?? "";
                    var languages = display.Elements().Where(e => Name(e) is "ChapLanguageIETF" or "ChapterLanguageIETF")
                        .Select(e => e.Value.Trim()).Where(v => v.Length > 0).ToList();
                    if (languages.Count == 0)
                        languages = display.Elements().Where(e => Name(e) == "ChapterLanguage")
                            .Select(e => e.Value.Trim()).Where(v => v.Length > 0).ToList();
                    if (languages.Count == 0) languages.Add("und");
                    foreach (string language in languages)
                    {
                        var entry = new ChapterTitle(Normalize(language), title);
                        if (!titles.Contains(entry)) titles.Add(entry);
                    }
                }
                chapters.Add(new ChapterInfo(time.TotalSeconds, "", "") { Titles = titles });
            }
            return chapters.OrderBy(c => c.StartSeconds).ToArray();
        }
        catch (Exception ex) when (ex is IOException or XmlException or System.ComponentModel.Win32Exception)
        {
            return Array.Empty<ChapterInfo>();
        }
        finally { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}

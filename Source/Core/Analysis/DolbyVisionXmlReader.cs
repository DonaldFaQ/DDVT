using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DDVT.Toolset.Core.Analysis;

internal sealed record DolbyVisionXmlSummary(string? Profile, IReadOnlyList<string> Levels,
    IReadOnlyList<KeyValuePair<string, string>> Fields)
{
    public string? Author { get; init; }
    public string? Software { get; init; }
    public string? SoftwareVersion { get; init; }
    public string? XmlVersion { get; init; }
    public string? DmVersion { get; init; }
    public string? CmVersion { get; init; }
    public string? EditRate { get; init; }
    public long? Frames { get; init; }
    public int Shots { get; init; }
}

internal static class DolbyVisionXmlReader
{
    internal static DolbyVisionXmlSummary Read(string path, CancellationToken token, Action<double>? progress = null)
    {
        using var file = File.OpenRead(path);
        using var stream = new ProgressReadStream(file, progress);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true
        });
        var levels = new SortedDictionary<int, List<KeyValuePair<string, string>>>();
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var parents = new Dictionary<int, string>();
        string? profile = null;
        bool dolby = false, haveDuration = false;
        long frames = 0;
        int shots = 0;
        string ReadValue()
        {
            using var subtree = reader.ReadSubtree();
            return XElement.Load(subtree).Value.Trim();
        }
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (reader.NodeType != XmlNodeType.Element) continue;
            string name = reader.LocalName;
            int depth = reader.Depth;
            parents[depth] = name;
            if (name.Equals("DolbyLabsMDF", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("DolbyVision", StringComparison.OrdinalIgnoreCase) ||
                reader.NamespaceURI.Contains("dolby", StringComparison.OrdinalIgnoreCase))
            {
                dolby = true;
                string? attr = reader.GetAttribute("profile") ?? reader.GetAttribute("Profile");
                if (attr is not null && Regex.IsMatch(attr, @"^\d{1,2}$")) profile ??= attr;
            }
            if (name.Equals("Shot", StringComparison.OrdinalIgnoreCase)) { shots++; continue; }
            if (name.Equals("Duration", StringComparison.OrdinalIgnoreCase) && depth >= 2 &&
                parents.GetValueOrDefault(depth - 1) == "Record" && parents.GetValueOrDefault(depth - 2) == "Shot")
            {
                if (long.TryParse(ReadValue(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long duration) &&
                    duration > 0 && frames <= long.MaxValue - duration) { frames += duration; haveDuration = true; }
                continue;
            }
            if (name.Equals("DVProfile", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("DolbyVisionProfile", StringComparison.OrdinalIgnoreCase))
            {
                string value = ReadValue();
                if (Regex.IsMatch(value, @"^\d{1,2}$")) profile ??= value;
                continue;
            }
            if ((name is "Author" or "Software" or "SoftwareVersion" or "DMVersion" or "CMVersion" or "EditRate" ||
                (name == "Version" && depth == 1)) && !values.ContainsKey(name))
            {
                values[name] = ReadValue();
                continue;
            }
            var match = Regex.Match(name, @"^Level(1|2|3|4|5|6|8|9|10|11|254|255)$", RegexOptions.IgnoreCase);
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out int level) || levels.ContainsKey(level)) continue;
            using var levelReader = reader.ReadSubtree();
            var element = XElement.Load(levelReader);
            foreach (var child in element.Descendants().Where(e => !e.HasElements))
                if (child.Name.LocalName is "DMVersion" or "CMVersion" && !values.ContainsKey(child.Name.LocalName))
                    values[child.Name.LocalName] = child.Value.Trim();
            levels[level] = element.Descendants().Where(e => !e.HasElements && !string.IsNullOrWhiteSpace(e.Value))
                .Take(24).Select(e => new KeyValuePair<string, string>($"L{level} · {e.Name.LocalName}", e.Value.Trim())).ToList();
        }
        if (!dolby && levels.Count < 2)
            throw new InvalidDataException(T("The XML file could not be recognized as Dolby Vision metadata."));
        return new(profile, levels.Keys.Select(n => $"L{n}").ToArray(), levels.Values.SelectMany(v => v).ToArray())
        {
            Author = values.GetValueOrDefault("Author"), Software = values.GetValueOrDefault("Software"),
            SoftwareVersion = values.GetValueOrDefault("SoftwareVersion"), XmlVersion = values.GetValueOrDefault("Version"),
            DmVersion = values.GetValueOrDefault("DMVersion"), CmVersion = values.GetValueOrDefault("CMVersion"),
            EditRate = values.GetValueOrDefault("EditRate"), Frames = haveDuration ? frames : null, Shots = shots
        };
    }
}

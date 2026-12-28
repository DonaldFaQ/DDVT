using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DDVT.Toolset.Core.Analysis;

internal static class DdvtLogFormat
{
    internal static string Clean(string? value) => Regex.Replace(value ?? "", @"\x1B\[[0-?]*[ -/]*[@-~]", "")
        .Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    internal static string Heading(string title) => "\r\n── " + title.ToUpperInvariant() + " " +
        new string('─', Math.Max(3, 64 - title.Length)) + "\r\n";

    internal static string Fields(IEnumerable<KeyValuePair<string, string>> fields)
    {
        var entries = fields.ToArray();
        int width = Math.Min(28, entries.Select(f => f.Key.Length).DefaultIfEmpty(0).Max());
        var result = new StringBuilder();
        foreach (var (key, value) in entries)
        {
            string[] lines = Clean(value).Split('\n');
            result.Append("  ").Append(key.PadRight(width)).Append("  ").AppendLine(lines[0]);
            foreach (string line in lines.Skip(1))
                result.Append(' ', width + 4).AppendLine(line);
        }
        return result.ToString();
    }

    internal static string FileName(string path) => Path.GetFileName(path);
    internal static string Timestamp() => DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
}

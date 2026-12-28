using System.Text.Json;
using System.Text.RegularExpressions;

namespace DDVT.Toolset.Core.Settings;

/// <summary>English hints in the portable settings file. The reader accepts JSON comments.</summary>
internal static class SettingsComments
{
    private static readonly Dictionary<string, string> Hints = new(StringComparer.Ordinal)
    {
        ["Language"] = "Installed language, e.g. English (en), German (de)",
        ["Temporary folder"] = "Folder path; empty = default",
        ["MKVToolNix folder"] = "Folder path; empty = default",
        ["Preferred output folder"] = "Folder path; empty = source folder",
        ["Automatic scene-cut analysis"] = "true | false",
        ["Scene-cut analysis mode"] = "Container only | Always",
        ["Variable scene-cut search"] = "true | false; default true",
        ["Scene-cut search range (frames)"] = "100-10000, steps of 100",
        ["Active Area analysis quality"] = "Fast | Standard | Accurate",
        ["Parallel FFmpeg processes"] = "1-10 Fast, 1-15 Standard, 1-20 Accurate",
        ["Always render video preview"] = "true | false",
        ["L5 Editor frame buffer (frames)"] = "0-120, steps of 1; default 48",
        ["Fast mode"] = "true | false",
        ["Stop muxing when the video ends"] = "true | false",
        ["Prefer source video Dolby Vision"] = "true | false",
        ["Prefer source video HDR10+"] = "true | false",
        ["Discard HDR10+ single-file pairs"] = "true | false",
        ["Parallel batch processing"] = "1-10",
        ["Analysis cache limit (MB)"] = "16-4096, steps of 16",
        ["Remember last settings"] = "true | false",
        ["Text shadow"] = "0 None | 1 Subtle | 2 Strong | 3 Glow",
        ["Plot design"] = "DDVT style | Standard style",
        ["Color design"] = "Standard or an installed theme name",
        ["Detailed debug logging"] = "true | false",
        ["MP4Box update build type"] = "Package | Static",
        ["Installed MP4Box build type"] = "Package | Static",
        ["Hide batch notice"] = "true | false"
    };

    private static readonly Regex ScalarLine = new(
        @"^(?<indent>\s*)(?<key>""(?:\\.|[^""\\])*"")\s*:\s*(?<value>""(?:\\.|[^""\\])*""|true|false|null|-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)(?<comma>,?)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static string Add(string json) => string.Join("\n", json.Split('\n').Select(line =>
    {
        var match = ScalarLine.Match(line.TrimEnd('\r'));
        if (!match.Success) return line;
        string key = JsonSerializer.Deserialize<string>(match.Groups["key"].Value)!;
        string hint = Hints.TryGetValue(key, out string? known) ? known :
            key.StartsWith("Check for updates - ", StringComparison.Ordinal) ? "true | false" :
            match.Groups["value"].Value is "true" or "false" ? "true | false" :
            match.Groups["value"].Value.StartsWith('"') ? "Text value" : "Numeric value; range depends on the control";
        return line.TrimEnd('\r') + " // " + hint;
    }));
}

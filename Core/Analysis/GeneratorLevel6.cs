using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

internal static class GeneratorLevel6
{
    internal static async Task ApplyAsync(string bin, string xml, string directory, RpuAnalysis metadata,
        bool analyzeL6, int display, ToolLocator tools, ProcessRunner runner, CancellationToken token)
    {
        double cll, fall;
        if (analyzeL6)
        {
            decimal? xmlCll = null, xmlFall = null;
            using var reader = XmlReader.Create(xml, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            while (reader.Read() && (xmlCll is null || xmlFall is null))
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                if (reader.LocalName == "MaxCLL" && decimal.TryParse(reader.ReadString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var c)) xmlCll = c;
                else if (reader.LocalName == "MaxFALL" && decimal.TryParse(reader.ReadString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) xmlFall = f;
            }
            if (xmlCll is null || xmlFall is null) throw new InvalidDataException(T("Could not read RPU Level 6 metadata."));
            cll = (double)xmlCll.Value;
            fall = (double)xmlFall.Value;
        }
        else
        {
            var light = Regex.Match(metadata.L1ContentLightLevel ?? "",
                @"MaxCLL:\s*(\d+(?:\.\d+)?)\s*nits,\s*MaxFALL:\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
            if (!light.Success || !double.TryParse(light.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out cll) ||
                !double.TryParse(light.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out fall))
                throw new InvalidDataException(T("Could not read RPU Level 6 metadata."));
        }
        (double max, double min) = display switch
        {
            20 or 21 => (1000, 1),
            30 or 31 => (2000, 1),
            7 or 8 => (4000, 50),
            _ => throw new InvalidDataException(T("Invalid mastering display."))
        };
        string output = Path.Combine(directory, "final-level6.bin");
        await new RpuEditor(tools, runner).EditLevel6Async(bin, output, max, min, Math.Floor(cll), Math.Floor(fall), token);
        File.Move(output, bin, true);
    }
}

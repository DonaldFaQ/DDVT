using DDVT.Toolset.Core.Analysis;
using System.Text.RegularExpressions;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private const int MediaInfoLabelWidth = 52;

    private static VideoAnalysisResult WithRpuTrack(VideoAnalysisResult a, RpuTrackResult track)
    {
        var r = track.Analysis;
        return a with
        {
            RpuTracks = new[] { track }, RpuProfile = r?.Profile ?? "N/A",
            RpuElType = r?.ElType, RpuDmVersion = r?.DmVersion ?? "N/A",
            RpuMasteringDisplay = r?.MasteringDisplay ?? "N/A", RpuL1ContentLightLevel = r?.L1ContentLightLevel ?? "N/A",
            RpuL5Offsets = r?.L5Offsets ?? "N/A", RpuL6Metadata = r?.L6Metadata ?? "N/A",
            RpuL2Trims = r?.L2Trims ?? "N/A", RpuL9MasteringDcp = r?.L9MasteringDcp ?? "N/A"
        };
    }
    private static IEnumerable<(string Label, string Value)> RpuReportFields(VideoAnalysisResult a)
    {
        yield return (T("RPU Profile"), a.RpuProfile == "7" && a.RpuElType is "MEL" or "FEL"
            ? a.RpuProfile + " (" + a.RpuElType + ")" : a.RpuProfile);
        yield return (T("RPU DM Version"), a.RpuDmVersion);
        yield return (T("RPU Frames"), a.RpuFrames);

        static string Number(string value)
        {
            var parts = value.Split('.');
            string whole = Regex.Replace(parts[0], @"\B(?=(\d{3})+(?!\d))", " ");
            return parts.Length > 1 ? whole + "." + parts[1] : whole;
        }
        static string Mastering(string? value)
        {
            var match = Regex.Match(value ?? "", @"(?<min>\d+(?:\.\d+)?)\s*/\s*(?<max>\d+(?:\.\d+)?)");
            return match.Success ? $"min: {Number(match.Groups["min"].Value)} cd/m2, max: {Number(match.Groups["max"].Value)} cd/m2"
                : string.IsNullOrWhiteSpace(value) ? "N/A" : value;
        }
        static string Light(string? value, string name)
        {
            var match = Regex.Match(value ?? "", @"\b" + name + @"\s*:\s*(?<n>\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
            return match.Success ? Number(match.Groups["n"].Value) + " cd/m2" : "N/A";
        }

        yield return (T("RPU L1 Mastering Display Luminance"), Mastering(a.RpuMasteringDisplay));
        yield return (T("RPU L1 Maximum Content Light Level"), Light(a.RpuL1ContentLightLevel, "MaxCLL"));
        yield return (T("RPU L1 Average Content Light Level"), Light(a.RpuL1ContentLightLevel, "MaxFALL"));
        yield return (T("RPU L2 Trims"), a.RpuL2Trims);
        string offsets = Regex.Replace(a.RpuL5Offsets ?? "", @"\b(top|bottom|left|right)(?=\s*=)", m =>
            m.Value.ToLowerInvariant() switch
            {
                "top" => T("Top").ToLowerInvariant(),
                "bottom" => T("Bottom").ToLowerInvariant(),
                "left" => T("Left").ToLowerInvariant(),
                _ => T("Right").ToLowerInvariant()
            }, RegexOptions.IgnoreCase);
        yield return (T("RPU L5 Offsets"), offsets);
        yield return (T("RPU L6 Mastering Display Luminance"), Mastering(a.RpuL6Metadata));
        yield return (T("RPU L6 Maximum Content Light Level"), Light(a.RpuL6Metadata, "MaxCLL"));
        yield return (T("RPU L6 Average Content Light Level"), Light(a.RpuL6Metadata, "MaxFALL"));
        yield return (T("RPU L9 Mastering Primaries"), a.RpuL9MasteringDcp);
    }
}
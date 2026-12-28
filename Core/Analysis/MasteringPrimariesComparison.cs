using System.Text.RegularExpressions;

namespace DDVT.Toolset.Core.Analysis;

public static class MasteringPrimariesComparison
{
    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Equals("N/A", StringComparison.OrdinalIgnoreCase)) return null;
        string s = Regex.Replace(value.ToUpperInvariant(), @"[^A-Z0-9]", "");
        if (s.Contains("2020")) return "2020";
        if (s.Contains("709") || s.Contains("SRGB")) return "709";
        if (s.Contains("P3"))
        {
            if (s.Contains("D65") || s.Contains("DISPLAY")) return "P3D65";
            if (s.Contains("DCI")) return "P3DCI";
        }
        return s;
    }

    public static bool Mismatch(string? video, string? rpu)
    {
        var a = Normalize(video);
        var b = Normalize(rpu);
        return a is not null && b is not null && a != b;
    }
}

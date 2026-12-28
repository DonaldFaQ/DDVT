using System.Globalization;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset;

internal static class SceneCutPresentation
{
    internal static string Offset(long value) => value.ToString("+0;-0;0", CultureInfo.InvariantCulture);

    internal static string Match(long sourceFrame, long? videoFrame)
    {
        if (videoFrame is not long matched) return T("No matching video scene cut");
        return T("Valid at frame {0}", matched) + " · " +
            T("Difference: {0} frames", Offset(matched - sourceFrame));
    }
    internal static IEnumerable<string> DriftLines(SceneCutComparison result)
    {
        if (result.OffsetAtStart is not long first || result.OffsetAtEnd is not long last) yield break;
        yield return T("Offset at start: {0} frames", Offset(first));
        yield return T("Offset at end: {0} frames", Offset(last));
        yield return T("Offset change: {0} frames", Offset(last - first));
        yield return "! " + T("The scene-cut offset changes over the video duration. Video and RPU are not frame-identical. A constant delay could not be determined.");
    }

    internal static string Title(SceneCutComparison result) =>
        result.HasVariableOffset ? "SCENECUTS · " + T("Variable offset") : string.Empty;
}

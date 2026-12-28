namespace DDVT.Toolset.Core.Analysis;

/// <summary>Records scene-cut results in the current session log.</summary>
public static class SceneCutTrace
{
    public static void WriteResult(AnalysisDebugLog log, SceneCutComparison result, bool hdr10Plus = false)
    {
        string kind = result.ReferenceIsVideo ? "Donor video" : hdr10Plus ? "HDR10+" : "RPU";
        var fields = new List<KeyValuePair<string, string>>
        {
            new("Selected " + kind + " scene cuts", result.RpuCuts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))
        };
        foreach (long frame in result.RpuCuts)
            fields.Add(new(kind + " frame " + frame, "Selected"));
        fields.Add(new("Video verification", ""));
        foreach (long frame in result.RpuCuts)
        {
            result.MatchedVideoFrames.TryGetValue(frame, out long? found);
            fields.Add(new(kind + " frame " + frame, found is long videoFrame
                ? $"VALID · Video frame {videoFrame}" : "NOT VALID"));
        }
        if (DDVT.Toolset.Core.Settings.ProcessingSettings.DebugLogging)
        {
            foreach (var window in result.Windows)
                fields.Add(new($"Video scan {window.Start}–{window.End}",
                    $"Detected cuts: {string.Join(", ", window.VideoCuts)}"));
            foreach (var (frame, matched) in result.FrameResults.OrderBy(entry => entry.Key))
                fields.Add(new($"Frame check {frame}", matched switch
                {
                    true => "MATCH",
                    false => "MISMATCH",
                    null => "NOT EVALUATED"
                }));
        }
        fields.Add(new("Summary", result.Warning ?? (result.Delay is long delay
            ? $"Delay: {delay} frames"
            : result.InsufficientEvidence ? "Insufficient evidence · Delay unavailable" : "Delay unavailable")));
        fields.Add(new("Scene-cut differences in measured ranges",
            result.Differences.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        foreach (var difference in result.Differences)
            fields.Add(new("Frame " + difference.Frame, "Only in " + difference.Source));
        if (result.HasVariableOffset)
        {
            fields.Add(new("Offset at start", result.OffsetAtStart.ToString()!));
            fields.Add(new("Offset at end", result.OffsetAtEnd.ToString()!));
            fields.Add(new("Summary", "Variable offset · Constant delay unavailable"));
        }
        log.WriteFields("Scene-cut analysis result", fields);
    }
}

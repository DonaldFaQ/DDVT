namespace DDVT.Toolset.Core.Settings;

public static class ProcessingSettings
{
    public static string HdrPlotAnalysisMethod => AppSettings.LoadModule("Options")["HdrPlotAnalysisMethod"]?.ToString() switch
    {
        "FFmpeg" => "FFmpeg", "CmAnalyze" => "CmAnalyze", _ => "HdrAnalyzer"
    };
    public static bool HdrPlotLegacyComparison => AppSettings.LoadModule("Options")["HdrPlotVariant"]?.ToString() == "AverageAndLegacy";
    public static bool HdrPlotPixelPeak => AppSettings.LoadModule("Options")["HdrPlotVariant"]?.ToString() == "AverageAndPeak";
    public static bool TempCacheEnabled =>
        bool.TryParse(AppSettings.LoadModule("Options")["TempCacheEnabled"]?.ToString(), out bool enabled) && enabled;
    public static int TempCacheGb =>
        int.TryParse(AppSettings.LoadModule("Options")["TempCacheGb"]?.ToString(), out int gb) ? Math.Clamp(gb, 100, 1000) : 100;
    public static int ScreenshotComparisonCount =>
        int.TryParse(AppSettings.LoadModule("Options")["ScreenshotComparisonCount"]?.ToString(), out int count)
            ? Math.Clamp((count + 2) / 4 * 4, 4, 40) : 4;
    public static bool AutoConfigureBorders =>
        !bool.TryParse(AppSettings.LoadModule("Options")["AutoConfigureBorders"]?.ToString(), out bool enabled) || enabled;
    public static bool RenderDolbyVisionProfile5ScreenshotsInSdr =>
        !bool.TryParse(AppSettings.LoadModule("Options")["RenderDolbyVisionProfile5ScreenshotsInSdr"]?.ToString(), out bool enabled) || enabled;
    public static int L5FrameBufferFrames => int.TryParse(AppSettings.LoadModule("Options")["L5FrameBufferFrames"]?.ToString(), out int frames)
        ? Math.Clamp(frames, 0, 120) : 48;
    internal static bool IsInL5FrameBuffer(long frame, long center, int count) =>
        frame < center ? center - frame <= count / 2 : frame > center && frame - center <= (count + 1) / 2;
    public static int AnalysisCacheLimitMb => int.TryParse(AppSettings.LoadModule("Options")["AnalysisCacheLimitMb"]?.ToString(), out int limit)
        ? Math.Clamp(limit, 16, 4096) : 256;
    public static bool DebugLogging { get; set; } =
        bool.TryParse(AppSettings.LoadModule("Options")["DebugLogging"]?.ToString(), out bool debug) && debug;
    public static int BatchParallelism => int.TryParse(AppSettings.LoadModule("Options")["BatchParallelism"]?.ToString(), out int count) ? Math.Clamp(count, 1, 10) : 1;
    // Source analysis runs independently of the export batch limit.
    public static int AutomaticAnalysisParallelism => Math.Min(4, Math.Max(2, Environment.ProcessorCount / 2));
    // 0 = Fast, 1 = Standard, 2 = Accurate.
    public static int ActiveAreaParallelLimit(int quality) => quality switch { 0 => 10, 2 => 20, _ => 15 };
    public static int ActiveAreaQuality => int.TryParse(AppSettings.LoadModule("Options")["ActiveAreaQuality"]?.ToString(), out int quality)
        ? Math.Clamp(quality, 0, 2) : 1;
    public static bool StopAfterVideoEnds =>
        !bool.TryParse(AppSettings.LoadModule("Options")["StopAfterVideoEnds"]?.ToString(), out bool enabled) || enabled;
    public static bool DiscardSingleHdr10PlusPairs =>
        !bool.TryParse(AppSettings.LoadModule("Options")["DiscardSingleHdr10PlusPairs"]?.ToString(), out bool enabled) || enabled;
    public static bool PreferHybridBatchSourceDv =>
        bool.TryParse(AppSettings.LoadModule("Options")["PreferHybridBatchSourceDv"]?.ToString(), out bool dv) && dv;
    public static bool PreferHybridBatchSourceHdr =>
        bool.TryParse(AppSettings.LoadModule("Options")["PreferHybridBatchSourceHdr"]?.ToString(), out bool hdr) && hdr;
    public static bool FastMode =>
        !bool.TryParse(AppSettings.LoadModule("Options")["FastMode"]?.ToString(), out bool enabled) || enabled;
public static int ActiveAreaParallelism
    {
        get
        {
            var value = AppSettings.LoadModule("Options")["FfmpegParallelism"]?.ToString();
            return int.TryParse(value, out int n) ? Math.Clamp(n, 1, ActiveAreaParallelLimit(ActiveAreaQuality)) : 10;
        }
    }
}

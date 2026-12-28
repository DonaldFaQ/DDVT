namespace DDVT.Toolset.Core.Analysis;

public static class FileInputRules
{
    public const string DolbyVisionPattern = "*.bin;*.hevc;*.h265;*.xml";
    public const string JsonPattern = "*.json";
    public static bool IsSource(string? path, string module) => module switch
    {
        "Hybrid" => Extension(path) is ".mkv" or ".mp4",
        "Demuxer" => Extension(path) is ".mkv" or ".mp4" or ".m2ts" or ".hevc" or ".h265" or ".bin",
        "Injector" or "Generator" or "Remover" => Extension(path) is ".mkv" or ".mp4" or ".hevc" or ".h265",
        "MKVtoMP4" => Extension(path) == ".mkv",
        _ => true
    };
    public static string SourceFormats(string module) => module switch
    {
        "Hybrid" => "MKV / MP4",
        "Demuxer" => "MKV / MP4 / M2TS / HEVC / H265 / BIN",
        "Injector" or "Generator" or "Remover" => "MKV / MP4 / HEVC / H265",
        "MKVtoMP4" => "MKV",
        _ => ""
    };

    public static bool IsMediaInfoSpecialSource(string path) =>
        (File.Exists(path) && (IsJson(path) || IsXml(path) || Extension(path) == ".bin")) ||
        BluRayPlaylists.IsSource(path);
    public static bool IsDolbyVision(string? path) => Extension(path) is ".bin" or ".hevc" or ".h265" or ".xml";
    public static bool IsJson(string? path) => Extension(path) == ".json";
    public static bool IsXml(string? path) => Extension(path) == ".xml";
    private static string Extension(string? path) =>
        string.IsNullOrWhiteSpace(path) ? string.Empty : Path.GetExtension(path.Trim()).ToLowerInvariant();
}

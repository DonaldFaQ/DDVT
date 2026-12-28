namespace DDVT.Toolset;

internal static class DdvtWindowTitle
{
    internal static string Brand => DdvtVersion.ProductName + " \"I am legion of one\"";

    internal static string ForModule(string module) => module switch
    {
        "Home" or "Options" or "Logs" or "About" => Brand,
        "MKVtoMP4" => "MKV to MP4 · " + Brand,
        _ => module + " · " + Brand
    };

    internal static string PairAssignment => "Hybrid · " + T("Pair assignment") + " - " + Brand;
    internal static string L5Editor => "L5 Editor · " + Brand;
    internal static string L5SceneOffsetEditor => T("L5 and Scene Offset Editor") + " · " + Brand;
}
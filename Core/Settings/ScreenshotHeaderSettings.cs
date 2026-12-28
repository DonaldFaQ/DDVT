namespace DDVT.Toolset.Core.Settings;

internal static class ScreenshotHeaderSettings
{
    internal static readonly (string Id, string Label)[] Choices =
    [
        ("None", "None"),
        ("Resolution", "Resolution"),
        ("Bitrate", "Bitrate"),
        ("Time", "Time"),
        ("Frame", "Frame"),
        ("ToneMapping", "Tone mapping"),
        ("DynamicRange", "Dynamic range (HDR / Dolby Vision)")
    ];

    internal static readonly string[] Defaults =
        ["Resolution", "Bitrate", "Time", "Frame", "ToneMapping", "DynamicRange"];

    internal static bool Includes(string field) => Fields.Contains(field);

    internal static string[] Fields
    {
        get
        {
            string? saved = AppSettings.LoadModule("Options")["ScreenshotHeaderFields"]?.ToString();
            if (saved is null) return Defaults.ToArray();
            string[] fields = saved.Split(',');
            if (fields.Length != Defaults.Length || fields.Any(f => !Choices.Any(c => c.Id == f)))
                return Defaults.ToArray();
            var used = new HashSet<string>();
            return fields.Select(f => f == "None" || used.Add(f) ? f : "None").ToArray();
        }
    }
}

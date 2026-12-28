using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset.Core.Tools;

internal static class ToolUpdatePreferences
{
    internal static string Key(string tool) => "UpdateCheck." + tool;
    internal static bool Enabled(string tool) =>
        !bool.TryParse(AppSettings.LoadModule("Options")[Key(tool)]?.ToString(), out bool enabled) || enabled;
}
using System.Globalization;
using System.Text;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Read indexed frame timing in an isolated AviSynth worker.</summary>
internal static class AviSynthRawTiming
{
    internal static async Task<(long Frames, double Rate)?> TryReadAsync(
        string source, ProcessRunner runner, CancellationToken token, int? streamIndex = null)
    {
        string tools = new ToolLocator().ToolsRoot;
        string dll = Path.Combine(tools, "AviSynth.dll");
        string plugin = Path.Combine(tools, "AviSynth", "LSMASHSource.dll");
        string? executable = Environment.ProcessPath;
        if (!File.Exists(dll) || !File.Exists(plugin) || executable is null) return null;
        try
        {
            using var temp = TempArtifactRegistry.BeginOperation();
            string script = Path.Combine(temp.DirectoryPath, "timing.avs");
            string index = Path.Combine(temp.DirectoryPath, "source.lwi");
            static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
            string select = streamIndex is int si ? ", stream_index=" + si.ToString(CultureInfo.InvariantCulture) : "";
            string avs = "LoadPlugin(" + Quote(plugin) + ")\r\n" +
                "LWLibavVideoSource(" + Quote(source) + ", cache=true, cachefile=" + Quote(index) + select + ")\r\n";
            await File.WriteAllTextAsync(script, avs, new UTF8Encoding(false), token);
            var result = await runner.RunAsync(executable,
                ["--ddvt-l5-frame-worker", dll, script, "timing"], cancellationToken: token);
            var fields = result.StandardOutput.Trim().Split('|');
            if (result.ExitCode != 0 || fields.Length != 3 ||
                !long.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long frames) || frames <= 0 ||
                !double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double numerator) ||
                !double.TryParse(fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double denominator) ||
                numerator <= 0 || denominator <= 0) return null;
            return (frames, numerator / denominator);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return null;
        }
    }

    internal static bool IsHevc(string? codec) => codec is not null &&
        (codec.Contains("HEVC", StringComparison.OrdinalIgnoreCase) ||
         codec.Contains("H.265", StringComparison.OrdinalIgnoreCase) ||
         codec.Contains("H265", StringComparison.OrdinalIgnoreCase));

    internal static bool IsRawHevc(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".hevc" or ".h265" or ".265";
}

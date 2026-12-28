using System.Globalization;
using System.Text;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset;

internal static class CrashLog
{
    private static readonly object Gate = new();
    private static string? _crashPath, _errorPath;
    internal static void Write(string source, object? error, bool fatal = true)
    {
        try
        {
            lock (Gate)
            {
                string directory = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "logs");
                Directory.CreateDirectory(directory);
                DateTimeOffset now = DateTimeOffset.Now;
                string kind = fatal ? "TOOL CRASH" : "TOOL ERROR";
                string path = Path.Combine(directory, $"{now:yyyy.MM.dd_HH.mm}_DDVT-Toolset_{(fatal ? "Tool-Crash" : "Tool-Error")}_{Environment.ProcessId}.log");
                if (fatal) path = _crashPath ??= path; else path = _errorPath ??= path;
                var text = new StringBuilder("DDVT TOOLSET · " + kind + "\r\n");
                text.Append(DdvtLogFormat.Fields(new Dictionary<string, string>
                {
                    ["Time"] = now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
                    ["Module"] = "DDVT-Toolset", ["Source"] = source,
                    ["Version"] = DdvtVersion.Value.ToString()
                }));
                text.Append(DdvtLogFormat.Heading(kind));
                text.AppendLine(fatal ? "  The tool encountered an unhandled exception." :
                    "  An unobserved background task failed. The tool may still be running.");
                text.Append(DdvtLogFormat.Heading("Exception details"));
                text.AppendLine(DdvtLogFormat.Clean(error?.ToString() ?? "No exception details available."));
                File.AppendAllText(path, text.ToString(), new UTF8Encoding(false));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
    }
}

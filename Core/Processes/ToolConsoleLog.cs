using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset.Core.Processes;

/// <summary>Bounded, session-only copy of external tool output for the debug console.</summary>
public static class ToolConsoleLog
{
    private static readonly object Gate = new();
    private static readonly Queue<(long Id, string Line)> Lines = new();
    private static long _sequence;
    private const int Capacity = 3000;

    public static void Command(string executable, IEnumerable<string> arguments)
    {
        if (!ProcessingSettings.DebugLogging) return;
        Write(Path.GetFileNameWithoutExtension(executable), "CMD", "\"" + executable + "\" " +
            string.Join(" ", arguments.Select(arg => "\"" + arg.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"")));
    }

    public static void Write(string tool, string stream, string? text)
    {
        if (!ProcessingSettings.DebugLogging || string.IsNullOrWhiteSpace(text)) return;
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\x1B\[[0-?]*[ -/]*[@-~]", "");
        if (text.Length > 8192) text = text[..8192] + " …";
        lock (Gate)
        {
            Lines.Enqueue((++_sequence, $"{DateTime.Now:HH:mm:ss.fff} [{tool} · {stream}] {text}"));
            while (Lines.Count > Capacity) Lines.Dequeue();
        }
    }

    public static (long LastId, string Text) ReadAfter(long id)
    {
        lock (Gate)
            return (_sequence, string.Join(Environment.NewLine, Lines.Where(line => line.Id > id).Select(line => line.Line)));
    }

    public static void Clear()
    {
        lock (Gate) Lines.Clear();
    }
}

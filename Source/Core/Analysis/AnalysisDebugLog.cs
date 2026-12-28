using System.Text;
using DDVT.Toolset.Core.Settings;
using System.Globalization;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Appends every operation to one clearly separated log for the current app session.</summary>
public sealed class AnalysisDebugLog
{
    private static readonly object SessionGate = new();
    private static string? _sessionFilePath;
    private static int _sectionNumber;
    private static readonly Dictionary<string, string> InputSummaries = new(StringComparer.OrdinalIgnoreCase);
    private static readonly AsyncLocal<int> SilentWrites = new();
    private static readonly AsyncLocal<int> CompactProcessWrites = new();
    private static readonly AsyncLocal<Action<string>?> RoutedWriter = new();

    public static IDisposable RedirectTo(Action<string> writer)
    {
        var previous = RoutedWriter.Value;
        RoutedWriter.Value = writer;
        return new RouteScope(previous);
    }

    private sealed class RouteScope(Action<string>? previous) : IDisposable
    {
        private bool disposed;
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            RoutedWriter.Value = previous;
        }
    }
    private const string HeaderEnd = "\r\n=== SESSION STEPS ===\r\n";

    public IDisposable SuppressAnalysisWrites()
    {
        SilentWrites.Value++;
        return new AnalysisScope();
    }

    public IDisposable CompactRepeatedProcessDetails()
    {
        CompactProcessWrites.Value++;
        return new CompactProcessScope();
    }

    private sealed class CompactProcessScope : IDisposable
    {
        private bool disposed;
        public void Dispose() { if (!disposed) { CompactProcessWrites.Value--; disposed = true; } }
    }

    private sealed class AnalysisScope : IDisposable
    {
        private bool _disposed;
        public void Dispose() { if (!_disposed) { SilentWrites.Value--; _disposed = true; } }
    }

    public void SetInputSummary(string path, IEnumerable<KeyValuePair<string, string>> fields)
    {
        if (SilentWrites.Value > 0 && !ProcessingSettings.DebugLogging) return;
        if (RoutedWriter.Value is { } route)
        {
            route("Input: " + path + Environment.NewLine + string.Join(Environment.NewLine, fields.Select(f => f.Key + ": " + f.Value)));
            return;
        }
        lock (SessionGate)
        {
            if (_sessionFilePath is null) return;
            InputSummaries[path] = "INPUT: " + path + "\r\n" +
                string.Join("\r\n", fields.Select(f => "  " + f.Key + ": " + f.Value));
            try
            {
                string content = File.ReadAllText(_sessionFilePath);
                int marker = content.IndexOf(HeaderEnd, StringComparison.Ordinal);
                if (marker < 0) return;
                string header = "DDVT TOOLSET — SESSION LOG\r\n" +
                    string.Join("\r\n\r\n", InputSummaries.Values);
                File.WriteAllText(_sessionFilePath, header + content[marker..], new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LastWriteError = ex.Message; }
        }
    }


    private string? _lastCommand;
    private readonly HashSet<string> _loggedSteps = new(StringComparer.Ordinal);

    public void BeginStep(string title, string description)
    {
        if (SilentWrites.Value > 0 && !ProcessingSettings.DebugLogging) return;
        lock (SessionGate)
        {
            AppendStep(title, description);
        }
    }

    private void AppendStep(string title, string description)
    {
        if (!_loggedSteps.Add(title) && !ProcessingSettings.DebugLogging) return;
        AppendEntryLocked($"  • {title}\r\n" + (ProcessingSettings.DebugLogging ? $"    {description}\r\n" : ""));
    }

    public void WriteCommand(string executable, IReadOnlyList<string> args, string command)
    {
        if (CompactProcessWrites.Value > 0) return;
        if (SilentWrites.Value > 0 && !ProcessingSettings.DebugLogging) return;
        lock (SessionGate)
        {
            {
                string tool = Path.GetFileNameWithoutExtension(executable).ToLowerInvariant();
                string verb = args.FirstOrDefault(a => !a.StartsWith("-") && !Path.IsPathRooted(a)) ?? "";
                string title = (tool, verb.ToLowerInvariant()) switch
                {
                    ("dovi_tool", "extract-rpu") => "Extract Dolby Vision RPU",
                    ("dovi_tool", "remove") => "Save Base Layer",
                    ("dovi_tool", "demux") => "Separate video layers",
                    ("dovi_tool", "generate") => "Generate Dolby Vision RPU",
                    ("dovi_tool", "editor") => "Edit Dolby Vision RPU",
                    ("dovi_tool", "inject-rpu") => "Inject Dolby Vision RPU",
                    ("dovi_tool", "mux") => "Mux Dolby Vision layers",
                    ("dovi_tool", "export") => "Export RPU metadata",
                    ("hdr10plus_tool", "extract") => "Extract HDR10+ metadata",
                    ("hdr10plus_tool", "remove") => "Remove HDR10+ metadata",
                    ("hdr10plus_tool", "inject") => "Inject HDR10+ metadata",
                    ("hdr10plus_tool", "editor") => "Edit HDR10+ metadata",
                    ("mkvextract", _) or ("mp4box", _) => "Extract container stream",
                    ("ffmpeg", _) => "Process video stream",
                    ("mkvmerge", _) => "Mux output container",
                    ("ffprobe", _) => "Inspect input streams",
                    _ => tool + (verb.Length is > 0 and < 32 ? " · " + verb : "")
                };
                AppendStep(title, "Run the command and validate the resulting output.");            }
            _lastCommand = command;
            if (ProcessingSettings.DebugLogging)
                AppendEntryLocked("\r\n" + DdvtLogFormat.Heading("Command") + "  " + command.Replace("\n", "\n  ") + "\r\n");
        }
    }

    public void WriteOptions(object options)
    {
        if (SilentWrites.Value > 0 && !ProcessingSettings.DebugLogging) return;
        var element = System.Text.Json.JsonSerializer.SerializeToElement(options,
            new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } });
        var lines = new List<string>();
        void Describe(System.Text.Json.JsonElement value, string name)
        {
            if (value.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (var property in value.EnumerateObject())
                    Describe(property.Value, name.Length == 0 ? property.Name : name + "." + property.Name);
                return;
            }
            if (value.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                int index = 0;
                foreach (var item in value.EnumerateArray()) Describe(item, name + "[" + index++ + "]");
                return;
            }
            if (!ProcessingSettings.DebugLogging && value.ValueKind is System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.False) return;
            lines.Add(name + " = " + (value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() : value.ToString()));
        }
        Describe(element, "");
        lock (SessionGate) AppendEntryLocked(DdvtLogFormat.Heading("Selected options") +
            string.Join("\r\n", lines.Select(line => "  " + line)) + "\r\n");
    }
    public void WriteDiagnostic(string name, string? text)
    {
        if (CompactProcessWrites.Value > 0) return;
        if (!ProcessingSettings.DebugLogging || string.IsNullOrWhiteSpace(text)) return;
        text = System.Text.RegularExpressions.Regex.Replace(text,
            @"\x1B\[[0-?]*[ -/]*[@-~]", "");
        // Successful FFmpeg runs print stream descriptions and per-frame status to stderr.
        // Measurements are logged separately by the analysis that consumes them.
        if (name.StartsWith("ffmpeg ", StringComparison.OrdinalIgnoreCase))
        {
            text = string.Join(Environment.NewLine, text.Replace('\r', '\n').Split('\n')
                .Where(line => System.Text.RegularExpressions.Regex.IsMatch(line,
                    @"\b(error|failed|invalid|warning|corrupt|unsupported|cannot|unable|denied)\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase)));
        }
        // Structured probe output is already represented by the analysis summary.
        if (text.TrimStart().StartsWith("{") && name.Contains("STDOUT")) return;
        var lines = text.Replace("\r", "\n").Split('\n')
            .Where(line => !string.IsNullOrWhiteSpace(line) &&
                !System.Text.RegularExpressions.Regex.IsMatch(line, @"^(frame|fps|stream_\d+_\d+_q|bitrate|total_size|out_time.*|dup_frames|drop_frames|speed|progress)\s*="));
        text = string.Join(Environment.NewLine, lines);
        if (text.Length == 0) return;
        if (text.Length > 6000) text = text[..6000] + "\n…";
        lock (SessionGate)
            AppendEntryLocked(DdvtLogFormat.Heading("Debug · " + name) + text + "\r\n");
    }

    public void WriteJson(string name, string json)
    {
        if (!ProcessingSettings.DebugLogging) return;
        lock (SessionGate)
            AppendEntryLocked(DdvtLogFormat.Heading("Debug · JSON · " + name) + json + "\r\n");
    }

    public void WriteJsonFile(string path)
    {
        if (!ProcessingSettings.DebugLogging) return;
        try
        {
            if (!File.Exists(path)) return;
            string json = File.ReadAllText(path);
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(json);
                json = System.Text.Json.JsonSerializer.Serialize(document.RootElement,
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            }
            catch (System.Text.Json.JsonException) { }
            WriteJson(Path.GetFileName(path), json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LastWriteError = ex.Message; }
    }

    private string _filePath = string.Empty;
    public string FilePath => _filePath;
    public string LastWriteError { get; private set; } = string.Empty;

    private static string ExecutableDirectory
    {
        get
        {
            string? executablePath = Environment.ProcessPath;
            string? executableDirectory = string.IsNullOrWhiteSpace(executablePath)
                ? null
                : Path.GetDirectoryName(Path.GetFullPath(executablePath));
            return !string.IsNullOrWhiteSpace(executableDirectory)
                ? executableDirectory
                : AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    public static string LogDirectory => Path.Combine(ExecutableDirectory, "logs");

    /// <summary>Starts a fresh in-memory session and creates the log directory.</summary>
    public static string Initialize()
    {
        lock (SessionGate)
        {
            _sessionFilePath = null;
            _sectionNumber = 0;
            InputSummaries.Clear();
            try
            {
                Directory.CreateDirectory(LogDirectory);
                return string.Empty;
            }
            catch (Exception ex)
            {
                return LogDirectory + " -> " + ex.GetType().Name + ": " + ex.Message;
            }
        }
    }

    public static void EndSession()
    {
        lock (SessionGate)
        {
            if (_sessionFilePath is null) return;
            AppendLocked($"\r\n════════════════════════════════════════════════════════════════════════\r\nSESSION ENDED: {DateTime.Now.ToString("yyyy.MM.dd HH:mm:ss.fff", CultureInfo.InvariantCulture)}\r\n════════════════════════════════════════════════════════════════════════\r\n");
            _sessionFilePath = null;
        }
    }

    private readonly string _inputPath, _moduleName, _operationName;
    private bool _started;
    private bool _finished;
    private System.Diagnostics.Stopwatch? _startedAt;

    private void FinishOperationLocked(string result)
    {
        if (_finished || !_started) return;
        _finished = true;
        _startedAt?.Stop();
        string elapsed = (_startedAt?.Elapsed ?? TimeSpan.Zero).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
        string label = result switch
        {
            "completed" => "✓ OPERATION COMPLETED",
            "cancelled" => "■ OPERATION CANCELLED",
            _ => "⚠ OPERATION FAILED"
        };
        AppendLocked($"\r\n {label}  ·  {elapsed}\r\n");
    }

    public AnalysisDebugLog(string inputPath, string moduleName = "MediaInfo", string operationName = "Operation")
    {
        _inputPath = inputPath;
        _moduleName = moduleName;
        _operationName = operationName;
    }

    private void AppendEntryLocked(string text)
    {
        if (RoutedWriter.Value is { } route) { route(text); return; }
        EnsureStartedLocked();
        AppendLocked(text);
    }

    private void EnsureStartedLocked()
    {
        lock (SessionGate)
        {
            if (_started) return;

            string sourceName = Path.GetFileName(_inputPath);
            if (string.IsNullOrWhiteSpace(sourceName)) sourceName = "DDVT_Operation";
            _sessionFilePath ??= CreateSessionFile(sourceName);
            _started = true;
            _filePath = _sessionFilePath;
            int section = ++_sectionNumber;
            string module = string.IsNullOrWhiteSpace(_moduleName) ? "UNKNOWN" : _moduleName.Trim().ToUpperInvariant();
            string operation = string.IsNullOrWhiteSpace(_operationName) ? "Operation" : _operationName.Trim();
            string timestamp = DateTime.Now.ToString("yyyy.MM.dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

            _startedAt = System.Diagnostics.Stopwatch.StartNew();
            if (section == 1) AppendLocked("DDVT TOOLSET — SESSION LOG" + HeaderEnd);
            AppendLocked(DdvtLogFormat.Heading($"Operation {section:00} · {module} · {operation}") +
                DdvtLogFormat.Fields(new Dictionary<string, string> { ["Source"] = _inputPath, ["Started"] = timestamp }));
        }
    }

    public void Write(string section, string? value)
    {
        if (CompactProcessWrites.Value > 0 && section.StartsWith("Process ", StringComparison.OrdinalIgnoreCase)) return;
        if (SilentWrites.Value > 0 && !ProcessingSettings.DebugLogging) return;
        // Keep commands, outcomes and actionable errors. Detailed track/frame dumps are omitted.
        string name = section.ToLowerInvariant();
        bool important = name.Contains("command") || name.StartsWith("process ") ||
            name.Contains("error") || name.Contains("failed") || name.Contains("exception") ||
            name is "analysis result" or "raw timing result" or "options" or "export" or "operation finished" ||
            name.Contains("cropdetect result") || name.Contains("cancelled");
        if (ProcessingSettings.DebugLogging)
        {
            // Individual MediaInfo queries and complete track dumps duplicate the analysis summary.
            if (name.StartsWith("mediainfo ") && !(value?.Contains("Exit code: 0") ?? false)) { }
            else if (name.StartsWith("mediainfo ") || name.EndsWith("track fields") ||
                     name == "analysis finished" ||
                     (name == "conpty" && (value?.StartsWith("Exit: 0") ?? false))) return;
        }
        if (!important && !ProcessingSettings.DebugLogging) return;
        lock (SessionGate)
        {
            if (!ProcessingSettings.DebugLogging && name.StartsWith("process ") &&
                !(value?.Contains("Exit code: 0", StringComparison.OrdinalIgnoreCase) == false && name.Contains("finished"))) return;
            string text = DdvtLogFormat.Clean(value);
            if (!ProcessingSettings.DebugLogging && (name.Contains("failed") || name.Contains("exception") || name == "export" || name.StartsWith("process ")))
            {
                text = string.Join("\n", text.Split('\n').Take(4));
                if (_lastCommand is not null && (name.Contains("failed") || name.StartsWith("process ")))
                    text += "\nCommand: " + _lastCommand;
            }
            if (!ProcessingSettings.DebugLogging && text.Length > 2400 && !name.Contains("command") && !name.EndsWith("started"))
                text = text[..2400] + " …";
            string indented = string.Join("\r\n", text.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n').Split('\n').Select(line => "    " + line));
            string label = name is "process started" or "process pipeline started" ? "COMMAND" : section.ToUpperInvariant();
            AppendEntryLocked(DdvtLogFormat.Heading(label) + indented + "\r\n");
            if (name == "operation finished" || (name == "export" && string.Equals(value, "OK", StringComparison.OrdinalIgnoreCase)))
                FinishOperationLocked("completed");
            else if (name.Contains("cancelled"))
                FinishOperationLocked("cancelled");
            else if (name.Contains("failed") || name.Contains("exception") || name == "export")
                FinishOperationLocked("failed");
        }
    }

    public void WriteFields(string section, IEnumerable<KeyValuePair<string, string>> fields)
    {
        if (SilentWrites.Value > 0 && !ProcessingSettings.DebugLogging) return;
        lock (SessionGate)
        {
            var builder = new StringBuilder(DdvtLogFormat.Heading(section));
            var entries = fields.ToArray();
            if (!ProcessingSettings.DebugLogging && section.Contains("Scene-cut analysis result", StringComparison.OrdinalIgnoreCase))
            {
                int verified = entries.Count(f => f.Value.StartsWith("VALID", StringComparison.Ordinal));
                int unmatched = entries.Count(f => f.Value == "NOT VALID");
                entries = entries.Where(f => !f.Key.Contains(" frame ", StringComparison.OrdinalIgnoreCase) &&
                    f.Key != "Video verification").Concat(new[] {
                        new KeyValuePair<string, string>("Video matches", verified.ToString(CultureInfo.InvariantCulture)),
                        new KeyValuePair<string, string>("Unmatched", unmatched.ToString(CultureInfo.InvariantCulture))
                    }).ToArray();
            }
            if (!ProcessingSettings.DebugLogging && section.Contains("Letterbox pair check", StringComparison.OrdinalIgnoreCase))
                return;
            builder.Append(DdvtLogFormat.Fields(entries));
            AppendEntryLocked(builder.ToString());
        }
    }

    public static void MarkSessionDebug()
    {
        lock (SessionGate)
        {
            if (_sessionFilePath is null || !File.Exists(_sessionFilePath)) return;
            string stem = Path.Combine(LogDirectory, Path.GetFileNameWithoutExtension(_sessionFilePath));
            if (stem.EndsWith("_debug", StringComparison.OrdinalIgnoreCase)) return;
            string target = stem + "_debug.log";
            for (int n = 1; File.Exists(target); n++)
                target = stem + "_debug_" + n.ToString(CultureInfo.InvariantCulture) + ".log";
            try
            {
                File.Move(_sessionFilePath, target);
                _sessionFilePath = target;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string CreateSessionFile(string firstSourceName)
    {
        Directory.CreateDirectory(LogDirectory);
        string stem = DateTime.Now.ToString("yyyy.MM.dd_HH.mm", CultureInfo.InvariantCulture) + "_" + firstSourceName;
        if (ProcessingSettings.DebugLogging) stem += "_debug";
        string candidate = Path.Combine(LogDirectory, stem + ".log");
        int suffix = 1;
        while (true)
        {
            try
            {
                using var reservation = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
                return candidate;
            }
            catch (IOException)
            {
                candidate = Path.Combine(LogDirectory, stem + "_" + (suffix++).ToString(CultureInfo.InvariantCulture) + ".log");
            }
        }
    }

    private static void AppendLocked(string text)
    {
        if (_sessionFilePath is null) return;
        try
        {
            using var stream = new FileStream(_sessionFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(text);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }
        catch { /* Logging must never interrupt the operation being recorded. */ }
    }
}

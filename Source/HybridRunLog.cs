using System.Globalization;
using System.Text;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

internal sealed class HybridRunLog : IDisposable
{
    private readonly StreamWriter? output;
    private readonly HybridRunLog? parent;
    private readonly object gate = new();
    private readonly List<KeyValuePair<string, string>> inputs = [];
    private readonly List<KeyValuePair<string, string>> analysis = [];
    private readonly List<string> steps = [];
    private readonly List<KeyValuePair<string, string>> notes = [];
    private readonly DateTime started = DateTime.Now;
    private readonly Dictionary<string, int> outcomes = new(StringComparer.OrdinalIgnoreCase);
    private int index, total;
    private string status = "INCOMPLETE";
    private bool disposed;

    public HybridRunLog(string folder, int count, string module = "HYBRID", bool single = false)
    {
        Directory.CreateDirectory(AnalysisDebugLog.LogDirectory);
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        if (string.IsNullOrWhiteSpace(name)) name = module;
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        if (name.Length > 100) name = name[..100];
        string stem = DateTime.Now.ToString("yyyy.MM.dd_HH.mm", CultureInfo.InvariantCulture) + "_" + name;
        if (ProcessingSettings.DebugLogging) stem += "_debug";
        string path = Path.Combine(AnalysisDebugLog.LogDirectory, stem + ".log");
        for (int suffix = 1; ; suffix++)
        {
            try
            {
                output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read),
                    new UTF8Encoding(false)) { AutoFlush = true };
                break;
            }
            catch (IOException) when (File.Exists(path))
            {
                path = Path.Combine(AnalysisDebugLog.LogDirectory, stem + "_" + suffix + ".log");
            }
        }
        output.WriteLine(single ? "DDVT TOOLSET · PROCESSING LOG" : "DDVT TOOLSET · BATCH PROCESSING LOG");
        // Retain the batch marker used by the log browser.
        output.WriteLine(single ? "MODULE: " + module : "BATCH: " + module + " BATCH PROCESSING");
        output.Write(DdvtLogFormat.Fields(new Dictionary<string, string>
        {
            ["Module"] = module, ["Source"] = folder, ["Started"] = DdvtLogFormat.Timestamp(),
            [single ? "Selected files" : module == "HYBRID" ? "Selected pairs" : "Selected files"] = count.ToString(CultureInfo.InvariantCulture)
        }));
        total = count;
    }

    private HybridRunLog(HybridRunLog parent, int index) { this.parent = parent; this.index = index; total = parent.total; }
    public HybridRunLog CreatePair(int index) => new(this, index);

    public void BeginPair(int index, int total, string source, string donor, string outputPath)
    {
        this.index = index;
        this.total = total;
        inputs.Add(new("Source", source));
        inputs.Add(new("Metadata", string.IsNullOrEmpty(donor) ? "None" : donor));
        inputs.Add(new("Output", outputPath));
    }

    public void BeginFile(string source) => inputs.Add(new("Source", source));
    public void Diagnostic(string text)
    {
        string clean = DdvtLogFormat.Clean(text);
        if (clean.StartsWith("• ")) Diagnostic("Step", clean[2..]);
        else if (clean.StartsWith("Input: ", StringComparison.Ordinal))
        {
            var lines = clean.Split('\n');
            lock (gate)
                foreach (string line in lines.Skip(1))
                {
                    int separator = line.IndexOf(':');
                    if (separator > 0) analysis.Add(new(line[..separator].Trim(), line[(separator + 1)..].Trim()));
                }
        }
        else if (ProcessingSettings.DebugLogging) Diagnostic("Details", clean);
    }
    public void Diagnostic(string label, string? value)
    {
        lock (gate)
        {
            string clean = DdvtLogFormat.Clean(value);
            if (parent is null)
            {
                output?.Write(DdvtLogFormat.Fields([new(label, clean)]));
                return;
            }
            if (label.Equals("Source", StringComparison.OrdinalIgnoreCase) || label.Equals("Metadata", StringComparison.OrdinalIgnoreCase) || label.Equals("Output", StringComparison.OrdinalIgnoreCase))
                inputs.Add(new(label, clean));
            else if (label.Equals("Completed", StringComparison.OrdinalIgnoreCase)) { status = "COMPLETED"; if (clean.Length > 0 && !inputs.Any(f => f.Key == "Output")) notes.Add(new("Output", clean)); }
            else if (label.Equals("Skipped", StringComparison.OrdinalIgnoreCase)) { status = "SKIPPED"; notes.Add(new("Reason", clean)); }
            else if (label.Equals("Failed", StringComparison.OrdinalIgnoreCase) || label.Equals("Error", StringComparison.OrdinalIgnoreCase))
            { status = "FAILED"; notes.Add(new("Error", ProcessingSettings.DebugLogging ? clean :
                string.Join(" · ", clean.Split('\n').Take(2)))); }
            else if (label.StartsWith("Option reset", StringComparison.OrdinalIgnoreCase) || label.StartsWith("Preference applied", StringComparison.OrdinalIgnoreCase) || label.StartsWith("Pair setting", StringComparison.OrdinalIgnoreCase)) notes.Add(new(label, clean));
            else if (label == "Step") steps.Add(clean);
            else if (label == "Validation failed" || label.StartsWith("Validation failed · ")) notes.Add(new(label, clean));
            else if (ProcessingSettings.DebugLogging) notes.Add(new(label, clean));
        }
    }

    public void Analysis(VideoAnalysisResult source, VideoAnalysisResult? donor, ActiveArea? measured,
        ActiveArea? edited, long? sceneDelay, int frameDelay, string dv, string hdr, string? fps, bool mux)
    {
        static string Area(ActiveArea? a) => a is null ? "N/A" : $"T {a.Top} · B {a.Bottom} · L {a.Left} · R {a.Right} px";
        static string Video(VideoAnalysisResult v) => $"{v.DetectedFormat} · {v.Codec} · {v.Resolution} · {v.FrameRate} fps";
        lock (gate)
        {
            analysis.Add(new("Source", Video(source)));
            if (donor is not null) analysis.Add(new("Metadata", Video(donor)));
            analysis.Add(new("Active Area", Area(edited ?? measured)));
            if (sceneDelay is long delay) analysis.Add(new("Scene-cut delay", delay + " frames"));
            if (frameDelay != 0) analysis.Add(new("Frame delay", frameDelay + " frames"));
            analysis.Add(new("Dolby Vision", dv));
            analysis.Add(new("HDR10+", hdr));
            if (fps is not null) analysis.Add(new("Frame rate", fps));
            analysis.Add(new("Container muxing", mux ? "Enabled" : "Disabled"));
        }
    }

    public void Step(string step)
    {
        if (step.StartsWith("Starting ", StringComparison.Ordinal) && step.Contains('"'))
        {
            if (ProcessingSettings.DebugLogging) Diagnostic("Command", step);
            return;
        }
        if (step.StartsWith("Tool result:", StringComparison.Ordinal) && !ProcessingSettings.DebugLogging) return;
        Diagnostic("Step", step);
    }
    public void ResetOption(string option, string reason) => Diagnostic("Option reset · " + option, reason);
    public void ValidationFailed(string option, string reason) => Diagnostic("Validation failed · " + option, reason);
    public void Result(string result)
    {
        lock (gate)
        {
            status = result.StartsWith("Skipped", StringComparison.OrdinalIgnoreCase) || result.Contains("disk space", StringComparison.OrdinalIgnoreCase) ? "SKIPPED" :
                result.Contains("failed", StringComparison.OrdinalIgnoreCase) ? "FAILED" :
                result.StartsWith("Completed", StringComparison.OrdinalIgnoreCase) ? "COMPLETED" : "INCOMPLETE";
            if (status != "COMPLETED") notes.Add(new("Reason", result));
        }
    }

    public void Finish(int completed, int skipped, string state)
    {
        lock (gate)
        {
            if (output is null) return;
            output.Write(DdvtLogFormat.Heading("Summary"));
            output.Write(DdvtLogFormat.Fields(new Dictionary<string, string>
            {
                ["Completed"] = completed.ToString(CultureInfo.InvariantCulture),
                ["Skipped"] = outcomes.GetValueOrDefault("SKIPPED").ToString(CultureInfo.InvariantCulture),
                ["Failed"] = outcomes.GetValueOrDefault("FAILED").ToString(CultureInfo.InvariantCulture),
                ["Status"] = state, ["Duration"] = (DateTime.Now - started).ToString(@"hh\:mm\:ss"),
                ["Finished"] = DdvtLogFormat.Timestamp()
            }));
            if (skipped > 0 && outcomes.Count == 0) output.WriteLine("  Skipped or failed: " + skipped);
        }
    }

    private void WritePair(HybridRunLog child)
    {
        lock (gate)
        {
            if (output is null) return;
            outcomes[child.status] = outcomes.GetValueOrDefault(child.status) + 1;
            output.Write(DdvtLogFormat.Heading($"File {child.index:00} / {child.total:00} · {child.status}"));
            output.Write(DdvtLogFormat.Fields(child.inputs.Distinct()));
            if (child.analysis.Count > 0)
            {
                output.Write(DdvtLogFormat.Heading("Analysis and options"));
                output.Write(DdvtLogFormat.Fields(child.analysis));
            }
            if (child.steps.Count > 0)
            {
                output.Write(DdvtLogFormat.Heading("Operations"));
                foreach (string step in child.steps.Distinct()) output.WriteLine("  • " + step);
            }
            if (child.notes.Count > 0)
            {
                output.Write(DdvtLogFormat.Heading("Notes"));
                output.Write(DdvtLogFormat.Fields(child.notes));
            }
            output.WriteLine("  Duration  " + (DateTime.Now - child.started).ToString(@"hh\:mm\:ss"));
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            if (parent is not null) parent.WritePair(this);
            else output?.Dispose();
        }
    }
}

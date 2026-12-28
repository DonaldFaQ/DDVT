namespace DDVT.Toolset.Core.Analysis;

public enum AnalysisKind { Video, Rpu, Letterbox, Preview }

public sealed record AnalysisUpdate(Guid Id, string Path, AnalysisKind Kind, double? Progress, bool Finished, bool Failed, long? Frame = null, long? Total = null, bool Skipped = false);

public sealed class AnalysisActivity : IDisposable
{
    public static event Action<AnalysisUpdate>? Changed;
    private readonly Guid _id = Guid.NewGuid();
    private readonly string _path;
    private readonly AnalysisKind _kind;
    private bool _finished;
    private double? _progress;
    private long? _frame, _total;

    private AnalysisActivity(string path, AnalysisKind kind)
    {
        _path = path;
        _kind = kind;
        Publish(false);
    }

    public static AnalysisActivity Start(string path, AnalysisKind kind) => new(path, kind);

    public void Report(string status)
    {
        var parts = status.Split('|');
        if (parts.Length >= 4 && parts[0] == "CROPDETECT" &&
            int.TryParse(parts[2], out var current) && int.TryParse(parts[3], out var total) && total > 0)
        {
            _frame = parts[1] == "START" ? current - 1 : current;
            _total = total;
            _progress = Math.Clamp((current - (parts[1] == "START" ? 1 : 0)) * 100.0 / total, 0, 100);
            Publish(false);
        }
    }

    public void ReportProgress(double progress, long? frame = null, long? total = null)
    {
        _frame = frame;
        _total = total;
        _progress = Math.Clamp(progress, 0, 100);
        Publish(false);
    }

    public void Complete()
    {
        _finished = true;
        _progress = 100;
        Publish(false);
    }

    public void Skip()
    {
        _finished = true;
        Publish(false, skipped: true);
    }

    private void Publish(bool failed, bool skipped = false) => Changed?.Invoke(new(_id, _path, _kind, _progress, _finished, failed, _frame, _total, skipped));

    public void Dispose()
    {
        if (!_finished)
        {
            _finished = true;
            Publish(true);
        }
    }
}

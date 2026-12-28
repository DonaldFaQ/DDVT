using System.IO;

namespace DDVT.Toolset.Core.Tools;

// The batch API writes files directly. Sample the current output file while
// keeping completed file sizes, so solid archives can be decoded in one pass.
internal sealed class BatchArchiveProgress : IDisposable
{
    private readonly object _gate = new();
    private readonly IProgress<UpdateProgress>? _progress;
    private readonly long _total;
    private readonly Timer? _timer;
    private string? _current;
    private long _currentSize, _completed;
    private bool _finished;

    internal BatchArchiveProgress(ulong total, IProgress<UpdateProgress>? progress)
    {
        _total = checked((long)total);
        _progress = progress;
        if (progress is not null)
        {
            progress.Report(new(true, 0, _total > 0 ? _total : null, Extracting: true));
            _timer = new Timer(_ => Report(), null, 150, 150);
        }
    }

    internal void StartFile(string path, ulong size)
    {
        lock (_gate)
        {
            _completed = checked(_completed + _currentSize);
            _current = path;
            _currentSize = checked((long)size);
        }
    }

    private void Report()
    {
        lock (_gate)
        {
            if (_finished) return;
            long currentLength = 0;
            if (_current is not null)
            {
                try { currentLength = Math.Min(_currentSize, new FileInfo(_current).Length); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            _progress?.Report(new(true, _completed + currentLength, _total > 0 ? _total : null, Extracting: true));
        }
    }

    internal void Complete()
    {
        lock (_gate)
        {
            _finished = true;
            _progress?.Report(new(true, _total, _total > 0 ? _total : null, Extracting: true));
        }
    }

    public void Dispose()
    {
        lock (_gate) _finished = true;
        _timer?.Dispose();
    }
}

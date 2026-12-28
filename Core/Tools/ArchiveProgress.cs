using System.Diagnostics;
using System.IO;

namespace DDVT.Toolset.Core.Tools;

internal sealed class ArchiveProgress
{
    private readonly IProgress<UpdateProgress>? _progress;
    private readonly CancellationToken _token;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly long _total;
    private long _written;
    private long _lastReport;

    internal ArchiveProgress(ulong total, IProgress<UpdateProgress>? progress, CancellationToken token)
    {
        _total = checked((long)total);
        _progress = progress;
        _token = token;
        Report();
    }

    private void Report()
    {
        _lastReport = _clock.ElapsedMilliseconds;
        _progress?.Report(new(true, _written, _total > 0 ? _total : null, Extracting: true));
    }

    internal void Advance(int count)
    {
        _token.ThrowIfCancellationRequested();
        _written = checked(_written + count);
        if (_clock.ElapsedMilliseconds - _lastReport >= 100) Report();
    }

    internal void Complete() => Report();

    internal Stream Wrap(Stream output) => new CountingStream(output, this);

    private sealed class CountingStream(Stream output, ArchiveProgress progress) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => output.CanSeek;
        public override bool CanWrite => true;
        public override long Length => output.Length;
        public override long Position { get => output.Position; set => output.Position = value; }
        public override void Flush() => output.Flush();
        public override long Seek(long offset, SeekOrigin origin) => output.Seek(offset, origin);
        public override void SetLength(long value) => output.SetLength(value);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count)
        {
            output.Write(buffer, offset, count);
            progress.Advance(count);
        }
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            output.Write(buffer);
            progress.Advance(buffer.Length);
        }
    }
}

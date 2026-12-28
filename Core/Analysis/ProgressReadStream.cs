namespace DDVT.Toolset.Core.Analysis;

/// <summary>Reports bytes actually read from a seekable input stream.</summary>
internal sealed class ProgressReadStream(Stream source, Action<double>? report) : Stream
{
    private int _lastPercent = -1;
    private void Report()
    {
        if (report is null || !source.CanSeek || source.Length <= 0) return;
        int percent = (int)Math.Clamp(source.Position * 100.0 / source.Length, 0, 100);
        if (percent == _lastPercent) return;
        _lastPercent = percent;
        report(percent);
    }
    public override int Read(byte[] buffer, int offset, int count) { int n = source.Read(buffer, offset, count); Report(); return n; }
    public override int Read(Span<byte> buffer) { int n = source.Read(buffer); Report(); return n; }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
    { int n = await source.ReadAsync(buffer, token); Report(); return n; }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) =>
        ReadAsync(buffer.AsMemory(offset, count), token).AsTask();
    public override bool CanRead => source.CanRead;
    public override bool CanSeek => source.CanSeek;
    public override bool CanWrite => false;
    public override long Length => source.Length;
    public override long Position { get => source.Position; set => source.Position = value; }
    public override long Seek(long offset, SeekOrigin origin) => source.Seek(offset, origin);
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

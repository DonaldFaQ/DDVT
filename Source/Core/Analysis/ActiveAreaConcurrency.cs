namespace DDVT.Toolset.Core.Analysis;

// Shared across simultaneous source analyses.
internal static class ActiveAreaConcurrency
{
    private static readonly object Gate = new();
    private static int _limit = 10, _running;
    private static TaskCompletionSource _changed = NewSignal();
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public static void Configure(int limit)
    {
        lock (Gate)
        {
            _limit = Math.Clamp(limit, 1, 20);
            var signal = _changed;
            _changed = NewSignal();
            signal.TrySetResult();
        }
    }

    public static async Task<IDisposable> EnterAsync(CancellationToken token)
    {
        while (true)
        {
            Task wait;
            lock (Gate)
            {
                token.ThrowIfCancellationRequested();
                if (_running < _limit) { _running++; return new Lease(); }
                wait = _changed.Task;
            }
            await wait.WaitAsync(token).ConfigureAwait(false);
        }
    }

    private sealed class Lease : IDisposable
    {
        private bool _released;
        public void Dispose()
        {
            lock (Gate)
            {
                if (_released) return;
                _released = true;
                _running--;
                var signal = _changed;
                _changed = NewSignal();
                signal.TrySetResult();
            }
        }
    }
}

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Shares the L5 RPU scene-cut export between monitors for an unchanged source.</summary>
internal static class SessionSceneCutsCache
{
    private sealed class Flight
    {
        internal readonly CancellationTokenSource Cancellation = new();
        internal readonly Dictionary<Guid, IProgress<double?>> Listeners = new();
        internal Task<long[]> Task = null!;
        internal int Waiters;
        internal double? LastProgress;
        internal bool HasProgress;
    }

    private sealed class Relay(Action<double?> report) : IProgress<double?>
    {
        public void Report(double? value) => report(value);
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<(MediaFileIdentity Source, bool Hdr, int? Stream), Flight> Flights = new();
    private static readonly MediaFileIdentityProvider Identity = new();

    internal static async Task<long[]?> FindAsync(string path, CancellationToken token = default, bool hdr = false)
    {
        var source = await Identity.CreateAsync(path, token);
        var key = source with { FullPath = source.FullPath.ToUpperInvariant() };
        lock (Gate)
            return Flights.TryGetValue((key, hdr, null), out var flight) && flight.Task.IsCompletedSuccessfully
                ? flight.Task.Result : null;
    }

    internal static async Task<long[]> GetAsync(string path,
        Func<CancellationToken, IProgress<double?>, Task<long[]>> read,
        IProgress<double?>? progress, CancellationToken token, bool hdr = false, int? streamIndex = null)
    {
        var source = await Identity.CreateAsync(path, token);
        var key = (source with { FullPath = source.FullPath.ToUpperInvariant() }, hdr, streamIndex);
        var listener = Guid.NewGuid();
        Flight flight;
        lock (Gate)
        {
            if (!Flights.TryGetValue(key, out flight!))
            {
                flight = new Flight();
                Flights[key] = flight;
                var current = flight;
                current.Task = RunAsync(current);
                async Task<long[]> RunAsync(Flight active)
                {
                    var result = await read(active.Cancellation.Token, new Relay(value =>
                    {
                        IProgress<double?>[] listeners;
                        lock (Gate)
                        {
                            active.LastProgress = value;
                            active.HasProgress = true;
                            listeners = active.Listeners.Values.ToArray();
                        }
                        foreach (var target in listeners) target.Report(value);
                    }));
                    if (source != await Identity.CreateAsync(path, active.Cancellation.Token))
                        throw new IOException(T("Source changed during analysis."));
                    return result;
                }
            }
            flight.Waiters++;
            if (progress is not null)
            {
                flight.Listeners[listener] = progress;
                if (flight.HasProgress) progress.Report(flight.LastProgress);
            }
        }
        try
        {
            return await flight.Task.WaitAsync(token);
        }
        finally
        {
            lock (Gate)
            {
                flight.Listeners.Remove(listener);
                flight.Waiters--;
                if (Flights.GetValueOrDefault(key) == flight)
                {
                    if (flight.Task.IsFaulted || flight.Task.IsCanceled ||
                        (!flight.Task.IsCompleted && flight.Waiters == 0))
                    {
                        Flights.Remove(key);
                        if (!flight.Task.IsCompleted) flight.Cancellation.Cancel();
                    }
                }
            }
        }
    }
}

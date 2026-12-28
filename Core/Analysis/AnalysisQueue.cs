namespace DDVT.Toolset.Core.Analysis;

/// <summary>Starts independent analysis jobs concurrently. Callers own cancellation and result matching.</summary>
public sealed class AnalysisQueue
{
    public async Task<T> Enqueue<T>(Func<Task<T>> work, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        return await work();
    }

    public Task Enqueue(Func<Task> work, CancellationToken token = default) =>
        Enqueue(async () => { await work(); return true; }, token);
}

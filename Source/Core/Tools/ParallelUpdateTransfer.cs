using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace DDVT.Toolset.Core.Tools;

internal static class ParallelUpdateTransfer
{
    internal const long MinimumSize = 32L * 1024 * 1024;
    private const int Connections = 4;

    internal static async Task DownloadAsync(HttpClient client, Uri uri, string destination, long total,
        IProgress<UpdateProgress>? progress, CancellationToken token, Action<HttpResponseMessage>? validate,
        RangeConditionHeaderValue version)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var file = File.OpenHandle(destination, FileMode.Create, FileAccess.Write, FileShare.Read,
            FileOptions.Asynchronous | FileOptions.RandomAccess);
        RandomAccess.SetLength(file, total);
        long received = 0, lastReport = Environment.TickCount64;
        progress?.Report(new(false, 0, total));

        async Task DownloadPart(long start, long end)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(start, end);
                request.Headers.IfRange = version;
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token);
                response.EnsureSuccessStatusCode();
                validate?.Invoke(response);
                var range = response.Content.Headers.ContentRange;
                if (response.StatusCode != HttpStatusCode.PartialContent || range?.From != start ||
                    range.To != end || range.Length != total)
                    throw new InvalidDataException("Server does not support the requested byte range.");
                await using var input = await response.Content.ReadAsStreamAsync(stop.Token);
                byte[] buffer = new byte[128 * 1024];
                long offset = start;
                while (offset <= end)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(45));
                    int count = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, end - offset + 1)), timeout.Token);
                    if (count == 0) throw new HttpRequestException("Incomplete range download.");
                    await RandomAccess.WriteAsync(file, buffer.AsMemory(0, count), offset, stop.Token);
                    offset += count;
                    long current = Interlocked.Add(ref received, count);
                    long now = Environment.TickCount64, previous = Interlocked.Read(ref lastReport);
                    if (now - previous >= 100 && Interlocked.CompareExchange(ref lastReport, now, previous) == previous)
                        progress?.Report(new(false, current, total));
                }
            }
            catch { stop.Cancel(); throw; }
        }

        var tasks = new Task[Connections];
        long part = total / Connections;
        for (int i = 0; i < Connections; i++)
            tasks[i] = DownloadPart(i * part, i == Connections - 1 ? total - 1 : (i + 1) * part - 1);
        await Task.WhenAll(tasks);
        progress?.Report(new(false, total, total));
    }
}

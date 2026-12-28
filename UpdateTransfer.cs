using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace DDVT.Toolset.Core.Tools;

public sealed record UpdateProgress(bool Installing, long Received = 0, long? Total = null, bool Extracting = false, bool Building = false);

internal static class UpdateTransfer
{
    internal static async Task DownloadAsync(HttpClient client, Uri uri, string destination,
        IProgress<UpdateProgress>? progress, CancellationToken token, Action<HttpResponseMessage>? validate = null)
    {
        const int attempts = 3;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await DownloadOnceAsync(client, uri, destination, progress, token, validate);
                return;
            }
            catch (Exception ex) when (attempt < attempts && !token.IsCancellationRequested && IsTransient(ex))
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt), token);
            }
        }
    }

    private static bool IsTransient(Exception error) => error switch
    {
        HttpRequestException http when http.StatusCode is { } status =>
            status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status >= 500,
        HttpRequestException => true,
        TimeoutException => true,
        IOException io when io.InnerException is SocketException or HttpRequestException => true,
        OperationCanceledException => true,
        _ => false
    };

    private static async Task DownloadOnceAsync(HttpClient client, Uri uri, string destination,
        IProgress<UpdateProgress>? progress, CancellationToken token, Action<HttpResponseMessage>? validate,
        bool allowParallel = true)
    {
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        validate?.Invoke(response);
        long? total = response.Content.Headers.ContentLength;
        System.Net.Http.Headers.RangeConditionHeaderValue? version = response.Headers.ETag is { IsWeak: false } tag
            ? new(tag)
            : response.Content.Headers.LastModified is { } modified ? new(modified) : null;
        if (allowParallel && total >= ParallelUpdateTransfer.MinimumSize &&
            version is not null && response.Headers.AcceptRanges.Contains("bytes", StringComparer.OrdinalIgnoreCase))
        {
            Uri downloadUri = response.RequestMessage?.RequestUri ?? uri;
            response.Dispose();
            try
            {
                await ParallelUpdateTransfer.DownloadAsync(client, downloadUri, destination, total.Value, progress, token, validate, version);
                return;
            }
            catch (Exception ex) when (!token.IsCancellationRequested &&
                ex is HttpRequestException or IOException or OperationCanceledException)
            {
                // Some servers advertise ranges but ignore them after a redirect.
                await DownloadOnceAsync(client, uri, destination, progress, token, validate, allowParallel: false);
                return;
            }
        }
        progress?.Report(new(false, 0, total));
        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = File.Create(destination);
        byte[] buffer = new byte[81920];
        long received = 0;
        long lastReport = 0;
        while (true)
        {
            using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            readTimeout.CancelAfter(TimeSpan.FromSeconds(45));
            int count;
            try { count = await input.ReadAsync(buffer.AsMemory(), readTimeout.Token); }
            catch (IOException ex) { throw new HttpRequestException("Download stream failed.", ex); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            { throw new TimeoutException("Download stream stalled."); }
            if (count == 0) break;
            await output.WriteAsync(buffer.AsMemory(0, count), token);
            received += count;
            if (received - lastReport >= 65536)
            {
                progress?.Report(new(false, received, total));
                lastReport = received;
            }
        }
        if (total.HasValue && received != total.Value)
            throw new HttpRequestException("Incomplete download.");
        progress?.Report(new(false, received, total));
    }
}

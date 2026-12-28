using System.Net.Http;

namespace DDVT.Toolset.Core.Tools;

public sealed record UpdateProgress(bool Installing, long Received = 0, long? Total = null);

internal static class UpdateTransfer
{
    internal static async Task DownloadAsync(HttpClient client, Uri uri, string destination,
        IProgress<UpdateProgress>? progress, CancellationToken token, Action<HttpResponseMessage>? validate = null)
    {
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        validate?.Invoke(response);
        long? total = response.Content.Headers.ContentLength;
        progress?.Report(new(false, 0, total));
        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = File.Create(destination);
        byte[] buffer = new byte[81920];
        long received = 0;
        long lastReport = 0;
        int count;
        while ((count = await input.ReadAsync(buffer, token)) != 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, count), token);
            received += count;
            if (received - lastReport >= 65536)
            {
                progress?.Report(new(false, received, total));
                lastReport = received;
            }
        }
        progress?.Report(new(false, received, total));
    }
}

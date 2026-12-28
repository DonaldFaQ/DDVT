using System.Collections.Concurrent;
using System.Text.Json;

namespace DDVT.Toolset.Core.Analysis;

public sealed record Hdr10PlusJsonAnalysis(string? Profile)
{
    public bool IsValid => Profile is "A" or "B";
}

public static class Hdr10PlusJsonValidator
{
    private static readonly ConcurrentDictionary<(string Path, long Length, long Modified), Hdr10PlusJsonAnalysis> Cache = new();

    public static Task<Hdr10PlusJsonAnalysis> AnalyzeAsync(string path, CancellationToken token = default) =>
        Task.Run(() => Analyze(path, token), token);

    private static Hdr10PlusJsonAnalysis Analyze(string path, CancellationToken token)
    {
        try
        {
            var file = new FileInfo(Path.GetFullPath(path));
            if (!file.Exists || !FileInputRules.IsJson(file.FullName)) return new(null);
            var key = (file.FullName.ToUpperInvariant(), file.Length, file.LastWriteTimeUtc.Ticks);
            if (Cache.TryGetValue(key, out var cached)) return cached;
            using var stream = file.OpenRead();
            byte[] buffer = new byte[65536];
            int count = stream.Read(buffer);
            if (count >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF)
            { Buffer.BlockCopy(buffer, 3, buffer, 0, count - 3); count -= 3; }
            var state = new JsonReaderState();
            string? profile = null;
            bool pending = false, invalid = false, rootObject = false;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int read = count == buffer.Length ? -1 : stream.Read(buffer, count, buffer.Length - count);
                count += Math.Max(0, read);
                bool final = read == 0;
                int consumed = ReadChunk(buffer.AsSpan(0, count), final, ref state,
                    ref pending, ref profile, ref invalid, ref rootObject);
                if (final) break;
                count -= consumed;
                Buffer.BlockCopy(buffer, consumed, buffer, 0, count);
                if (count == buffer.Length)
                {
                    if (buffer.Length >= 16 * 1024 * 1024) return new(null);
                    Array.Resize(ref buffer, buffer.Length * 2);
                }
            }
            var result = new Hdr10PlusJsonAnalysis(rootObject && !invalid ? profile : null);
            file.Refresh();
            if (file.Exists && file.Length == key.Length && file.LastWriteTimeUtc.Ticks == key.Ticks)
            {
                if (Cache.Count > 128) Cache.Clear();
                Cache[key] = result;
            }
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        { return new(null); }
    }

    private static int ReadChunk(ReadOnlySpan<byte> bytes, bool final, ref JsonReaderState state,
        ref bool pending, ref string? profile, ref bool invalid, ref bool rootObject)
    {
        var reader = new Utf8JsonReader(bytes, final, state);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.StartObject && reader.CurrentDepth == 0) rootObject = true;
            if (pending)
            {
                string? value = reader.TokenType == JsonTokenType.String ? reader.GetString()?.Trim().ToUpperInvariant() : null;
                if (value is not ("A" or "B") || (profile is not null && profile != value)) invalid = true;
                else profile = value;
                pending = false;
            }
            if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth is 1 or 2 &&
                reader.ValueTextEquals("HDR10plusProfile")) pending = true;
        }
        state = reader.CurrentState;
        return checked((int)reader.BytesConsumed);
    }
}

using System.Security.Cryptography;

namespace DDVT.Toolset.Core.Analysis;

public sealed class MediaFileIdentityProvider
{
    private const int SampleSize = 1024 * 1024;

    public async Task<MediaFileIdentity> CreateAsync(string path, CancellationToken cancellationToken = default)
    {
        if (BluRayPlaylists.GetSelection(path) is { } selection &&
            Path.GetExtension(selection.Source).Equals(".iso", StringComparison.OrdinalIgnoreCase))
        {
            var iso = await CreateAsync(selection.Source, cancellationToken);
            return iso with { FullPath = iso.FullPath + "|" + Path.GetFileName(path) };
        }
        var fullPath = Path.GetFullPath(path);
        var info = new FileInfo(fullPath);
        if (!info.Exists) throw new FileNotFoundException(T("Media file not found."), fullPath);
        var initialLength = info.Length;
        var initialWriteTime = info.LastWriteTimeUtc;

        await using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[SampleSize];
        var firstCount = await stream.ReadAsync(buffer, cancellationToken);
        hash.AppendData(buffer, 0, firstCount);

        if (stream.Length > SampleSize)
        {
            stream.Position = Math.Max(SampleSize, stream.Length - SampleSize);
            var lastCount = await stream.ReadAsync(buffer, cancellationToken);
            hash.AppendData(buffer, 0, lastCount);
        }

        hash.AppendData(BitConverter.GetBytes(stream.Length));
        var sampleHash = Convert.ToHexString(hash.GetHashAndReset());
        info.Refresh();
        if (!info.Exists || info.Length != initialLength || info.LastWriteTimeUtc != initialWriteTime || stream.Length != initialLength)
            throw new IOException(T("The media file changed while its cache identity was being calculated. Please retry."));
        return new MediaFileIdentity(fullPath, initialLength, initialWriteTime, sampleHash);
    }
}

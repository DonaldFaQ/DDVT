using System.IO;
using SevenZipExtractor;

namespace DDVT.Toolset.Core.Tools;

/// <summary>Reads archives using the bundled x64 7-Zip library.</summary>
internal static class EmbeddedArchive
{
    internal static ArchiveFile Open(string archive, string workDirectory, SevenZipFormat? format = null)
    {
        if (format is null)
        {
            using var input = File.OpenRead(archive);
            byte[] signature = new byte[8];
            int length = input.Read(signature);
            if (length >= 6 && signature.AsSpan(0, 6).SequenceEqual(new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }))
                format = SevenZipFormat.SevenZip;
            else if (length >= 4 && signature[0] == 0x50 && signature[1] == 0x4B)
                format = SevenZipFormat.Zip;
            else if (length >= 4 && signature[0] == 0x52 && signature[1] == 0x61 && signature[2] == 0x72)
                format = SevenZipFormat.Rar;
            else if (length >= 2 && signature[0] == 0x1F && signature[1] == 0x8B)
                format = SevenZipFormat.GZip;
            else if (length >= 6 && signature.AsSpan(0, 6).SequenceEqual(new byte[] { 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00 }))
                format = SevenZipFormat.XZ;
        }
        string library = Path.Combine(workDirectory, "7z.dll");
        using (var resource = typeof(EmbeddedArchive).Assembly.GetManifestResourceStream("DDVT.7z.dll")
            ?? throw new InvalidDataException("Archive library missing."))
        using (var output = File.Create(library)) resource.CopyTo(output);
        var stream = File.OpenRead(archive);
        try { return new ArchiveFile(stream, format, library); }
        catch { stream.Dispose(); throw; }
    }

    internal static void ExtractAll(string archive, string workDirectory, string destination, CancellationToken token,
        SevenZipFormat? format = null)
    {
        using var package = Open(archive, workDirectory, format);
        string root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        ulong total = 0;
        foreach (var entry in package.Entries)
        {
            token.ThrowIfCancellationRequested();
            total = checked(total + entry.Size);
            if (total > 20UL * 1024 * 1024 * 1024) throw new InvalidDataException("Archive is too large.");
            if (entry.IsFolder) continue;
            string name = entry.FileName.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            string target = Path.GetFullPath(Path.Combine(root, name));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid archive entry path.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
            entry.Extract(output, null);
        }
    }

    // Keep failed partial output separate from the fallback extraction.
    internal static async Task<string> ExtractWithFallbackAsync(string archive, string workDirectory,
        string destination, CancellationToken token, SevenZipFormat? format = null)
    {
        Directory.CreateDirectory(destination);
        try
        {
            await Task.Run(() => ExtractAll(archive, workDirectory, destination, token, format), token);
            return destination;
        }
        catch (Exception firstError) when (firstError is not OperationCanceledException && !token.IsCancellationRequested)
        {
            string fallback = destination + "-unrar-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(fallback);
            try
            {
                await Task.Run(() => UnrarArchive.Extract(archive, workDirectory, fallback, token), token);
                return fallback;
            }
            catch (Exception fallbackError) when (fallbackError is not OperationCanceledException && !token.IsCancellationRequested)
            { throw new IOException("Archive extraction failed with 7-Zip and UnRAR.", new AggregateException(firstError, fallbackError)); }
        }
    }
}

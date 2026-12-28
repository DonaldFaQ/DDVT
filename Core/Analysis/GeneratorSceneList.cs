using System.Globalization;

namespace DDVT.Toolset.Core.Analysis;

internal static class GeneratorSceneList
{
    internal static async Task WriteAsync(string input, string output, long frames, CancellationToken token)
    {
        if (!Path.GetExtension(input).Equals(".txt", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(T("Please select a supported input ({0}).", "TXT · SceneCuts"));
        var cuts = new SortedSet<long> { 0 };
        using var reader = File.OpenText(input);
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (!long.TryParse(line.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long frame) ||
                frame < 0 || frame > frames)
                throw new InvalidDataException(T("Invalid scene-cut frame number."));
            // A final exclusive end marker is accepted from an exported shot list.
            if (frame < frames) cuts.Add(frame);
        }
        cuts.Add(frames);
        await File.WriteAllLinesAsync(output, cuts.Select(n => n.ToString(CultureInfo.InvariantCulture)), token);
    }
}

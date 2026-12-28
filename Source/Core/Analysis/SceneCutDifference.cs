namespace DDVT.Toolset.Core.Analysis;

public sealed record SceneCutDifferenceEntry(string Source, int Line, long Frame);

/// <summary>Compares frame numbers from two scene-cut lists.</summary>
public static class SceneCutDifference
{
    public static IReadOnlyList<SceneCutDifferenceEntry> Compare(
        IEnumerable<long> first, IEnumerable<long> second, string firstName, string secondName)
    {
        static Dictionary<long, int> Index(IEnumerable<long> frames)
        {
            var result = new Dictionary<long, int>();
            int line = 0;
            foreach (long frame in frames) result[frame] = ++line;
            return result;
        }

        var a = Index(first);
        var b = Index(second);
        return a.Where(p => !b.ContainsKey(p.Key)).Select(p => new SceneCutDifferenceEntry(firstName, p.Value, p.Key))
            .Concat(b.Where(p => !a.ContainsKey(p.Key)).Select(p => new SceneCutDifferenceEntry(secondName, p.Value, p.Key)))
            .OrderBy(p => p.Line).ThenBy(p => p.Source, StringComparer.Ordinal).ToArray();
    }
}

using System.Net.Http;
using System.Text.RegularExpressions;

namespace DDVT.Toolset.Core.Tools;

/// <summary>Reads public release assets when the unauthenticated API is rate limited.</summary>
internal static class GitHubReleasePage
{
    internal sealed record Asset(string Name, Uri Url, string? Sha256);
    internal sealed record Release(string Tag, IReadOnlyList<Asset> Assets);

    internal static async Task<Release> LatestAsync(HttpClient client, string repository, CancellationToken token)
    {
        string page = await client.GetStringAsync($"https://github.com/{repository}/releases/latest", token);
        string prefix = Regex.Escape(repository);
        var tagMatch = Regex.Match(page, $@"{prefix}/releases/expanded_assets/(?<tag>[^""<>/\s?]+)", RegexOptions.IgnoreCase);
        if (!tagMatch.Success) throw new InvalidDataException("GitHub release information unavailable.");
        string tag = Uri.UnescapeDataString(tagMatch.Groups["tag"].Value);
        string html = await client.GetStringAsync($"https://github.com/{repository}/releases/expanded_assets/{Uri.EscapeDataString(tag)}", token);
        var pattern = $@"href=""(?<url>/{prefix}/releases/download/[^""/]+/(?<file>[^""/]+))""(?<body>[\s\S]*?)(?=href=""/{prefix}/releases/download/|\z)";
        var assets = new List<Asset>();
        foreach (Match match in Regex.Matches(html, pattern, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(3)))
        {
            string file = Uri.UnescapeDataString(match.Groups["file"].Value);
            var digest = Regex.Match(match.Groups["body"].Value, @"sha256:(?<hash>[a-fA-F0-9]{64})");
            assets.Add(new(file, new Uri("https://github.com" + match.Groups["url"].Value),
                digest.Success ? digest.Groups["hash"].Value : null));
        }
        if (assets.Count == 0) throw new InvalidDataException("GitHub release assets unavailable.");
        return new(tag, assets);
    }
}

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

internal static class CmAnalyzeInput
{
    internal sealed record Prepared(string Path, long Frames, string Rate, string SourceFormat,
        bool SupportsTuning, bool SaveVersion4);

    internal static async Task<Prepared> PrepareAsync(List<string> encode, string mov, string input,
        string? targetFps, ToolLocator tools, ProcessRunner runner, CancellationToken token)
    {
        string Need(string name) => tools.Find(name) ?? throw new FileNotFoundException(
            T("Required tool '{0}' is missing from the tools folder.", name));
        async Task<string> Run(string name, params string[] args)
        {
            var result = await runner.RunAsync(Need(name), args, cancellationToken: token);
            if (result.ExitCode != 0)
                throw new IOException(T("{0} failed (exit code {1}): {2}", name, result.ExitCode, result.StandardError.Trim()));
            return result.StandardOutput + Environment.NewLine + result.StandardError;
        }

        string version = await Run("cm_analyze.exe", "-v");
        var match = Regex.Match(version, @"cm_analyze\s+(?:version:\s*)?(\d+)\.", RegexOptions.IgnoreCase);
        if (!match.Success || match.Groups[1].Value != "5")
            throw new InvalidDataException(T("The CM Analyze input could not be prepared."));

        await Run("ffmpeg.exe", [.. encode]);
        string probe = await Run("ffprobe.exe", "-v", "error", "-select_streams", "v:0",
            "-show_entries", "stream=nb_frames,avg_frame_rate,r_frame_rate", "-of", "json", mov);
        using var document = JsonDocument.Parse(probe);
        var stream = document.RootElement.GetProperty("streams")[0];
        if (!stream.TryGetProperty("nb_frames", out var count) ||
            !long.TryParse(count.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long frames) || frames <= 0)
            throw new InvalidDataException(T("The video frame count could not be determined."));
        string rate = targetFps ?? (stream.TryGetProperty("avg_frame_rate", out var fps) ? fps.GetString() : null) ?? "";
        if (!Regex.IsMatch(rate, @"^\d+(?:/\d+)?$") || rate.StartsWith("0", StringComparison.Ordinal))
            throw new InvalidDataException(T("The video frame rate could not be determined."));
        return new Prepared(mov, frames, rate, "pq bt2020", true, false);
    }
}

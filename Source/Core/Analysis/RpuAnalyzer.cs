using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>
/// Reads Dolby Vision RPU metadata. The raw summary is retained for fields not yet typed.
/// </summary>
public sealed class RpuAnalyzer
{
    public static bool IsValidXmlGeneration(ProcessResult result, string outputPath) =>
        result.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0 &&
        !Regex.IsMatch(result.StandardError + "\n" + result.StandardOutput,
            @"(?im)^\s*(?:\[[^\]\r\n]*\]\s*)?(?:error|fatal|panic)(?:\b|\[)", RegexOptions.CultureInvariant);

    public const int CacheSchemaVersion = 4;
    public const string CacheKey = "DolbyVision.RpuAnalysis";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<MediaFileIdentity, RpuAnalysis> SessionReports = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<MediaFileIdentity, SemaphoreSlim> SessionGates = new();
    private static readonly MediaFileIdentityProvider Identity = new();

    private readonly ToolLocator _tools;
    private readonly ProcessRunner _processes;
    private readonly SharedAnalysisService? _sharedAnalysis;

    public RpuAnalyzer(ToolLocator tools, ProcessRunner processes,
        SharedAnalysisService? sharedAnalysis = null)
    {
        _tools = tools;
        _processes = processes;
        _sharedAnalysis = sharedAnalysis;
    }

    public async Task<RpuAnalysis> AnalyzeAsync(string rpuPath, CancellationToken cancellationToken = default, bool trackActivity = true)
    {
        ValidateRpuFile(rpuPath);
        var identity = await Identity.CreateAsync(rpuPath, cancellationToken);
        if (SessionReports.TryGetValue(identity, out var cached)) return cached;
        var gate = SessionGates.GetOrAdd(identity, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (SessionReports.TryGetValue(identity, out cached)) return cached;
            var result = await AnalyzeCoreAsync(identity.FullPath, cancellationToken, trackActivity);
            if (identity == await Identity.CreateAsync(rpuPath, cancellationToken)) SessionReports[identity] = result;
            return result;
        }
        finally { gate.Release(); }
    }

    public async Task<(RpuAnalysis Analysis, AnalysisCacheState CacheState)> AnalyzeCachedAsync(
        string rpuPath, CancellationToken cancellationToken = default)
    {
        ValidateRpuFile(rpuPath);
        if (_sharedAnalysis is null)
            return (await AnalyzeAsync(rpuPath, cancellationToken), AnalysisCacheState.Miss);

        return await _sharedAnalysis.GetOrAnalyzeAsync(
            rpuPath, CacheKey, CacheSchemaVersion,
            ct => AnalyzeAsync(rpuPath, ct), cancellationToken);
    }

    private async Task<RpuAnalysis> AnalyzeCoreAsync(string rpuPath, CancellationToken cancellationToken, bool trackActivity = true)
    {
        using var silentRpuAnalysis = _processes.SuppressLogging();
        using var activity = trackActivity ? AnalysisActivity.Start(rpuPath, AnalysisKind.Rpu) : null;
        var doviTool = _tools.Find("dovi_tool.exe")
            ?? throw new FileNotFoundException(T("dovi_tool.exe was not found in the external tools directory."));

        // The summary contains all RPU values required by the MediaInfo module.
        // No per-frame JSON call is necessary.
        var summaryResult = await _processes.RunAsync(doviTool,
            new[] { "info", "-s", rpuPath }, Path.GetDirectoryName(rpuPath), cancellationToken);
        if (summaryResult.ExitCode != 0) throw new InvalidDataException(T("The file could not be recognized as a Dolby Vision RPU."));

        var summary = FirstNonEmpty(summaryResult.StandardOutput, summaryResult.StandardError);
        if (string.IsNullOrWhiteSpace(summary))
            throw new InvalidDataException(T("The file could not be recognized as a Dolby Vision RPU."));

        var fields = ParseSummary(summary);
        // A successful exit can still contain only diagnostics or an empty summary.
        if (fields.Profile is null || fields.FrameCount is not > 0)
            throw new InvalidDataException(T("The file could not be recognized as a Dolby Vision RPU."));
        var result = new RpuAnalysis(
            rpuPath, new FileInfo(rpuPath).Length,
            fields.Profile, fields.ProfileDescription, fields.CompatibilityId,
            fields.DmVersion, fields.FrameCount, fields.ShotCount,
            fields.MasteringDisplay, fields.L1ContentLightLevel, fields.L5Offsets,
            fields.L6Metadata, fields.L2Trims,
            fields.ActiveArea, fields.ElType, summary, string.Empty)
        {
            L9MasteringDcp = Regex.Match(summary, @"(?im)^\s*L9\s+MDP\s*:\s*(.+?)\s*$") is { Success: true } match ? match.Groups[1].Value.Trim() : null
        };
        activity?.Complete();
        return result;
    }

    private static void ValidateRpuFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException(T("An RPU file path is required."), nameof(path));
        if (!File.Exists(path)) throw new FileNotFoundException(T("RPU file not found."), path);
        if (!string.Equals(Path.GetExtension(path), ".bin", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(T("The RPU analyzer currently accepts extracted .bin files."), nameof(path));
        if (new FileInfo(path).Length == 0) throw new InvalidDataException(T("The RPU file is empty."));
    }

    private static void EnsureSuccess(ProcessResult result, string operation)
    {
        if (result.ExitCode != 0)
            throw new InvalidOperationException(T("{0} failed with exit code {1}: {2}", operation, result.ExitCode, result.StandardError));
    }

    private static string FirstNonEmpty(string first, string second) =>
        !string.IsNullOrWhiteSpace(first) ? first : second;

    private static (string? Profile, string? ProfileDescription, string? CompatibilityId,
        string? DmVersion, long? FrameCount, long? ShotCount, string? MasteringDisplay,
        string? L1ContentLightLevel, string? L5Offsets, string? L6Metadata, string? L2Trims,
        ActiveArea? ActiveArea, string? ElType) ParseSummary(string text)
    {
        string? Find(string pattern)
        {
            var match = Regex.Match(text, pattern, RegexOptions.IgnoreCase | RegexOptions.Multiline);
            return match.Success ? match.Groups[1].Value.Trim() : null;
        }

        var profileLine = Find(@"^\s*Profile\s*:\s*(.+?)\s*$");
        var profileMatch = profileLine is null ? Match.Empty :
            Regex.Match(profileLine, @"(?<profile>\d+)(?:\.(?<compat>\d+))?");
        var dm = Find(@"^\s*DM version\s*:\s*(.+?)\s*$");
        var framesText = Find(@"^\s*Frames\s*:\s*(\d+)\b");
        var shotsText = Find(@"^\s*(?:Scene/)?shot count\s*:\s*(\d+)\b");
        var mastering = Find(@"^\s*RPU mastering display\s*:\s*(.+?)\s*$");
        var l1 = Find(@"^\s*RPU content light level \(L1\)\s*:\s*(.+?)\s*$");
        var l5 = Find(@"^\s*L5 offsets\s*:\s*(.+?)\s*$");
        var l6 = Find(@"^\s*L6 metadata\s*:\s*(.+?)\s*$");
        var l2 = Find(@"^\s*L2 trims\s*:\s*(.+?)\s*$");
        long? Number(string? value) => long.TryParse(value, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var number) ? number : null;

        ActiveArea? area = null;
        if (l5 is not null)
        {
            var offsets = Regex.Match(l5,
                @"top\s*=\s*(\d+)\s*,\s*bottom\s*=\s*(\d+)\s*,\s*left\s*=\s*(\d+)\s*,\s*right\s*=\s*(\d+)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (offsets.Success)
                area = new ActiveArea(
                    int.Parse(offsets.Groups[3].Value, CultureInfo.InvariantCulture),
                    int.Parse(offsets.Groups[1].Value, CultureInfo.InvariantCulture),
                    int.Parse(offsets.Groups[4].Value, CultureInfo.InvariantCulture),
                    int.Parse(offsets.Groups[2].Value, CultureInfo.InvariantCulture));
        }

        string? elType = null;
        if (profileLine is not null)
        {
            var typeMatch = Regex.Match(profileLine, @"\b(MEL|FEL)\b", RegexOptions.IgnoreCase);
            if (typeMatch.Success) elType = typeMatch.Value.ToUpperInvariant();
        }

        return (profileMatch.Success ? profileMatch.Groups["profile"].Value : null,
            profileLine,
            profileMatch.Success && profileMatch.Groups["compat"].Success ? profileMatch.Groups["compat"].Value : null,
            dm, Number(framesText), Number(shotsText), mastering, l1, l5, l6, l2, area, elType);
    }

}

public sealed record RpuAnalysis(
    string RpuPath,
    long FileSizeBytes,
    string? Profile,
    string? ProfileDescription,
    string? CompatibilityId,
    string? DmVersion,
    long? FrameCount,
    long? ShotCount,
    string? MasteringDisplay,
    string? L1ContentLightLevel,
    string? L5Offsets,
    string? L6Metadata,
    string? L2Trims,
    ActiveArea? ActiveArea,
    string? ElType,
    string SummaryText,
    string FirstFrameJson)
{
    public string? L9MasteringDcp { get; init; }
}

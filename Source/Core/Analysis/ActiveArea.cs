namespace DDVT.Toolset.Core.Analysis;

/// <summary>Crop/border values used by the legacy DDVT Active Area editors.</summary>
public sealed record ActiveArea(int Left, int Top, int Right, int Bottom)
{
    public static ActiveArea Zero { get; } = new(0, 0, 0, 0);

    public bool IsValid => Left >= 0 && Top >= 0 && Right >= 0 && Bottom >= 0;

    public bool Matches(ActiveArea? other) => other is not null &&
        Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;

    public string ToLegacyValueString() => $"{Left},{Top},{Right},{Bottom}";
}

/// <summary>Result model shared by the FFmpeg cropdetect analysis and its UI consumers.</summary>
public sealed record ActiveAreaDetection(
    ActiveArea Area,
    string RawLog,
    int ToolExitCode,
    bool HasMultipleAreas = false,
    bool AllSamplesDifferFromRpu = false);

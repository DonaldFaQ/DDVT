namespace DDVT.Toolset.Core.Analysis;

/// <summary>Stable identity for a media file. Metadata is combined with a sampled content hash.</summary>
public sealed record MediaFileIdentity(
    string FullPath,
    long Length,
    DateTime LastWriteTimeUtc,
    string SampleHash);

/// <summary>Analysis payloads are versioned so individual analyzers can invalidate stale results.</summary>
public sealed record AnalysisEntry(
    string Analyzer,
    int SchemaVersion,
    string Json,
    DateTime CreatedUtc);

public enum AnalysisCacheState
{
    Hit,
    Miss,
    Stale
}

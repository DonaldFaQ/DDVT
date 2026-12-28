using System.Text.Json;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Coordinates shared analysis results; modules request named analyzers instead of duplicating work.</summary>
public sealed class SharedAnalysisService
{
    private readonly AnalysisDatabase _database;
    private readonly MediaFileIdentityProvider _identityProvider;

    public SharedAnalysisService(AnalysisDatabase database, MediaFileIdentityProvider identityProvider)
    {
        _database = database;
        _identityProvider = identityProvider;
    }

    public async Task<(T Value, AnalysisCacheState State)> GetOrAnalyzeAsync<T>(
        string mediaPath, string analyzer, int schemaVersion,
        Func<CancellationToken, Task<T>> analyze,
        CancellationToken cancellationToken = default)
    {
        var identity = await _identityProvider.CreateAsync(mediaPath, cancellationToken);
        var cached = await _database.GetAsync(identity, analyzer, schemaVersion, cancellationToken);
        if (cached is not null)
        {
            var value = JsonSerializer.Deserialize<T>(cached.Json)
                ?? throw new InvalidDataException(Settings.LanguageCatalog.T("Cached analysis '{0}' is invalid.", analyzer));
            return (value, AnalysisCacheState.Hit);
        }

        var result = await analyze(cancellationToken);
        var entry = new AnalysisEntry(analyzer, schemaVersion,
            JsonSerializer.Serialize(result), DateTime.UtcNow);
        await _database.SaveAsync(identity, entry, cancellationToken);
        return (result, AnalysisCacheState.Miss);
    }
}

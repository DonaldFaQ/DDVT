using Microsoft.Data.Sqlite;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Persistent, local cache shared by all DDVT modules.</summary>
public sealed class AnalysisDatabase
{
    private readonly string _connectionString;

    public string DatabasePath { get; }

    public AnalysisDatabase(string? databasePath = null)
    {
        var baseDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DDVT Toolset");
        Directory.CreateDirectory(baseDirectory);
        DatabasePath = databasePath ?? Path.Combine(baseDirectory, "analysis.db");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(DatabasePath))!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA foreign_keys=ON;
            CREATE TABLE IF NOT EXISTS MediaFiles (
                Id INTEGER PRIMARY KEY,
                FullPath TEXT NOT NULL,
                Length INTEGER NOT NULL,
                LastWriteUtc TEXT NOT NULL,
                SampleHash TEXT NOT NULL,
                UpdatedUtc TEXT NOT NULL,
                UNIQUE(FullPath)
            );
            CREATE TABLE IF NOT EXISTS AnalysisResults (
                MediaFileId INTEGER NOT NULL,
                Analyzer TEXT NOT NULL,
                SchemaVersion INTEGER NOT NULL,
                PayloadJson TEXT NOT NULL,
                CreatedUtc TEXT NOT NULL,
                PRIMARY KEY(MediaFileId, Analyzer),
                FOREIGN KEY(MediaFileId) REFERENCES MediaFiles(Id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_AnalysisResults_Analyzer ON AnalysisResults(Analyzer);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<AnalysisEntry?> GetAsync(MediaFileIdentity identity, string analyzer,
        int schemaVersion, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ar.PayloadJson, ar.CreatedUtc
            FROM MediaFiles mf JOIN AnalysisResults ar ON ar.MediaFileId = mf.Id
            WHERE mf.FullPath=$path AND mf.Length=$length AND mf.LastWriteUtc=$lastWrite
              AND mf.SampleHash=$hash AND ar.Analyzer=$analyzer AND ar.SchemaVersion=$version;
            """;
        BindIdentity(command, identity);
        command.Parameters.AddWithValue("$analyzer", analyzer);
        command.Parameters.AddWithValue("$version", schemaVersion);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new AnalysisEntry(analyzer, schemaVersion, reader.GetString(0),
            DateTime.Parse(reader.GetString(1), null, System.Globalization.DateTimeStyles.RoundtripKind));
    }

    public async Task SaveAsync(MediaFileIdentity identity, AnalysisEntry entry,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // If a file at the same path has changed, invalidate every analyzer result for its old identity.
        await using (var previous = connection.CreateCommand())
        {
            previous.Transaction = (SqliteTransaction)transaction;
            previous.CommandText = "SELECT Length, LastWriteUtc, SampleHash FROM MediaFiles WHERE FullPath=$path;";
            previous.Parameters.AddWithValue("$path", identity.FullPath);
            await using var reader = await previous.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                var changed = reader.GetInt64(0) != identity.Length ||
                    !string.Equals(reader.GetString(1), identity.LastWriteTimeUtc.ToString("O"), StringComparison.Ordinal) ||
                    !string.Equals(reader.GetString(2), identity.SampleHash, StringComparison.Ordinal);
                await reader.DisposeAsync();
                if (changed)
                {
                    await using var invalidate = connection.CreateCommand();
                    invalidate.Transaction = (SqliteTransaction)transaction;
                    invalidate.CommandText = "DELETE FROM AnalysisResults WHERE MediaFileId=(SELECT Id FROM MediaFiles WHERE FullPath=$path);";
                    invalidate.Parameters.AddWithValue("$path", identity.FullPath);
                    await invalidate.ExecuteNonQueryAsync(cancellationToken);
                }
            }
        }

        await using (var media = connection.CreateCommand())
        {
            media.Transaction = (SqliteTransaction)transaction;
            media.CommandText = """
                INSERT INTO MediaFiles(FullPath,Length,LastWriteUtc,SampleHash,UpdatedUtc)
                VALUES($path,$length,$lastWrite,$hash,$now)
                ON CONFLICT(FullPath) DO UPDATE SET Length=excluded.Length,
                  LastWriteUtc=excluded.LastWriteUtc, SampleHash=excluded.SampleHash, UpdatedUtc=excluded.UpdatedUtc;
                """;
            BindIdentity(media, identity);
            media.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            await media.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var result = connection.CreateCommand())
        {
            result.Transaction = (SqliteTransaction)transaction;
            result.CommandText = """
                INSERT INTO AnalysisResults(MediaFileId,Analyzer,SchemaVersion,PayloadJson,CreatedUtc)
                SELECT Id,$analyzer,$version,$payload,$created FROM MediaFiles WHERE FullPath=$path
                ON CONFLICT(MediaFileId,Analyzer) DO UPDATE SET SchemaVersion=excluded.SchemaVersion,
                  PayloadJson=excluded.PayloadJson, CreatedUtc=excluded.CreatedUtc;
                """;
            BindIdentity(result, identity);
            result.Parameters.AddWithValue("$analyzer", entry.Analyzer);
            result.Parameters.AddWithValue("$version", entry.SchemaVersion);
            result.Parameters.AddWithValue("$payload", entry.Json);
            result.Parameters.AddWithValue("$created", entry.CreatedUtc.ToUniversalTime().ToString("O"));
            await result.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<int> DeleteFileAsync(string fullPath, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM MediaFiles WHERE FullPath=$path;";
        command.Parameters.AddWithValue("$path", Path.GetFullPath(fullPath));
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void BindIdentity(SqliteCommand command, MediaFileIdentity identity)
    {
        command.Parameters.AddWithValue("$path", identity.FullPath);
        command.Parameters.AddWithValue("$length", identity.Length);
        command.Parameters.AddWithValue("$lastWrite", identity.LastWriteTimeUtc.ToString("O"));
        command.Parameters.AddWithValue("$hash", identity.SampleHash);
    }
}

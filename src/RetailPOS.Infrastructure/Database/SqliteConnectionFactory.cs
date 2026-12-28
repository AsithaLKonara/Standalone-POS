using Microsoft.Data.Sqlite;

namespace RetailPOS.Infrastructure.Database;

public interface ISqliteConnectionFactory
{
    string DatabasePath { get; }
    Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default);
}

public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    private readonly string _connectionString;
    private readonly int _busyTimeoutSeconds;
    private int _walInitialized;

    public string DatabasePath { get; }

    public SqliteConnectionFactory(string databasePath, int busyTimeoutSeconds = 5)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
            throw new ArgumentException("Database path cannot be empty.", nameof(databasePath));

        DatabasePath = databasePath;
        _busyTimeoutSeconds = busyTimeoutSeconds;

        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        // Clear accidental ReadOnly attribute on DB or WAL/SHM sidecars (prevents SQLite Error 8)
        ClearReadOnlyAttributesIfPossible(databasePath);

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Default,
            ForeignKeys = true,
            DefaultTimeout = busyTimeoutSeconds,
            Pooling = true
        };
        _connectionString = builder.ToString();
    }

    public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var busyTimeoutMs = Math.Max(1, _busyTimeoutSeconds) * 1000;
            await using var cmd = connection.CreateCommand();
            if (Interlocked.Exchange(ref _walInitialized, 1) == 0)
            {
                cmd.CommandText = $"""
                    PRAGMA foreign_keys = ON;
                    PRAGMA journal_mode = WAL;
                    PRAGMA synchronous = NORMAL;
                    PRAGMA busy_timeout = {busyTimeoutMs};
                    """;
            }
            else
            {
                cmd.CommandText = $"""
                    PRAGMA foreign_keys = ON;
                    PRAGMA synchronous = NORMAL;
                    PRAGMA busy_timeout = {busyTimeoutMs};
                    """;
            }
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 8) // SQLITE_READONLY
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw new InvalidOperationException(
                $"Database '{DatabasePath}' is read-only (SQLite Error 8). " +
                "Ensure your Windows account has Modify/Write permission on C:\\ProgramData\\XONIT\\RetailPOS\\Database " +
                "(or re-run the POS as Administrator once to repair permissions).",
                ex);
        }

        return connection;
    }

    private static void ClearReadOnlyAttributesIfPossible(string dbPath)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try
            {
                var path = dbPath + suffix;
                if (!File.Exists(path)) continue;
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            }
            catch
            {
                // Ignore if OS denies attribute modification; OpenConnectionAsync reports a clear Error 8 hint.
            }
        }
    }
}

using Dapper;
using Microsoft.Data.Sqlite;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;
using Serilog;

namespace RetailPOS.Infrastructure.Backup;

/// <summary>
/// WAL-safe SQLite online backup & restore service using SqliteConnection.BackupDatabase.
/// Never relies on raw file copying while the database is running.
/// </summary>
public sealed class SqliteBackupService : IBackupRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ILogger? _logger;

    public SqliteBackupService(ISqliteConnectionFactory connectionFactory, ILogger? logger = null)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task<BackupRecord> CreateBackupAsync(string targetDirectory, string backupType = "manual", CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(targetDirectory);
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
        var baseName = $"retailpos_{backupType}_{timestamp}";
        var destinationPath = Path.Combine(targetDirectory, $"{baseName}.db");
        var collisionIndex = 1;
        while (File.Exists(destinationPath))
        {
            destinationPath = Path.Combine(targetDirectory, $"{baseName}_{collisionIndex:D3}.db");
            collisionIndex++;
        }

        await using var source = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var destConnStr = new SqliteConnectionStringBuilder { DataSource = destinationPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
        await using (var destination = new SqliteConnection(destConnStr))
        {
            await destination.OpenAsync(cancellationToken).ConfigureAwait(false);
            source.BackupDatabase(destination);
        }

        var integrity = await VerifyIntegrityAsync(destinationPath, cancellationToken).ConfigureAwait(false);
        var sizeBytes = new FileInfo(destinationPath).Length;

        var record = new BackupRecord
        {
            BackupType = backupType,
            FilePath = destinationPath,
            SizeBytes = sizeBytes,
            IntegrityStatus = integrity,
            CreatedAtUtc = DateTime.UtcNow
        };
        record.BackupId = await RecordBackupAsync(record, cancellationToken).ConfigureAwait(false);
        return record;
    }

    public async Task<string> VerifyIntegrityAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        var connStr = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
        await using var conn = new SqliteConnection(connStr);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        var result = await conn.ExecuteScalarAsync<string>("PRAGMA integrity_check;").ConfigureAwait(false);
        return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase) ? "ok" : (result ?? "unknown");
    }

    public async Task RestoreBackupAsync(string backupFilePath, string? safetyBackupDirectory = null, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(backupFilePath))
            throw new FileNotFoundException("Backup file not found.", backupFilePath);

        // 1. Verify backup integrity and create pre-restore safety snapshot BEFORE touching pools or live DB.
        var integrity = await VerifyIntegrityAsync(backupFilePath, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Backup integrity check failed: {integrity}");

        if (!string.IsNullOrWhiteSpace(safetyBackupDirectory))
        {
            try
            {
                await CreateBackupAsync(safetyBackupDirectory, "pre-restore", cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Best-effort safety copy when live DB is corrupted and user is actively recovering.
                _logger?.Warning(ex, "Pre-restore safety backup failed in {SafetyBackupDirectory}.", safetyBackupDirectory);
            }
        }

        // 2. Clear all pooled connections so no open handles hold locks or stale WAL state.
        SqliteConnection.ClearAllPools();

        var liveDbPath = _connectionFactory.DatabasePath;
        var liveDir = Path.GetDirectoryName(liveDbPath);
        if (!string.IsNullOrWhiteSpace(liveDir))
            Directory.CreateDirectory(liveDir);

        var destConnStr = new SqliteConnectionStringBuilder
        {
            DataSource = liveDbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();

        // 3. Checkpoint & close/flush WAL on the live DB before overwrite, and remove any lingering -wal/-shm sidecars.
        if (File.Exists(liveDbPath))
        {
            try
            {
                await using var checkpointConn = new SqliteConnection(destConnStr);
                await checkpointConn.OpenAsync(cancellationToken).ConfigureAwait(false);
                await using var cmd = checkpointConn.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Best-effort checkpoint when recovering a corrupted live database.
                _logger?.Warning(ex, "Pre-restore WAL checkpoint failed for {LiveDbPath}.", liveDbPath);
            }

            foreach (var suffix in new[] { "-wal", "-shm" })
            {
                var sidecarPath = liveDbPath + suffix;
                try
                {
                    if (File.Exists(sidecarPath))
                        File.Delete(sidecarPath);
                }
                catch (Exception ex)
                {
                    // Ignore if sidecar is already gone or temporarily locked externally.
                    _logger?.Warning(ex, "Failed to delete SQLite sidecar file {SidecarPath} during restore.", sidecarPath);
                }
            }
        }

        // 4. Open both source backup and destination live DB with Pooling=False, run BackupDatabase, dispose both, and clear pools again.
        var sourceConnStr = new SqliteConnectionStringBuilder
        {
            DataSource = backupFilePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();

        await using (var backupConn = new SqliteConnection(sourceConnStr))
        await using (var liveConn = new SqliteConnection(destConnStr))
        {
            await backupConn.OpenAsync(cancellationToken).ConfigureAwait(false);
            await liveConn.OpenAsync(cancellationToken).ConfigureAwait(false);
            backupConn.BackupDatabase(liveConn);
        }

        SqliteConnection.ClearAllPools();
    }

    public int PruneOldBackups(string directory, string backupType, int retainCount)
    {
        if (retainCount <= 0 || !Directory.Exists(directory))
            return 0;

        var pattern = $"retailpos_{backupType}_*.db";
        var files = new DirectoryInfo(directory)
            .GetFiles(pattern)
            .OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Skip(retainCount)
            .ToList();

        var deleted = 0;
        foreach (var file in files)
        {
            try
            {
                file.Delete();
                deleted++;
            }
            catch (Exception ex)
            {
                // Ignore files temporarily locked externally (e.g. antivirus/backup agent).
                _logger?.Warning(ex, "Failed to prune old backup file {BackupFilePath}.", file.FullName);
            }
        }
        return deleted;
    }

    public bool HasBackupForDate(string directory, string backupType, DateTime utcDate)
    {
        if (!Directory.Exists(directory))
            return false;
        var prefix = $"retailpos_{backupType}_{utcDate:yyyyMMdd}_";
        return Directory.EnumerateFiles(directory, $"{prefix}*.db").Any();
    }

    public async Task<long> RecordBackupAsync(BackupRecord record, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO BackupHistory (BackupType, FilePath, SizeBytes, IntegrityStatus, CreatedAtUtc)
            VALUES (@BackupType, @FilePath, @SizeBytes, @IntegrityStatus, @CreatedAtUtc);
            SELECT last_insert_rowid();
            """,
            new
            {
                record.BackupType,
                record.FilePath,
                record.SizeBytes,
                record.IntegrityStatus,
                CreatedAtUtc = (record.CreatedAtUtc == default ? DateTime.UtcNow : record.CreatedAtUtc).ToUniversalTime().ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BackupRecord>> GetHistoryAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            "SELECT * FROM BackupHistory ORDER BY BackupId DESC LIMIT @Limit;",
            new { Limit = limit }).ConfigureAwait(false);
        return rows.Select(r => new BackupRecord
        {
            BackupId = (long)r.BackupId,
            BackupType = (string)r.BackupType,
            FilePath = (string)r.FilePath,
            SizeBytes = (long)r.SizeBytes,
            IntegrityStatus = (string)r.IntegrityStatus,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind)
        }).ToList();
    }
}

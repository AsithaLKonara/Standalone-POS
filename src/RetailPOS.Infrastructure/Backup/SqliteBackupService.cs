using Dapper;
using Microsoft.Data.Sqlite;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Backup;

/// <summary>
/// WAL-safe SQLite online backup & restore service using SqliteConnection.BackupDatabase.
/// Never relies on raw file copying while the database is running.
/// </summary>
public sealed class SqliteBackupService : IBackupRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public SqliteBackupService(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<BackupRecord> CreateBackupAsync(string targetDirectory, string backupType = "manual", CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(targetDirectory);
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        var destinationPath = Path.Combine(targetDirectory, $"retailpos_{backupType}_{timestamp}.db");

        await using var source = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var destConnStr = new SqliteConnectionStringBuilder { DataSource = destinationPath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();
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
        var connStr = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly }.ToString();
        await using var conn = new SqliteConnection(connStr);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        var result = await conn.ExecuteScalarAsync<string>("PRAGMA integrity_check;").ConfigureAwait(false);
        return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase) ? "ok" : (result ?? "unknown");
    }

    public async Task RestoreBackupAsync(string backupFilePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(backupFilePath))
            throw new FileNotFoundException("Backup file not found.", backupFilePath);

        var integrity = await VerifyIntegrityAsync(backupFilePath, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Backup integrity check failed: {integrity}");

        var sourceConnStr = new SqliteConnectionStringBuilder { DataSource = backupFilePath, Mode = SqliteOpenMode.ReadOnly }.ToString();
        await using var source = new SqliteConnection(sourceConnStr);
        await source.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var target = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        source.BackupDatabase(target);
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

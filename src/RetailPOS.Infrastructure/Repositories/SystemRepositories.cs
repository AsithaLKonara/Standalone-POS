using Dapper;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed class SettingsRepository : ISettingsRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public SettingsRepository(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<string?> GetValueAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<string?>(
            "SELECT Value FROM AppSettings WHERE Key = @Key;",
            new { Key = key }).ConfigureAwait(false);
    }

    public async Task SetValueAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            """
            INSERT INTO AppSettings (Key, Value, UpdatedAtUtc)
            VALUES (@Key, @Value, @UpdatedAtUtc)
            ON CONFLICT(Key) DO UPDATE SET
                Value = excluded.Value,
                UpdatedAtUtc = excluded.UpdatedAtUtc;
            """,
            new
            {
                Key = key,
                Value = value,
                UpdatedAtUtc = DateTime.UtcNow.ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<(string Key, string Value)>("SELECT Key, Value FROM AppSettings;").ConfigureAwait(false);
        return rows.ToDictionary(r => r.Key, r => r.Value, StringComparer.OrdinalIgnoreCase);
    }
}

public sealed class AuditLogRepository : IAuditLogRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public AuditLogRepository(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<long> AddAsync(AuditLog log, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO AuditLogs (UserId, Action, EntityType, EntityId, Details, CreatedAtUtc)
            VALUES (@UserId, @Action, @EntityType, @EntityId, @Details, @CreatedAtUtc);
            SELECT last_insert_rowid();
            """,
            new
            {
                log.UserId,
                log.Action,
                log.EntityType,
                log.EntityId,
                log.Details,
                CreatedAtUtc = log.CreatedAtUtc.ToUniversalTime().ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AuditLog>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<AuditLogRow>(
            "SELECT * FROM AuditLogs ORDER BY AuditLogId DESC LIMIT @Limit;",
            new { Limit = limit }).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    private sealed class AuditLogRow
    {
        public long AuditLogId { get; set; }
        public long? UserId { get; set; }
        public string Action { get; set; } = string.Empty;
        public string? EntityType { get; set; }
        public string? EntityId { get; set; }
        public string? Details { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;

        public AuditLog ToEntity() => new()
        {
            AuditLogId = AuditLogId,
            UserId = UserId,
            Action = Action,
            EntityType = EntityType,
            EntityId = EntityId,
            Details = Details,
            CreatedAtUtc = DateTime.Parse(CreatedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind)
        };
    }
}

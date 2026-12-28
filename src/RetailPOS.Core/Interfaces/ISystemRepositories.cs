using RetailPOS.Core.Entities;

namespace RetailPOS.Core.Interfaces;

public interface IUserRepository
{
    Task<int> CountUsersAsync(CancellationToken cancellationToken = default);
    Task<User?> GetByIdAsync(long userId, CancellationToken cancellationToken = default);
    Task<User?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<User>> GetAllAsync(bool includeInactive = true, CancellationToken cancellationToken = default);
    Task<long> CreateAsync(User user, CancellationToken cancellationToken = default);
    Task UpdateEmployeeAsync(User user, CancellationToken cancellationToken = default);
    Task SetActiveAsync(long userId, bool isActive, CancellationToken cancellationToken = default);
    Task UpdatePasswordAsync(long userId, string passwordHash, string passwordSalt, int iterations, CancellationToken cancellationToken = default);
    Task UpdateLoginTrackingAsync(long userId, int failedAttempts, DateTime? lockedUntilUtc, DateTime? lastLoginAtUtc, CancellationToken cancellationToken = default);
}

public interface ISettingsRepository
{
    Task<string?> GetValueAsync(string key, CancellationToken cancellationToken = default);
    Task SetValueAsync(string key, string value, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken cancellationToken = default);
}

public interface IAuditLogRepository
{
    Task<long> AddAsync(AuditLog log, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AuditLog>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default);
}

public interface IBackupRepository
{
    Task<long> RecordBackupAsync(BackupRecord record, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BackupRecord>> GetHistoryAsync(int limit = 50, CancellationToken cancellationToken = default);
}

public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string stored);
}

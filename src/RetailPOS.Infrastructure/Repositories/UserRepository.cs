using Dapper;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed class UserRepository : IUserRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public UserRepository(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<int> CountUsersAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Users;").ConfigureAwait(false);
    }

    public async Task<User?> GetByIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<UserRow>(
            """
            SELECT u.*, r.Name AS RoleName
            FROM Users u
            LEFT JOIN Roles r ON r.RoleId = u.RoleId
            WHERE u.UserId = @UserId;
            """,
            new { UserId = userId }).ConfigureAwait(false);
        return row?.ToEntity();
    }

    public async Task<User?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<UserRow>(
            """
            SELECT u.*, r.Name AS RoleName
            FROM Users u
            LEFT JOIN Roles r ON r.RoleId = u.RoleId
            WHERE u.Username = @Username COLLATE NOCASE;
            """,
            new { Username = username }).ConfigureAwait(false);
        return row?.ToEntity();
    }

    public async Task<IReadOnlyList<User>> GetAllAsync(bool includeInactive = true, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var filter = includeInactive ? string.Empty : "WHERE u.IsActive = 1";
        var rows = await conn.QueryAsync<UserRow>(
            $"""
            SELECT u.*, r.Name AS RoleName
            FROM Users u
            LEFT JOIN Roles r ON r.RoleId = u.RoleId
            {filter}
            ORDER BY u.UserId;
            """).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<long> CreateAsync(User user, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var roleId = user.RoleId;
        if (!roleId.HasValue)
        {
            var userCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Users;").ConfigureAwait(false);
            if (userCount == 0)
            {
                roleId = await conn.ExecuteScalarAsync<long?>(
                    "SELECT RoleId FROM Roles WHERE Name = 'Owner' LIMIT 1;").ConfigureAwait(false);
                user.RoleId = roleId;
            }
        }

        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO Users (
                Username, DisplayName, PasswordHash, PasswordSalt, HashIterations,
                RecoveryCodeHash, RecoveryCodeSalt, FailedLoginAttempts, LockedUntilUtc,
                IsActive, CreatedAtUtc, UpdatedAtUtc, LastLoginAtUtc,
                RoleId, EmployeeCode, Phone, Email, MaxDiscountPercent
            ) VALUES (
                @Username, @DisplayName, @PasswordHash, @PasswordSalt, @HashIterations,
                @RecoveryCodeHash, @RecoveryCodeSalt, @FailedLoginAttempts, @LockedUntilUtc,
                @IsActive, @CreatedAtUtc, @UpdatedAtUtc, @LastLoginAtUtc,
                @RoleId, @EmployeeCode, @Phone, @Email, @MaxDiscountPercent
            );
            SELECT last_insert_rowid();
            """,
            new
            {
                user.Username,
                user.DisplayName,
                user.PasswordHash,
                user.PasswordSalt,
                user.HashIterations,
                user.RecoveryCodeHash,
                user.RecoveryCodeSalt,
                user.FailedLoginAttempts,
                LockedUntilUtc = user.LockedUntilUtc?.ToUniversalTime().ToString("O"),
                IsActive = user.IsActive ? 1 : 0,
                CreatedAtUtc = user.CreatedAtUtc.ToUniversalTime().ToString("O"),
                UpdatedAtUtc = user.UpdatedAtUtc.ToUniversalTime().ToString("O"),
                LastLoginAtUtc = user.LastLoginAtUtc?.ToUniversalTime().ToString("O"),
                RoleId = roleId,
                user.EmployeeCode,
                user.Phone,
                user.Email,
                MaxDiscountPercent = user.MaxDiscountPercent.ToString(System.Globalization.CultureInfo.InvariantCulture)
            }).ConfigureAwait(false);
    }

    public async Task UpdateEmployeeAsync(User user, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            """
            UPDATE Users
            SET DisplayName = @DisplayName,
                RoleId = @RoleId,
                EmployeeCode = @EmployeeCode,
                Phone = @Phone,
                Email = @Email,
                MaxDiscountPercent = @MaxDiscountPercent,
                IsActive = @IsActive,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE UserId = @UserId;
            """,
            new
            {
                user.UserId,
                user.DisplayName,
                user.RoleId,
                user.EmployeeCode,
                user.Phone,
                user.Email,
                MaxDiscountPercent = user.MaxDiscountPercent.ToString(System.Globalization.CultureInfo.InvariantCulture),
                IsActive = user.IsActive ? 1 : 0,
                UpdatedAtUtc = DateTime.UtcNow.ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task SetActiveAsync(long userId, bool isActive, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            "UPDATE Users SET IsActive = @IsActive, UpdatedAtUtc = @Now WHERE UserId = @UserId;",
            new { UserId = userId, IsActive = isActive ? 1 : 0, Now = DateTime.UtcNow.ToString("O") }).ConfigureAwait(false);
    }

    public async Task UpdatePasswordAsync(long userId, string passwordHash, string passwordSalt, int iterations, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            """
            UPDATE Users
            SET PasswordHash = @PasswordHash,
                PasswordSalt = @PasswordSalt,
                HashIterations = @Iterations,
                FailedLoginAttempts = 0,
                LockedUntilUtc = NULL,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE UserId = @UserId;
            """,
            new
            {
                UserId = userId,
                PasswordHash = passwordHash,
                PasswordSalt = passwordSalt,
                Iterations = iterations,
                UpdatedAtUtc = DateTime.UtcNow.ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task UpdateLoginTrackingAsync(long userId, int failedAttempts, DateTime? lockedUntilUtc, DateTime? lastLoginAtUtc, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            """
            UPDATE Users
            SET FailedLoginAttempts = @FailedAttempts,
                LockedUntilUtc = @LockedUntilUtc,
                LastLoginAtUtc = COALESCE(@LastLoginAtUtc, LastLoginAtUtc),
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE UserId = @UserId;
            """,
            new
            {
                UserId = userId,
                FailedAttempts = failedAttempts,
                LockedUntilUtc = lockedUntilUtc?.ToUniversalTime().ToString("O"),
                LastLoginAtUtc = lastLoginAtUtc?.ToUniversalTime().ToString("O"),
                UpdatedAtUtc = DateTime.UtcNow.ToString("O")
            }).ConfigureAwait(false);
    }

    private sealed class UserRow
    {
        public long UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string PasswordHash { get; set; } = string.Empty;
        public string PasswordSalt { get; set; } = string.Empty;
        public int HashIterations { get; set; }
        public string? RecoveryCodeHash { get; set; }
        public string? RecoveryCodeSalt { get; set; }
        public int FailedLoginAttempts { get; set; }
        public string? LockedUntilUtc { get; set; }
        public long IsActive { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;
        public string UpdatedAtUtc { get; set; } = string.Empty;
        public string? LastLoginAtUtc { get; set; }
        public long? RoleId { get; set; }
        public string? RoleName { get; set; }
        public string? EmployeeCode { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? MaxDiscountPercent { get; set; }

        public User ToEntity() => new()
        {
            UserId = UserId,
            Username = Username,
            DisplayName = DisplayName,
            PasswordHash = PasswordHash,
            PasswordSalt = PasswordSalt,
            HashIterations = HashIterations,
            RecoveryCodeHash = RecoveryCodeHash,
            RecoveryCodeSalt = RecoveryCodeSalt,
            FailedLoginAttempts = FailedLoginAttempts,
            LockedUntilUtc = string.IsNullOrEmpty(LockedUntilUtc) ? null : DateTime.Parse(LockedUntilUtc, null, System.Globalization.DateTimeStyles.RoundtripKind),
            IsActive = IsActive != 0,
            CreatedAtUtc = DateTime.Parse(CreatedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind),
            UpdatedAtUtc = DateTime.Parse(UpdatedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind),
            LastLoginAtUtc = string.IsNullOrEmpty(LastLoginAtUtc) ? null : DateTime.Parse(LastLoginAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind),
            RoleId = RoleId,
            RoleName = RoleName,
            EmployeeCode = EmployeeCode,
            Phone = Phone,
            Email = Email,
            MaxDiscountPercent = decimal.TryParse(MaxDiscountPercent, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var md) ? md : 100m
        };
    }
}

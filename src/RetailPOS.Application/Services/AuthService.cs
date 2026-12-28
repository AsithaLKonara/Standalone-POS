using RetailPOS.Core.Entities;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Application.Services;

public sealed record AdminSetupResult(long UserId, string Username, string RecoveryCode);

public sealed class AuthService
{
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    private readonly IUserRepository _users;
    private readonly IPasswordHasher _hasher;
    private readonly IAuditLogRepository? _auditLogs;
    private readonly Func<DateTime> _utcNow;
    private readonly IRolePermissionRepository? _roles;

    public AuthService(
        IUserRepository users,
        IPasswordHasher hasher,
        IAuditLogRepository? auditLogs = null,
        Func<DateTime>? utcNow = null,
        IRolePermissionRepository? roles = null)
    {
        _users = users;
        _hasher = hasher;
        _auditLogs = auditLogs;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _roles = roles;
    }

    public async Task<bool> RequiresInitialSetupAsync(CancellationToken cancellationToken = default) =>
        await _users.CountUsersAsync(cancellationToken).ConfigureAwait(false) == 0;

    public async Task<AdminSetupResult> CreateInitialAdminAsync(
        string username,
        string displayName,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (await _users.CountUsersAsync(cancellationToken).ConfigureAwait(false) > 0)
            throw new DomainException("Administrator account is already configured.");

        ValidateUsername(username);
        ValidatePassword(password);

        var pwHash = _hasher.HashSecret(password);
        var recoveryCode = _hasher.GenerateRecoveryCode();
        var recoveryHash = _hasher.HashSecret(NormalizeRecoveryCode(recoveryCode));
        var now = _utcNow();

        long? ownerRoleId = null;
        if (_roles is not null)
        {
            var allRoles = await _roles.GetRolesAsync(cancellationToken).ConfigureAwait(false);
            ownerRoleId = allRoles.FirstOrDefault(r => string.Equals(r.Name, "Owner", StringComparison.OrdinalIgnoreCase))?.RoleId;
        }

        var user = new User
        {
            Username = username.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? username.Trim() : displayName.Trim(),
            PasswordHash = pwHash.HashBase64,
            PasswordSalt = pwHash.SaltBase64,
            HashIterations = pwHash.Iterations,
            RecoveryCodeHash = recoveryHash.HashBase64,
            RecoveryCodeSalt = recoveryHash.SaltBase64,
            RoleId = ownerRoleId,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var userId = await _users.CreateAsync(user, cancellationToken).ConfigureAwait(false);
        await LogAsync(userId, "admin.created", "User", userId.ToString(), $"Admin '{user.Username}' created.", cancellationToken).ConfigureAwait(false);
        return new AdminSetupResult(userId, user.Username, recoveryCode);
    }

    public async Task<User> LoginAsync(string username, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            throw new AuthenticationException("Username and password are required.");

        var user = await _users.GetByUsernameAsync(username.Trim(), cancellationToken).ConfigureAwait(false);
        if (user is null)
            throw new AuthenticationException("Invalid username or password.");
        if (!user.IsActive)
            throw new AuthenticationException("This user account is deactivated. Ask an administrator to activate it.");

        var now = _utcNow();
        if (user.LockedUntilUtc.HasValue && user.LockedUntilUtc.Value > now)
        {
            var remaining = (int)Math.Ceiling((user.LockedUntilUtc.Value - now).TotalMinutes);
            throw new AuthenticationException($"Account is temporarily locked. Try again in {remaining} minute(s).");
        }

        if (!_hasher.VerifySecret(password, user.PasswordHash, user.PasswordSalt, user.HashIterations))
        {
            var attempts = user.FailedLoginAttempts + 1;
            DateTime? lockUntil = attempts >= MaxFailedAttempts ? now.Add(LockoutDuration) : null;
            await _users.UpdateLoginTrackingAsync(user.UserId, attempts, lockUntil, null, cancellationToken).ConfigureAwait(false);
            await LogAsync(user.UserId, "auth.login_failed", "User", user.UserId.ToString(), $"Failed attempt {attempts}.", cancellationToken).ConfigureAwait(false);

            if (lockUntil.HasValue)
                throw new AuthenticationException($"Too many failed attempts. Account locked for {(int)LockoutDuration.TotalMinutes} minutes.");

            throw new AuthenticationException("Invalid username or password.");
        }

        await _users.UpdateLoginTrackingAsync(user.UserId, 0, null, now, cancellationToken).ConfigureAwait(false);
        user.FailedLoginAttempts = 0;
        user.LockedUntilUtc = null;
        user.LastLoginAtUtc = now;
        await LogAsync(user.UserId, "auth.login_success", "User", user.UserId.ToString(), null, cancellationToken).ConfigureAwait(false);
        return user;
    }

    public async Task ChangePasswordAsync(long userId, string currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        var user = await _users.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false)
            ?? throw new EntityNotFoundException("User", userId);

        if (!_hasher.VerifySecret(currentPassword, user.PasswordHash, user.PasswordSalt, user.HashIterations))
            throw new AuthenticationException("Current password is incorrect.");

        ValidatePassword(newPassword);
        var hash = _hasher.HashSecret(newPassword);
        await _users.UpdatePasswordAsync(user.UserId, hash.HashBase64, hash.SaltBase64, hash.Iterations, cancellationToken).ConfigureAwait(false);
        await LogAsync(user.UserId, "auth.password_changed", "User", user.UserId.ToString(), null, cancellationToken).ConfigureAwait(false);
    }

    public async Task ResetPasswordWithRecoveryCodeAsync(string username, string recoveryCode, string newPassword, CancellationToken cancellationToken = default)
    {
        var user = await _users.GetByUsernameAsync(username.Trim(), cancellationToken).ConfigureAwait(false)
            ?? throw new AuthenticationException("Invalid username or recovery code.");

        if (string.IsNullOrEmpty(user.RecoveryCodeHash) || string.IsNullOrEmpty(user.RecoveryCodeSalt))
            throw new AuthenticationException("Recovery code is not configured for this account.");

        if (!_hasher.VerifySecret(NormalizeRecoveryCode(recoveryCode), user.RecoveryCodeHash, user.RecoveryCodeSalt, user.HashIterations))
        {
            await LogAsync(user.UserId, "auth.recovery_failed", "User", user.UserId.ToString(), null, cancellationToken).ConfigureAwait(false);
            throw new AuthenticationException("Invalid username or recovery code.");
        }

        ValidatePassword(newPassword);
        var hash = _hasher.HashSecret(newPassword);
        await _users.UpdatePasswordAsync(user.UserId, hash.HashBase64, hash.SaltBase64, hash.Iterations, cancellationToken).ConfigureAwait(false);
        await LogAsync(user.UserId, "auth.password_recovered", "User", user.UserId.ToString(), null, cancellationToken).ConfigureAwait(false);
    }

    private static void ValidateUsername(string username)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Trim().Length < 3)
            throw new ValidationException("Username must be at least 3 characters long.");
    }

    private static void ValidatePassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
            throw new ValidationException("Password must be at least 6 characters long.");
    }

    private static string NormalizeRecoveryCode(string code) =>
        code.Replace("-", string.Empty, StringComparison.Ordinal).Trim().ToUpperInvariant();

    private Task LogAsync(long? userId, string action, string entityType, string entityId, string? details, CancellationToken ct)
    {
        if (_auditLogs is null) return Task.CompletedTask;
        return _auditLogs.AddAsync(new AuditLog
        {
            UserId = userId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details,
            CreatedAtUtc = _utcNow()
        }, ct);
    }
}

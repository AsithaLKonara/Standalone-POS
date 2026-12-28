using RetailPOS.Application.Authorization;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Application.Services;

public sealed class EmployeeService
{
    private readonly IUserRepository _users;
    private readonly IRolePermissionRepository _roles;
    private readonly IPasswordHasher _hasher;
    private readonly IAuditLogRepository? _audit;
    private readonly PermissionService _permissions;

    public EmployeeService(
        IUserRepository users,
        IRolePermissionRepository roles,
        IPasswordHasher hasher,
        IAuditLogRepository? audit = null,
        PermissionService? permissions = null)
    {
        _users = users;
        _roles = roles;
        _hasher = hasher;
        _audit = audit;
        _permissions = permissions ?? new PermissionService(roles);
    }

    public Task<IReadOnlyList<User>> GetEmployeesAsync(bool includeInactive = true, CancellationToken ct = default) =>
        _users.GetAllAsync(includeInactive, ct);

    public Task<IReadOnlyList<Role>> GetRolesAsync(CancellationToken ct = default) =>
        _roles.GetRolesAsync(ct);

    public Task<IReadOnlyList<Permission>> GetPermissionsAsync(CancellationToken ct = default) =>
        _roles.GetPermissionsAsync(ct);

    public Task<IReadOnlyList<string>> GetRolePermissionsAsync(long roleId, CancellationToken ct = default) =>
        _roles.GetPermissionKeysForRoleAsync(roleId, ct);

    public async Task SaveRolePermissionsAsync(long roleId, IEnumerable<string> permissionKeys, long actorUserId, CancellationToken ct = default)
    {
        await _permissions.EnsurePermissionAsync(actorUserId, PermissionKeys.UsersManage, ct).ConfigureAwait(false);
        await _roles.SetRolePermissionsAsync(roleId, permissionKeys, ct).ConfigureAwait(false);
        await LogAsync(actorUserId, "role.permissions_updated", "Role", roleId.ToString(), "Updated role permissions.", ct).ConfigureAwait(false);
    }

    public async Task<long> CreateEmployeeAsync(
        string username,
        string displayName,
        string password,
        long roleId,
        string? employeeCode,
        string? phone,
        string? email,
        decimal maxDiscountPercent,
        long actorUserId,
        CancellationToken ct = default)
    {
        await _permissions.EnsurePermissionAsync(actorUserId, PermissionKeys.UsersManage, ct).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(username) || username.Trim().Length < 3)
            throw new ValidationException("Username must be at least 3 characters.");
        if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
            throw new ValidationException("Password must be at least 6 characters.");
        if (maxDiscountPercent < 0m || maxDiscountPercent > 100m)
            throw new ValidationException("Max discount percent must be between 0 and 100.");

        var cleanUser = username.Trim();
        if (await _users.GetByUsernameAsync(cleanUser, ct).ConfigureAwait(false) is not null)
            throw new DuplicateKeyException($"Username '{cleanUser}' is already taken.");

        var hash = _hasher.HashSecret(password);
        var now = DateTime.UtcNow;
        var user = new User
        {
            Username = cleanUser,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? cleanUser : displayName.Trim(),
            PasswordHash = hash.HashBase64,
            PasswordSalt = hash.SaltBase64,
            HashIterations = hash.Iterations,
            RoleId = roleId,
            EmployeeCode = string.IsNullOrWhiteSpace(employeeCode) ? null : employeeCode.Trim(),
            Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(),
            Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
            MaxDiscountPercent = maxDiscountPercent,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var userId = await _users.CreateAsync(user, ct).ConfigureAwait(false);
        await LogAsync(actorUserId, "employee.created", "User", userId.ToString(), $"Created employee '{cleanUser}'.", ct).ConfigureAwait(false);
        return userId;
    }

    public async Task UpdateEmployeeAsync(User employee, long actorUserId, CancellationToken ct = default)
    {
        await _permissions.EnsurePermissionAsync(actorUserId, PermissionKeys.UsersManage, ct).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(employee.DisplayName))
            throw new ValidationException("Display name is required.");
        if (employee.MaxDiscountPercent < 0m || employee.MaxDiscountPercent > 100m)
            throw new ValidationException("Max discount percent must be between 0 and 100.");

        await _users.UpdateEmployeeAsync(employee, ct).ConfigureAwait(false);
        await LogAsync(actorUserId, "employee.updated", "User", employee.UserId.ToString(), $"Updated '{employee.Username}'.", ct).ConfigureAwait(false);
    }

    public async Task SetEmployeeActiveAsync(long targetUserId, bool isActive, long actorUserId, CancellationToken ct = default)
    {
        await _permissions.EnsurePermissionAsync(actorUserId, PermissionKeys.UsersManage, ct).ConfigureAwait(false);

        if (!isActive)
        {
            var all = await _users.GetAllAsync(includeInactive: false, ct).ConfigureAwait(false);
            if (all.Count <= 1 && all.Any(u => u.UserId == targetUserId))
                throw new DomainException("Cannot deactivate the last active user account.");
        }

        await _users.SetActiveAsync(targetUserId, isActive, ct).ConfigureAwait(false);
        await LogAsync(actorUserId, isActive ? "employee.activated" : "employee.deactivated", "User", targetUserId.ToString(), null, ct).ConfigureAwait(false);
    }

    public async Task ResetPasswordByAdminAsync(long targetUserId, string newPassword, long actorUserId, CancellationToken ct = default)
    {
        await _permissions.EnsurePermissionAsync(actorUserId, PermissionKeys.UsersManage, ct).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
            throw new ValidationException("New password must be at least 6 characters.");

        var hash = _hasher.HashSecret(newPassword);
        await _users.UpdatePasswordAsync(targetUserId, hash.HashBase64, hash.SaltBase64, hash.Iterations, ct).ConfigureAwait(false);
        await LogAsync(actorUserId, "employee.password_reset", "User", targetUserId.ToString(), "Password reset by administrator.", ct).ConfigureAwait(false);
    }

    private Task LogAsync(long actorUserId, string action, string entityType, string entityId, string? details, CancellationToken ct)
    {
        if (_audit is null) return Task.CompletedTask;
        return _audit.AddAsync(new AuditLog
        {
            UserId = actorUserId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details,
            CreatedAtUtc = DateTime.UtcNow
        }, ct);
    }
}

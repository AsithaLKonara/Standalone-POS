using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Application.Authorization;

public sealed class PermissionService
{
    private readonly IRolePermissionRepository _repo;

    public PermissionService(IRolePermissionRepository repo) => _repo = repo;

    public async Task<IReadOnlySet<string>> GetPermissionsForUserAsync(long userId, CancellationToken ct = default)
    {
        var keys = await _repo.GetPermissionKeysForUserAsync(userId, ct).ConfigureAwait(false);
        return new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<bool> HasPermissionAsync(long userId, string permissionKey, CancellationToken ct = default)
    {
        var keys = await _repo.GetPermissionKeysForUserAsync(userId, ct).ConfigureAwait(false);
        return keys.Contains(permissionKey, StringComparer.OrdinalIgnoreCase);
    }

    public async Task EnsurePermissionAsync(long userId, string permissionKey, CancellationToken ct = default)
    {
        if (!await HasPermissionAsync(userId, permissionKey, ct).ConfigureAwait(false))
            throw new AuthenticationException($"Permission denied: '{permissionKey}' is required.");
    }
}

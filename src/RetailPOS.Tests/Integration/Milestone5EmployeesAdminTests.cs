using RetailPOS.Application.Authorization;
using RetailPOS.Application.Services;
using RetailPOS.Core.Exceptions;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Milestone5EmployeesAdminTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Milestone5EmployeesAdminTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_m5_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task EmployeeManagement_RbacUpdates_PasswordReset_AndAuditLogs_WorkEndToEnd()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var userRepo = new UserRepository(_factory);
        var rpRepo = new RolePermissionRepository(_factory);
        var auditRepo = new AuditLogRepository(_factory);
        var hasher = new Pbkdf2PasswordHasher(10_000);

        var auth = new AuthService(userRepo, hasher, auditRepo);
        var empSvc = new EmployeeService(userRepo, rpRepo, hasher, auditRepo);
        var permSvc = new PermissionService(rpRepo);

        var owner = await auth.CreateInitialAdminAsync("owner", "Store Owner", "Owner123!");
        var roles = await empSvc.GetRolesAsync();
        var ownerRole = roles.First(r => r.Name == "Owner");
        var cashierRole = roles.First(r => r.Name == "Cashier");
        await rpRepo.AssignUserRoleAsync(owner.UserId, ownerRole.RoleId);

        // Create Cashier employee
        var cashierId = await empSvc.CreateEmployeeAsync(
            "cashier1", "Main Cashier", "Cash123!", cashierRole.RoleId,
            "EMP-01", "0770001111", null, 15m, owner.UserId);

        // Duplicate username rejected
        await Assert.ThrowsAsync<DuplicateKeyException>(() =>
            empSvc.CreateEmployeeAsync("CASHIER1", "Dup", "Cash123!", cashierRole.RoleId, null, null, null, 10m, owner.UserId));

        // Cashier starts WITHOUT pos.void_sale
        Assert.False(await permSvc.HasPermissionAsync(cashierId, PermissionKeys.PosVoidSale));

        // Dynamically grant pos.void_sale to Cashier role
        var currentCashierPerms = (await empSvc.GetRolePermissionsAsync(cashierRole.RoleId)).ToList();
        currentCashierPerms.Add(PermissionKeys.PosVoidSale);
        await empSvc.SaveRolePermissionsAsync(cashierRole.RoleId, currentCashierPerms, owner.UserId);
        Assert.True(await permSvc.HasPermissionAsync(cashierId, PermissionKeys.PosVoidSale));

        // Admin resets cashier password -> login succeeds with new password
        await empSvc.ResetPasswordByAdminAsync(cashierId, "Reset999!", owner.UserId);
        await Assert.ThrowsAsync<AuthenticationException>(() => auth.LoginAsync("cashier1", "Cash123!"));
        var loggedIn = await auth.LoginAsync("cashier1", "Reset999!");
        Assert.Equal("Cashier", loggedIn.RoleName);

        // Deactivate cashier succeeds, then deactivating the last active user (owner) is blocked
        await empSvc.SetEmployeeActiveAsync(cashierId, false, owner.UserId);
        await Assert.ThrowsAsync<DomainException>(() => empSvc.SetEmployeeActiveAsync(owner.UserId, false, owner.UserId));

        // Audit logs recorded every action
        var logs = await auditRepo.GetRecentAsync(20);
        Assert.Contains(logs, l => l.Action == "employee.created");
        Assert.Contains(logs, l => l.Action == "role.permissions_updated");
        Assert.Contains(logs, l => l.Action == "employee.password_reset");
        Assert.Contains(logs, l => l.Action == "employee.deactivated");
    }

    [Fact]
    public async Task CashierUser_CreatedWithDefaultHasher_CanLogin_AndOpenShift()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var userRepo = new UserRepository(_factory);
        var rpRepo = new RolePermissionRepository(_factory);
        var auditRepo = new AuditLogRepository(_factory);
        var hasher = new Pbkdf2PasswordHasher(); // Same default 210,000 iterations as AppServices

        var auth = new AuthService(userRepo, hasher, auditRepo);
        var empSvc = new EmployeeService(userRepo, rpRepo, hasher, auditRepo);
        var sessions = new CashSessionService(new CashSessionRepository(_factory));

        var admin = await auth.CreateInitialAdminAsync("admin", "Store Administrator", "Admin123!");
        var roles = await empSvc.GetRolesAsync();
        var cashierRole = roles.First(r => string.Equals(r.Name, "Cashier", StringComparison.OrdinalIgnoreCase));

        var cashierId = await empSvc.CreateEmployeeAsync(
            "cashier", "cashier", "Cashier123!", cashierRole.RoleId,
            "EMP-02", "0771234567", null, 10m, admin.UserId);

        Assert.True(cashierId > 0);

        // Exact username, uppercase, and trailing whitespace should all log in cleanly
        var login1 = await auth.LoginAsync("cashier", "Cashier123!");
        Assert.Equal("cashier", login1.Username);
        Assert.Equal("Cashier", login1.RoleName);
        Assert.True(login1.IsActive);

        var login2 = await auth.LoginAsync("CASHIER ", "Cashier123!");
        Assert.Equal(cashierId, login2.UserId);

        // Cashier can open a morning shift right after login
        var shiftId = await sessions.OpenShiftAsync("TERM-01", login1.UserId, 100_000);
        Assert.True(shiftId > 0);
        var openShift = await sessions.GetOpenSessionAsync("TERM-01");
        Assert.NotNull(openShift);
        Assert.Equal(login1.UserId, openShift!.CashierUserId);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, true);
        }
        catch { }
    }
}

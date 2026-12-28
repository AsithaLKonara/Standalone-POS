using RetailPOS.Application.Authorization;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class RbacEnforcementTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public RbacEnforcementTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_rbac_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task Rbac001_EmployeeService_EnforcesUsersManagePermissionOnAllMutatingMethods()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var userRepo = new UserRepository(_factory);
        var rpRepo = new RolePermissionRepository(_factory);
        var hasher = new Pbkdf2PasswordHasher(10_000);
        var auth = new AuthService(userRepo, hasher);
        var permSvc = new PermissionService(rpRepo);
        var empSvc = new EmployeeService(userRepo, rpRepo, hasher, new AuditLogRepository(_factory), permSvc);

        var admin = await auth.CreateInitialAdminAsync("owner", "Store Owner", "OwnerPass!23");
        var roles = await rpRepo.GetRolesAsync();
        var ownerRole = Assert.Single(roles, r => r.Name == "Owner");
        var cashierRole = Assert.Single(roles, r => r.Name == "Cashier");
        var managerRole = Assert.Single(roles, r => r.Name == "Manager");
        await rpRepo.AssignUserRoleAsync(admin.UserId, ownerRole.RoleId);

        var cashierId = await empSvc.CreateEmployeeAsync(
            "cashier1", "Cashier One", "Cashier!23", cashierRole.RoleId,
            "E01", null, null, 0m, actorUserId: admin.UserId);
        var managerId = await empSvc.CreateEmployeeAsync(
            "manager1", "Manager One", "Manager!23", managerRole.RoleId,
            "M01", null, null, 15m, actorUserId: admin.UserId);

        var targetEmployee = (await userRepo.GetByIdAsync(managerId))!;

        // Cashier AND Manager (Manager lacks users.manage) must be rejected on all 5 mutating methods
        foreach (var unauthorizedActorId in new[] { cashierId, managerId })
        {
            await Assert.ThrowsAsync<AuthenticationException>(() =>
                empSvc.SaveRolePermissionsAsync(cashierRole.RoleId, new[] { PermissionKeys.PosSell }, unauthorizedActorId));

            await Assert.ThrowsAsync<AuthenticationException>(() =>
                empSvc.CreateEmployeeAsync("rogue", "Rogue User", "Rogue!23", cashierRole.RoleId, null, null, null, 0m, unauthorizedActorId));

            await Assert.ThrowsAsync<AuthenticationException>(() =>
                empSvc.UpdateEmployeeAsync(targetEmployee, unauthorizedActorId));

            await Assert.ThrowsAsync<AuthenticationException>(() =>
                empSvc.SetEmployeeActiveAsync(managerId, false, unauthorizedActorId));

            await Assert.ThrowsAsync<AuthenticationException>(() =>
                empSvc.ResetPasswordByAdminAsync(managerId, "Reset!234", unauthorizedActorId));
        }

        // Authorized Owner succeeds on all 5 mutating methods
        var newEmpId = await empSvc.CreateEmployeeAsync(
            "staff2", "Staff Two", "Staff!234", cashierRole.RoleId,
            "E02", null, null, 5m, actorUserId: admin.UserId);
        var staff2 = (await userRepo.GetByIdAsync(newEmpId))!;
        staff2.DisplayName = "Staff Two Updated";
        await empSvc.UpdateEmployeeAsync(staff2, actorUserId: admin.UserId);
        await empSvc.ResetPasswordByAdminAsync(newEmpId, "NewPass!23", actorUserId: admin.UserId);
        await empSvc.SetEmployeeActiveAsync(newEmpId, false, actorUserId: admin.UserId);
        await empSvc.SaveRolePermissionsAsync(cashierRole.RoleId, new[] { PermissionKeys.PosSell, PermissionKeys.PosDiscount }, actorUserId: admin.UserId);

        Assert.False((await userRepo.GetByIdAsync(newEmpId))!.IsActive);
    }

    [Fact]
    public async Task Rbac001_FinanceService_EnforcesActorAndPermissions()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var userRepo = new UserRepository(_factory);
        var rpRepo = new RolePermissionRepository(_factory);
        var hasher = new Pbkdf2PasswordHasher(10_000);
        var auth = new AuthService(userRepo, hasher);
        var permSvc = new PermissionService(rpRepo);
        var empSvc = new EmployeeService(userRepo, rpRepo, hasher, permissions: permSvc);
        var financeSvc = new FinanceService(new FinanceRepository(_factory), permSvc);
        var cashRepo = new CashSessionRepository(_factory);

        var admin = await auth.CreateInitialAdminAsync("owner", "Store Owner", "OwnerPass!23");
        var roles = await rpRepo.GetRolesAsync();
        var ownerRole = Assert.Single(roles, r => r.Name == "Owner");
        var cashierRole = Assert.Single(roles, r => r.Name == "Cashier");
        var accountantRole = Assert.Single(roles, r => r.Name == "Accountant");
        await rpRepo.AssignUserRoleAsync(admin.UserId, ownerRole.RoleId);

        // Cashier lacks finance.expenses; Accountant lacks finance.cash_session
        var cashierId = await empSvc.CreateEmployeeAsync("cashier1", "Cashier", "Pass!123", cashierRole.RoleId, null, null, null, 0m, admin.UserId);
        var accountantId = await empSvc.CreateEmployeeAsync("acct1", "Accountant", "Pass!123", accountantRole.RoleId, null, null, null, 0m, admin.UserId);

        // Open and close a cash session so ReviewCashSessionAsync can be tested
        var sessionId = await cashRepo.OpenSessionAsync("TERM-01", cashierId, Money.ToMinorUnits(500m));
        await cashRepo.CloseSessionAsync(sessionId, Money.ToMinorUnits(500m), "Shift closed");

        // 1. Actor-less CreateExpenseCategoryAsync throws AuthenticationException when PermissionService is wired
        await Assert.ThrowsAsync<AuthenticationException>(() =>
            financeSvc.CreateExpenseCategoryAsync("Utilities", "Electricity"));

        // 2. Unauthorized actor on CreateExpenseCategoryAsync (Cashier lacks finance.expenses)
        await Assert.ThrowsAsync<AuthenticationException>(() =>
            financeSvc.CreateExpenseCategoryAsync("Utilities", "Electricity", cashierId));

        // 3. RecordExpenseAsync without CreatedByUserId or by Cashier throws AuthenticationException
        await Assert.ThrowsAsync<AuthenticationException>(() =>
            financeSvc.RecordExpenseAsync(new Expense
            {
                Category = "Utilities",
                AmountMinor = Money.ToMinorUnits(100m),
                PaymentMethod = PaymentMethod.Cash,
                CreatedByUserId = null
            }));

        await Assert.ThrowsAsync<AuthenticationException>(() =>
            financeSvc.RecordExpenseAsync(new Expense
            {
                Category = "Utilities",
                AmountMinor = Money.ToMinorUnits(100m),
                PaymentMethod = PaymentMethod.Cash,
                CreatedByUserId = cashierId
            }));

        // 4. ReviewCashSessionAsync by Accountant (lacks finance.cash_session) throws AuthenticationException
        await Assert.ThrowsAsync<AuthenticationException>(() =>
            financeSvc.ReviewCashSessionAsync(sessionId, accountantId, "Attempt review"));

        // 5. Authorized Owner (or Accountant for expenses) succeeds
        var catId = await financeSvc.CreateExpenseCategoryAsync("Utilities", "Electricity", admin.UserId);
        var expId = await financeSvc.RecordExpenseAsync(new Expense
        {
            Category = "Utilities",
            CategoryId = catId,
            Description = "Water bill",
            AmountMinor = Money.ToMinorUnits(150m),
            PaymentMethod = PaymentMethod.Cash,
            CreatedByUserId = accountantId
        });
        Assert.True(expId > 0);

        await financeSvc.ReviewCashSessionAsync(sessionId, admin.UserId, "Verified");
        var reviewed = await cashRepo.GetByIdAsync(sessionId);
        Assert.Equal(CashSessionStatus.Reviewed, reviewed!.Status);
        Assert.Equal(admin.UserId, reviewed.ReviewedByUserId);
    }

    [Fact]
    public async Task Rbac002And003_PermissionService_ReturnsExpectedRolePermissionsForCashierManagerAndOwner()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var userRepo = new UserRepository(_factory);
        var rpRepo = new RolePermissionRepository(_factory);
        var hasher = new Pbkdf2PasswordHasher(10_000);
        var auth = new AuthService(userRepo, hasher);
        var permSvc = new PermissionService(rpRepo);
        var empSvc = new EmployeeService(userRepo, rpRepo, hasher, permissions: permSvc);

        var admin = await auth.CreateInitialAdminAsync("owner", "Store Owner", "OwnerPass!23");
        var roles = await rpRepo.GetRolesAsync();
        var ownerRole = Assert.Single(roles, r => r.Name == "Owner");
        var managerRole = Assert.Single(roles, r => r.Name == "Manager");
        var cashierRole = Assert.Single(roles, r => r.Name == "Cashier");
        await rpRepo.AssignUserRoleAsync(admin.UserId, ownerRole.RoleId);

        var managerId = await empSvc.CreateEmployeeAsync("mgr", "Store Manager", "MgrPass!23", managerRole.RoleId, null, null, null, 20m, admin.UserId);
        var cashierId = await empSvc.CreateEmployeeAsync("cashier", "Front Cashier", "CashPass!23", cashierRole.RoleId, null, null, null, 5m, admin.UserId);

        var ownerPerms = await permSvc.GetPermissionsForUserAsync(admin.UserId);
        var managerPerms = await permSvc.GetPermissionsForUserAsync(managerId);
        var cashierPerms = await permSvc.GetPermissionsForUserAsync(cashierId);

        // Cashier has POS & shift permissions, but NOT admin/settings/void/expenses
        Assert.Contains(PermissionKeys.PosSell, cashierPerms);
        Assert.Contains(PermissionKeys.PosDiscount, cashierPerms);
        Assert.Contains(PermissionKeys.InventoryView, cashierPerms);
        Assert.Contains(PermissionKeys.FinanceCashSession, cashierPerms);
        Assert.DoesNotContain(PermissionKeys.SettingsManage, cashierPerms);
        Assert.DoesNotContain(PermissionKeys.UsersManage, cashierPerms);
        Assert.DoesNotContain(PermissionKeys.FinanceExpenses, cashierPerms);

        // Manager has operational + settings + cash session + inventory, but NOT users.manage
        Assert.Contains(PermissionKeys.PosDiscount, managerPerms);
        Assert.Contains(PermissionKeys.FinanceCashSession, managerPerms);
        Assert.Contains(PermissionKeys.SettingsManage, managerPerms);
        Assert.Contains(PermissionKeys.InventoryView, managerPerms);
        Assert.DoesNotContain(PermissionKeys.UsersManage, managerPerms);

        // Owner has all seeded permissions including UsersManage & SettingsManage
        Assert.Contains(PermissionKeys.PosDiscount, ownerPerms);
        Assert.Contains(PermissionKeys.FinanceCashSession, ownerPerms);
        Assert.Contains(PermissionKeys.SettingsManage, ownerPerms);
        Assert.Contains(PermissionKeys.InventoryView, ownerPerms);
        Assert.Contains(PermissionKeys.UsersManage, ownerPerms);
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

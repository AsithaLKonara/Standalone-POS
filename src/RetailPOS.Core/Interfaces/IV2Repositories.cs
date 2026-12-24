using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;

namespace RetailPOS.Core.Interfaces;

public interface IRolePermissionRepository
{
    Task<IReadOnlyList<Role>> GetRolesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Permission>> GetPermissionsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetPermissionKeysForRoleAsync(long roleId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetPermissionKeysForUserAsync(long userId, CancellationToken cancellationToken = default);
    Task SetRolePermissionsAsync(long roleId, IEnumerable<string> permissionKeys, CancellationToken cancellationToken = default);
    Task AssignUserRoleAsync(long userId, long roleId, CancellationToken cancellationToken = default);
}

public interface ICustomerRepository
{
    Task<IReadOnlyList<CustomerGroup>> GetGroupsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Customer>> SearchAsync(string? searchText = null, bool includeInactive = false, int limit = 100, CancellationToken cancellationToken = default);
    Task<Customer?> GetByIdAsync(long customerId, CancellationToken cancellationToken = default);
    Task<long> CreateAsync(Customer customer, CancellationToken cancellationToken = default);
    Task UpdateAsync(Customer customer, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CustomerLedgerEntry>> GetLedgerAsync(long customerId, int limit = 100, CancellationToken cancellationToken = default);
    Task<long> CollectCreditPaymentAsync(long customerId, long amountMinor, PaymentMethod method, string? reference, string? notes, long userId, long? cashSessionId = null, CancellationToken cancellationToken = default);
}

public interface ICashSessionRepository
{
    Task<IReadOnlyList<FinancialAccount>> GetAccountsAsync(CancellationToken cancellationToken = default);
    Task<FinancialAccount?> GetDefaultCashAccountAsync(CancellationToken cancellationToken = default);
    Task<CashSession?> GetOpenSessionAsync(string terminalId, CancellationToken cancellationToken = default);
    Task<CashSession?> GetByIdAsync(long cashSessionId, CancellationToken cancellationToken = default);
    Task<long> OpenSessionAsync(string terminalId, long cashierUserId, long openingCashMinor, string? notes = null, CancellationToken cancellationToken = default);
    Task<long> RecordMovementAsync(CashMovement movement, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CashMovement>> GetMovementsForSessionAsync(long cashSessionId, CancellationToken cancellationToken = default);
    Task<long> CalculateExpectedCashAsync(long cashSessionId, CancellationToken cancellationToken = default);
    Task<CashSession> CloseSessionAsync(long cashSessionId, long actualCashMinor, string? notes = null, CancellationToken cancellationToken = default);
}

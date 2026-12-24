using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Application.Services;

public sealed class CustomerService
{
    private readonly ICustomerRepository _customers;

    public CustomerService(ICustomerRepository customers) => _customers = customers;

    public Task<IReadOnlyList<CustomerGroup>> GetGroupsAsync(CancellationToken ct = default) =>
        _customers.GetGroupsAsync(ct);

    public Task<IReadOnlyList<Customer>> SearchAsync(string? searchText = null, bool includeInactive = false, int limit = 100, CancellationToken ct = default) =>
        _customers.SearchAsync(searchText, includeInactive, limit, ct);

    public Task<Customer?> GetByIdAsync(long customerId, CancellationToken ct = default) =>
        _customers.GetByIdAsync(customerId, ct);

    public Task<IReadOnlyList<CustomerLedgerEntry>> GetLedgerAsync(long customerId, int limit = 100, CancellationToken ct = default) =>
        _customers.GetLedgerAsync(customerId, limit, ct);

    public async Task<long> CreateCustomerAsync(Customer customer, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(customer.FullName))
            throw new ValidationException("Customer name is required.");
        if (customer.CreditLimitMinor < 0)
            throw new ValidationException("Credit limit cannot be negative.");

        customer.FullName = customer.FullName.Trim();
        customer.Phone = string.IsNullOrWhiteSpace(customer.Phone) ? null : customer.Phone.Trim();
        customer.Email = string.IsNullOrWhiteSpace(customer.Email) ? null : customer.Email.Trim();
        customer.Address = string.IsNullOrWhiteSpace(customer.Address) ? null : customer.Address.Trim();
        return await _customers.CreateAsync(customer, ct).ConfigureAwait(false);
    }

    public Task<long> CollectCreditPaymentAsync(
        long customerId,
        long amountMinor,
        PaymentMethod method,
        string? reference,
        string? notes,
        long userId,
        long? cashSessionId = null,
        CancellationToken ct = default)
    {
        if (method is not (PaymentMethod.Cash or PaymentMethod.Card or PaymentMethod.BankTransfer))
            throw new ValidationException("Credit payment must be Cash, Card, or Bank Transfer.");

        return _customers.CollectCreditPaymentAsync(customerId, amountMinor, method, reference, notes, userId, cashSessionId, ct);
    }
}

public sealed class CashSessionService
{
    private readonly ICashSessionRepository _sessions;

    public CashSessionService(ICashSessionRepository sessions) => _sessions = sessions;

    public Task<CashSession?> GetOpenSessionAsync(string terminalId, CancellationToken ct = default) =>
        _sessions.GetOpenSessionAsync(terminalId, ct);

    public Task<long> OpenShiftAsync(string terminalId, long cashierUserId, long openingCashMinor, string? notes = null, CancellationToken ct = default) =>
        _sessions.OpenSessionAsync(terminalId, cashierUserId, openingCashMinor, notes, ct);

    public async Task RecordCashInOutAsync(long cashSessionId, bool isCashIn, long amountMinor, string reason, long userId, CancellationToken ct = default)
    {
        if (amountMinor <= 0)
            throw new ValidationException("Amount must be greater than zero.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new ValidationException("Reason is required for cash in/out.");

        var cashAccount = await _sessions.GetDefaultCashAccountAsync(ct).ConfigureAwait(false)
            ?? throw new DomainException("Default cash drawer account is not configured.");

        await _sessions.RecordMovementAsync(new CashMovement
        {
            CashSessionId = cashSessionId,
            AccountId = cashAccount.AccountId,
            MovementType = isCashIn ? CashMovementType.CashIn : CashMovementType.CashOut,
            AmountMinor = isCashIn ? amountMinor : -amountMinor,
            ReferenceType = "DrawerAdjustment",
            Reason = reason.Trim(),
            CreatedByUserId = userId,
            CreatedAtUtc = DateTime.UtcNow
        }, ct).ConfigureAwait(false);
    }

    public Task<long> GetExpectedCashAsync(long cashSessionId, CancellationToken ct = default) =>
        _sessions.CalculateExpectedCashAsync(cashSessionId, ct);

    public Task<CashSession> CloseShiftAsync(long cashSessionId, long actualCashMinor, string? notes = null, CancellationToken ct = default) =>
        _sessions.CloseSessionAsync(cashSessionId, actualCashMinor, notes, ct);

    public Task<IReadOnlyList<CashMovement>> GetMovementsAsync(long cashSessionId, CancellationToken ct = default) =>
        _sessions.GetMovementsForSessionAsync(cashSessionId, ct);
}

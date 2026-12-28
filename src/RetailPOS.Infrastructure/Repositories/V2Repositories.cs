using System.Globalization;
using Dapper;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed class RolePermissionRepository : IRolePermissionRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public RolePermissionRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<Role>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>("SELECT * FROM Roles ORDER BY RoleId;").ConfigureAwait(false);
        return rows.Select(r => new Role
        {
            RoleId = (long)r.RoleId,
            Name = (string)r.Name,
            Description = (string?)r.Description,
            IsSystem = (long)r.IsSystem != 0,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task<IReadOnlyList<Permission>> GetPermissionsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<Permission>("SELECT PermissionId, Key, Category, Description FROM Permissions ORDER BY Category, Key;").ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<string>> GetPermissionKeysForRoleAsync(long roleId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var keys = await conn.QueryAsync<string>(
            """
            SELECT p.Key
            FROM RolePermissions rp
            INNER JOIN Permissions p ON p.PermissionId = rp.PermissionId
            WHERE rp.RoleId = @RoleId
            ORDER BY p.Key;
            """,
            new { RoleId = roleId }).ConfigureAwait(false);
        return keys.ToList();
    }

    public async Task<IReadOnlyList<string>> GetPermissionKeysForUserAsync(long userId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var keys = await conn.QueryAsync<string>(
            """
            SELECT p.Key
            FROM Users u
            INNER JOIN RolePermissions rp ON rp.RoleId = u.RoleId
            INNER JOIN Permissions p ON p.PermissionId = rp.PermissionId
            WHERE u.UserId = @UserId
            ORDER BY p.Key;
            """,
            new { UserId = userId }).ConfigureAwait(false);
        return keys.ToList();
    }

    public async Task SetRolePermissionsAsync(long roleId, IEnumerable<string> permissionKeys, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            await conn.ExecuteAsync("DELETE FROM RolePermissions WHERE RoleId = @RoleId;", new { RoleId = roleId }, transaction: tx).ConfigureAwait(false);
            var keys = permissionKeys.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (keys.Count > 0)
            {
                await conn.ExecuteAsync(
                    """
                    INSERT OR IGNORE INTO RolePermissions (RoleId, PermissionId)
                    SELECT @RoleId, PermissionId FROM Permissions WHERE Key IN @Keys;
                    """,
                    new { RoleId = roleId, Keys = keys },
                    transaction: tx).ConfigureAwait(false);
            }
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task AssignUserRoleAsync(long userId, long roleId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            "UPDATE Users SET RoleId = @RoleId, UpdatedAtUtc = @Now WHERE UserId = @UserId;",
            new { UserId = userId, RoleId = roleId, Now = DateTime.UtcNow.ToString("O") }).ConfigureAwait(false);
    }
}

public sealed class CustomerRepository : ICustomerRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public CustomerRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<CustomerGroup>> GetGroupsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>("SELECT * FROM CustomerGroups WHERE IsActive = 1 ORDER BY CustomerGroupId;").ConfigureAwait(false);
        return rows.Select(r => new CustomerGroup
        {
            CustomerGroupId = (long)r.CustomerGroupId,
            Name = (string)r.Name,
            DefaultDiscountPercent = decimal.TryParse((string)r.DefaultDiscountPercent, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m,
            IsActive = (long)r.IsActive != 0,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task<IReadOnlyList<Customer>> SearchAsync(string? searchText = null, bool includeInactive = false, int limit = 100, CancellationToken cancellationToken = default)
    {
        var where = new List<string>();
        var parameters = new DynamicParameters();
        parameters.Add("Limit", Math.Clamp(limit, 1, 500));

        if (!includeInactive)
            where.Add("c.IsActive = 1");

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            where.Add("(c.FullName LIKE @Term COLLATE NOCASE OR c.CustomerCode LIKE @Term COLLATE NOCASE OR COALESCE(c.Phone, '') LIKE @Term OR COALESCE(c.TinNumber, '') LIKE @Term)");
            parameters.Add("Term", $"%{searchText.Trim()}%");
        }

        var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : string.Empty;
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<CustomerRow>(
            $"""
            SELECT c.*, g.Name AS GroupName, COALESCE(a.OutstandingBalanceMinor, 0) AS OutstandingBalanceMinor
            FROM Customers c
            LEFT JOIN CustomerGroups g ON g.CustomerGroupId = c.CustomerGroupId
            LEFT JOIN CustomerAccounts a ON a.CustomerId = c.CustomerId
            {whereSql}
            ORDER BY c.FullName COLLATE NOCASE
            LIMIT @Limit;
            """,
            parameters).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<Customer?> GetByIdAsync(long customerId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<CustomerRow>(
            """
            SELECT c.*, g.Name AS GroupName, COALESCE(a.OutstandingBalanceMinor, 0) AS OutstandingBalanceMinor
            FROM Customers c
            LEFT JOIN CustomerGroups g ON g.CustomerGroupId = c.CustomerGroupId
            LEFT JOIN CustomerAccounts a ON a.CustomerId = c.CustomerId
            WHERE c.CustomerId = @CustomerId;
            """,
            new { CustomerId = customerId }).ConfigureAwait(false);
        return row?.ToEntity();
    }

    public async Task<long> CreateAsync(Customer customer, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var code = string.IsNullOrWhiteSpace(customer.CustomerCode)
                ? $"CUST-{DateTime.UtcNow:yyyyMMddHHmmss}-{Random.Shared.Next(100, 999)}"
                : customer.CustomerCode.Trim();

            var id = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO Customers (
                    CustomerCode, FullName, Phone, Email, Address, CustomerGroupId,
                    TinNumber, IsVatRegistered,
                    CreditLimitMinor, StoreCreditBalanceMinor, IsActive, CreatedAtUtc, UpdatedAtUtc
                ) VALUES (
                    @CustomerCode, @FullName, @Phone, @Email, @Address, @CustomerGroupId,
                    @TinNumber, @IsVatRegistered,
                    @CreditLimitMinor, @StoreCreditBalanceMinor, @IsActive, @Now, @Now
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    CustomerCode = code,
                    customer.FullName,
                    customer.Phone,
                    customer.Email,
                    customer.Address,
                    customer.CustomerGroupId,
                    TinNumber = string.IsNullOrWhiteSpace(customer.TinNumber) ? null : customer.TinNumber.Trim(),
                    IsVatRegistered = customer.IsVatRegistered ? 1 : 0,
                    customer.CreditLimitMinor,
                    customer.StoreCreditBalanceMinor,
                    IsActive = customer.IsActive ? 1 : 0,
                    Now = now
                },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                "INSERT INTO CustomerAccounts (CustomerId, OutstandingBalanceMinor, UpdatedAtUtc) VALUES (@CustomerId, 0, @Now);",
                new { CustomerId = id, Now = now },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            customer.CustomerId = id;
            customer.CustomerCode = code;
            return id;
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw new DuplicateKeyException($"Customer code '{customer.CustomerCode}' is already in use.", ex);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task UpdateAsync(Customer customer, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            """
            UPDATE Customers
            SET FullName = @FullName,
                Phone = @Phone,
                Email = @Email,
                Address = @Address,
                CustomerGroupId = @CustomerGroupId,
                TinNumber = @TinNumber,
                IsVatRegistered = @IsVatRegistered,
                CreditLimitMinor = @CreditLimitMinor,
                IsActive = @IsActive,
                UpdatedAtUtc = @Now
            WHERE CustomerId = @CustomerId;
            """,
            new
            {
                customer.CustomerId,
                customer.FullName,
                customer.Phone,
                customer.Email,
                customer.Address,
                customer.CustomerGroupId,
                TinNumber = string.IsNullOrWhiteSpace(customer.TinNumber) ? null : customer.TinNumber.Trim(),
                IsVatRegistered = customer.IsVatRegistered ? 1 : 0,
                customer.CreditLimitMinor,
                IsActive = customer.IsActive ? 1 : 0,
                Now = DateTime.UtcNow.ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CustomerLedgerEntry>> GetLedgerAsync(long customerId, int limit = 100, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            "SELECT * FROM CustomerLedger WHERE CustomerId = @CustomerId ORDER BY LedgerEntryId DESC LIMIT @Limit;",
            new { CustomerId = customerId, Limit = limit }).ConfigureAwait(false);
        return rows.Select(r => new CustomerLedgerEntry
        {
            LedgerEntryId = (long)r.LedgerEntryId,
            CustomerId = (long)r.CustomerId,
            EntryType = (CustomerLedgerEntryType)(long)r.EntryType,
            AmountMinor = (long)r.AmountMinor,
            BalanceAfterMinor = (long)r.BalanceAfterMinor,
            ReferenceType = (string?)r.ReferenceType,
            ReferenceId = (string?)r.ReferenceId,
            Notes = (string?)r.Notes,
            CreatedByUserId = (long?)r.CreatedByUserId,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task<long> CollectCreditPaymentAsync(
        long customerId,
        long amountMinor,
        PaymentMethod method,
        string? reference,
        string? notes,
        long userId,
        long? cashSessionId = null,
        CancellationToken cancellationToken = default)
    {
        if (amountMinor <= 0)
            throw new ValidationException("Payment amount must be greater than zero.");

        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var currentBalance = await conn.ExecuteScalarAsync<long?>(
                "SELECT OutstandingBalanceMinor FROM CustomerAccounts WHERE CustomerId = @CustomerId;",
                new { CustomerId = customerId },
                transaction: tx).ConfigureAwait(false);

            if (!currentBalance.HasValue)
            {
                _ = await conn.ExecuteScalarAsync<long?>(
                    "SELECT CustomerId FROM Customers WHERE CustomerId = @CustomerId;",
                    new { CustomerId = customerId },
                    transaction: tx).ConfigureAwait(false)
                    ?? throw new EntityNotFoundException("Customer", customerId);

                await conn.ExecuteAsync(
                    "INSERT INTO CustomerAccounts (CustomerId, OutstandingBalanceMinor, UpdatedAtUtc) VALUES (@CustomerId, 0, @Now);",
                    new { CustomerId = customerId, Now = now },
                    transaction: tx).ConfigureAwait(false);
                currentBalance = 0;
            }

            if (amountMinor > currentBalance.Value)
                throw new ValidationException("Payment exceeds the customer's outstanding credit balance.");

            var newBalance = currentBalance.Value - amountMinor;
            await conn.ExecuteAsync(
                "UPDATE CustomerAccounts SET OutstandingBalanceMinor = @NewBalance, UpdatedAtUtc = @Now WHERE CustomerId = @CustomerId;",
                new { CustomerId = customerId, NewBalance = newBalance, Now = now },
                transaction: tx).ConfigureAwait(false);

            var ledgerId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO CustomerLedger (
                    CustomerId, EntryType, AmountMinor, BalanceAfterMinor,
                    ReferenceType, ReferenceId, Notes, CreatedByUserId, CreatedAtUtc
                ) VALUES (
                    @CustomerId, @EntryType, @AmountMinor, @BalanceAfterMinor,
                    'CreditPayment', @Reference, @Notes, @UserId, @Now
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    CustomerId = customerId,
                    EntryType = (int)CustomerLedgerEntryType.PaymentReceived,
                    AmountMinor = -amountMinor,
                    BalanceAfterMinor = newBalance,
                    Reference = string.IsNullOrWhiteSpace(reference) ? method.ToString() : reference.Trim(),
                    Notes = notes,
                    UserId = userId,
                    Now = now
                },
                transaction: tx).ConfigureAwait(false);

            // Only physical cash payments affect the cash drawer account.
            var accountType = method == PaymentMethod.Cash ? (int)FinancialAccountType.Cash : (int)FinancialAccountType.Bank;
            var accountId = await conn.ExecuteScalarAsync<long?>(
                "SELECT AccountId FROM FinancialAccounts WHERE AccountType = @Type AND IsActive = 1 ORDER BY AccountId LIMIT 1;",
                new { Type = accountType },
                transaction: tx).ConfigureAwait(false);

            if (accountId.HasValue)
            {
                await conn.ExecuteAsync(
                    """
                    INSERT INTO CashMovements (
                        CashSessionId, AccountId, MovementType, AmountMinor,
                        ReferenceType, ReferenceId, Reason, CreatedByUserId, CreatedAtUtc
                    ) VALUES (
                        @SessionId, @AccountId, @MovementType, @AmountMinor,
                        'CreditPayment', @RefId, @Reason, @UserId, @Now
                    );
                    """,
                    new
                    {
                        SessionId = method == PaymentMethod.Cash ? cashSessionId : null,
                        AccountId = accountId.Value,
                        MovementType = (int)CashMovementType.CreditCollection,
                        AmountMinor = amountMinor,
                        RefId = $"CL-{ledgerId}",
                        Reason = notes ?? $"Customer credit collection ({method})",
                        UserId = userId,
                        Now = now
                    },
                    transaction: tx).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return newBalance;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    private sealed class CustomerRow
    {
        public long CustomerId { get; set; }
        public string CustomerCode { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Address { get; set; }
        public long? CustomerGroupId { get; set; }
        public string? TinNumber { get; set; }
        public long IsVatRegistered { get; set; }
        public long CreditLimitMinor { get; set; }
        public long StoreCreditBalanceMinor { get; set; }
        public long IsActive { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;
        public string UpdatedAtUtc { get; set; } = string.Empty;
        public string? GroupName { get; set; }
        public long OutstandingBalanceMinor { get; set; }

        public Customer ToEntity() => new()
        {
            CustomerId = CustomerId,
            CustomerCode = CustomerCode,
            FullName = FullName,
            Phone = Phone,
            Email = Email,
            Address = Address,
            CustomerGroupId = CustomerGroupId,
            TinNumber = TinNumber,
            IsVatRegistered = IsVatRegistered != 0,
            CreditLimitMinor = CreditLimitMinor,
            StoreCreditBalanceMinor = StoreCreditBalanceMinor,
            IsActive = IsActive != 0,
            CreatedAtUtc = DateTime.Parse(CreatedAtUtc, null, DateTimeStyles.RoundtripKind),
            UpdatedAtUtc = DateTime.Parse(UpdatedAtUtc, null, DateTimeStyles.RoundtripKind),
            GroupName = GroupName,
            OutstandingBalanceMinor = OutstandingBalanceMinor
        };
    }
}

public sealed class CashSessionRepository : ICashSessionRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public CashSessionRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<FinancialAccount>> GetAccountsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>("SELECT * FROM FinancialAccounts WHERE IsActive = 1 ORDER BY AccountId;").ConfigureAwait(false);
        return rows.Select(r => new FinancialAccount
        {
            AccountId = (long)r.AccountId,
            Name = (string)r.Name,
            AccountType = (FinancialAccountType)(long)r.AccountType,
            OpeningBalanceMinor = (long)r.OpeningBalanceMinor,
            IsActive = (long)r.IsActive != 0,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task<FinancialAccount?> GetDefaultCashAccountAsync(CancellationToken cancellationToken = default)
    {
        var all = await GetAccountsAsync(cancellationToken).ConfigureAwait(false);
        return all.FirstOrDefault(a => a.AccountType == FinancialAccountType.Cash);
    }

    public async Task<CashSession?> GetOpenSessionAsync(string terminalId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<CashSessionRow>(
            """
            SELECT cs.*, u.DisplayName AS CashierName
            FROM CashSessions cs
            INNER JOIN Users u ON u.UserId = cs.CashierUserId
            WHERE cs.TerminalId = @TerminalId AND cs.Status = 1
            ORDER BY cs.CashSessionId DESC
            LIMIT 1;
            """,
            new { TerminalId = terminalId }).ConfigureAwait(false);
        return row?.ToEntity();
    }

    public async Task<CashSession?> GetByIdAsync(long cashSessionId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<CashSessionRow>(
            """
            SELECT cs.*, u.DisplayName AS CashierName
            FROM CashSessions cs
            INNER JOIN Users u ON u.UserId = cs.CashierUserId
            WHERE cs.CashSessionId = @Id;
            """,
            new { Id = cashSessionId }).ConfigureAwait(false);
        return row?.ToEntity();
    }

    public async Task<long> OpenSessionAsync(string terminalId, long cashierUserId, long openingCashMinor, string? notes = null, CancellationToken cancellationToken = default)
    {
        if (openingCashMinor < 0)
            throw new ValidationException("Opening cash cannot be negative.");

        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var existing = await conn.ExecuteScalarAsync<long?>(
                "SELECT CashSessionId FROM CashSessions WHERE TerminalId = @TerminalId AND Status = 1 LIMIT 1;",
                new { TerminalId = terminalId },
                transaction: tx).ConfigureAwait(false);
            if (existing.HasValue)
                throw new DomainException($"Terminal '{terminalId}' already has an open cash session (#{existing.Value}).");

            var sessionId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO CashSessions (
                    TerminalId, CashierUserId, OpeningCashMinor, ExpectedCashMinor, OpenedAtUtc, Status, Notes
                ) VALUES (
                    @TerminalId, @CashierUserId, @OpeningCashMinor, @OpeningCashMinor, @Now, 1, @Notes
                );
                SELECT last_insert_rowid();
                """,
                new { TerminalId = terminalId, CashierUserId = cashierUserId, OpeningCashMinor = openingCashMinor, Now = now, Notes = notes },
                transaction: tx).ConfigureAwait(false);

            var cashAccountId = await conn.ExecuteScalarAsync<long?>(
                "SELECT AccountId FROM FinancialAccounts WHERE AccountType = 1 AND IsActive = 1 ORDER BY AccountId LIMIT 1;",
                transaction: tx).ConfigureAwait(false);
            if (cashAccountId.HasValue && openingCashMinor > 0)
            {
                await conn.ExecuteAsync(
                    """
                    INSERT INTO CashMovements (
                        CashSessionId, AccountId, MovementType, AmountMinor, ReferenceType, ReferenceId, Reason, CreatedByUserId, CreatedAtUtc
                    ) VALUES (
                        @SessionId, @AccountId, @MovementType, @AmountMinor, 'CashSession', @RefId, 'Opening float', @UserId, @Now
                    );
                    """,
                    new
                    {
                        SessionId = sessionId,
                        AccountId = cashAccountId.Value,
                        MovementType = (int)CashMovementType.OpeningFloat,
                        AmountMinor = openingCashMinor,
                        RefId = sessionId.ToString(),
                        UserId = cashierUserId,
                        Now = now
                    },
                    transaction: tx).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return sessionId;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<long> RecordMovementAsync(CashMovement movement, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO CashMovements (
                CashSessionId, AccountId, MovementType, AmountMinor,
                ReferenceType, ReferenceId, Reason, CreatedByUserId, CreatedAtUtc
            ) VALUES (
                @CashSessionId, @AccountId, @MovementType, @AmountMinor,
                @ReferenceType, @ReferenceId, @Reason, @CreatedByUserId, @CreatedAtUtc
            );
            SELECT last_insert_rowid();
            """,
            new
            {
                movement.CashSessionId,
                movement.AccountId,
                MovementType = (int)movement.MovementType,
                movement.AmountMinor,
                movement.ReferenceType,
                movement.ReferenceId,
                movement.Reason,
                movement.CreatedByUserId,
                CreatedAtUtc = (movement.CreatedAtUtc == default ? DateTime.UtcNow : movement.CreatedAtUtc).ToUniversalTime().ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CashMovement>> GetMovementsForSessionAsync(long cashSessionId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            "SELECT * FROM CashMovements WHERE CashSessionId = @Id ORDER BY CashMovementId DESC;",
            new { Id = cashSessionId }).ConfigureAwait(false);
        return rows.Select(r => new CashMovement
        {
            CashMovementId = (long)r.CashMovementId,
            CashSessionId = (long?)r.CashSessionId,
            AccountId = (long)r.AccountId,
            MovementType = (CashMovementType)(long)r.MovementType,
            AmountMinor = (long)r.AmountMinor,
            ReferenceType = (string?)r.ReferenceType,
            ReferenceId = (string?)r.ReferenceId,
            Reason = (string?)r.Reason,
            CreatedByUserId = (long?)r.CreatedByUserId,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task<long> CalculateExpectedCashAsync(long cashSessionId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var opening = await conn.ExecuteScalarAsync<long>(
            "SELECT OpeningCashMinor FROM CashSessions WHERE CashSessionId = @Id;",
            new { Id = cashSessionId }).ConfigureAwait(false);
        // Opening float may also appear as a MovementType=1 row, so exclude it to avoid double counting.
        var netMovements = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(SUM(m.AmountMinor), 0)
            FROM CashMovements m
            INNER JOIN FinancialAccounts a ON a.AccountId = m.AccountId
            WHERE m.CashSessionId = @Id
              AND a.AccountType = 1
              AND m.MovementType <> 1;
            """,
            new { Id = cashSessionId }).ConfigureAwait(false);
        return opening + netMovements;
    }

    public async Task<CashSession> CloseSessionAsync(long cashSessionId, long actualCashMinor, string? notes = null, CancellationToken cancellationToken = default)
    {
        if (actualCashMinor < 0)
            throw new ValidationException("Counted cash cannot be negative.");

        var expected = await CalculateExpectedCashAsync(cashSessionId, cancellationToken).ConfigureAwait(false);
        var variance = actualCashMinor - expected;
        var now = DateTime.UtcNow.ToString("O");

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var affected = await conn.ExecuteAsync(
            """
            UPDATE CashSessions
            SET ExpectedCashMinor = @Expected,
                ActualCashMinor = @Actual,
                VarianceMinor = @Variance,
                ClosedAtUtc = @Now,
                Status = 2,
                Notes = COALESCE(@Notes, Notes)
            WHERE CashSessionId = @Id AND Status = 1;
            """,
            new { Id = cashSessionId, Expected = expected, Actual = actualCashMinor, Variance = variance, Now = now, Notes = notes }).ConfigureAwait(false);
        if (affected == 0)
            throw new DomainException("Cash session is already closed or does not exist.");

        return (await GetByIdAsync(cashSessionId, cancellationToken).ConfigureAwait(false))!;
    }

    private sealed class CashSessionRow
    {
        public long CashSessionId { get; set; }
        public string TerminalId { get; set; } = string.Empty;
        public long CashierUserId { get; set; }
        public long OpeningCashMinor { get; set; }
        public long ExpectedCashMinor { get; set; }
        public long? ActualCashMinor { get; set; }
        public long? VarianceMinor { get; set; }
        public string OpenedAtUtc { get; set; } = string.Empty;
        public string? ClosedAtUtc { get; set; }
        public long Status { get; set; }
        public string? Notes { get; set; }
        public long? ReviewedByUserId { get; set; }
        public string? CashierName { get; set; }

        public CashSession ToEntity() => new()
        {
            CashSessionId = CashSessionId,
            TerminalId = TerminalId,
            CashierUserId = CashierUserId,
            OpeningCashMinor = OpeningCashMinor,
            ExpectedCashMinor = ExpectedCashMinor,
            ActualCashMinor = ActualCashMinor,
            VarianceMinor = VarianceMinor,
            OpenedAtUtc = DateTime.Parse(OpenedAtUtc, null, DateTimeStyles.RoundtripKind),
            ClosedAtUtc = string.IsNullOrEmpty(ClosedAtUtc) ? null : DateTime.Parse(ClosedAtUtc, null, DateTimeStyles.RoundtripKind),
            Status = (CashSessionStatus)Status,
            Notes = Notes,
            ReviewedByUserId = ReviewedByUserId,
            CashierName = CashierName
        };
    }
}

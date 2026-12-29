using System.Globalization;
using Dapper;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed class InventoryRepository : IInventoryRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public InventoryRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    private static string DateStr(DateTime dt) => dt.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public async Task<StockBatch?> GetBatchByIdAsync(long batchId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<BatchRow>(
            """
            SELECT b.*, p.ProductName, p.Sku, s.Name AS SupplierName
            FROM StockBatches b
            INNER JOIN Products p ON p.ProductId = b.ProductId
            LEFT JOIN Suppliers s ON s.SupplierId = b.SupplierId
            WHERE b.BatchId = @BatchId;
            """,
            new { BatchId = batchId }).ConfigureAwait(false);
        return row?.ToEntity();
    }

    public async Task<IReadOnlyList<StockBatch>> GetBatchesForProductAsync(long productId, bool includeDepleted = false, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var filter = includeDepleted ? string.Empty : "AND b.RemainingQuantityMilli > 0";
        var rows = await conn.QueryAsync<BatchRow>(
            $"""
            SELECT b.*, p.ProductName, p.Sku, s.Name AS SupplierName
            FROM StockBatches b
            INNER JOIN Products p ON p.ProductId = b.ProductId
            LEFT JOIN Suppliers s ON s.SupplierId = b.SupplierId
            WHERE b.ProductId = @ProductId {filter}
            ORDER BY CASE WHEN b.ExpiryDate IS NULL THEN 1 ELSE 0 END, b.ExpiryDate ASC, b.ReceivedAtUtc ASC;
            """,
            new { ProductId = productId }).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<IReadOnlyList<StockBatch>> GetSellableBatchesFefoAsync(long productId, DateTime todayLocal, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<BatchRow>(
            """
            SELECT b.*, p.ProductName, p.Sku, s.Name AS SupplierName
            FROM StockBatches b
            INNER JOIN Products p ON p.ProductId = b.ProductId
            LEFT JOIN Suppliers s ON s.SupplierId = b.SupplierId
            WHERE b.ProductId = @ProductId
              AND b.Status = 1
              AND b.RemainingQuantityMilli > 0
              AND (b.ExpiryDate IS NULL OR b.ExpiryDate >= @TodayLocal)
            ORDER BY CASE WHEN b.ExpiryDate IS NULL THEN 1 ELSE 0 END, b.ExpiryDate ASC, b.ReceivedAtUtc ASC;
            """,
            new { ProductId = productId, TodayLocal = DateStr(todayLocal) }).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<IReadOnlyList<StockBatch>> GetBatchesExpiringBeforeAsync(DateTime cutoffDateLocal, bool includeExpired = true, DateTime? todayLocal = null, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var lowerBound = includeExpired ? string.Empty : "AND b.ExpiryDate >= @TodayLocal";
        var rows = await conn.QueryAsync<BatchRow>(
            $"""
            SELECT b.*, p.ProductName, p.Sku, s.Name AS SupplierName
            FROM StockBatches b
            INNER JOIN Products p ON p.ProductId = b.ProductId
            LEFT JOIN Suppliers s ON s.SupplierId = b.SupplierId
            WHERE b.ExpiryDate IS NOT NULL
              AND b.ExpiryDate <= @Cutoff
              AND b.RemainingQuantityMilli > 0
              {lowerBound}
            ORDER BY b.ExpiryDate ASC, b.ReceivedAtUtc ASC;
            """,
            new { Cutoff = DateStr(cutoffDateLocal), TodayLocal = DateStr(todayLocal ?? DateTime.Today) }).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<IReadOnlyList<StockBatch>> SearchBatchesAsync(BatchFilterQuery query, DateTime todayLocal, CancellationToken cancellationToken = default)
    {
        var today = todayLocal.Date;
        var where = new List<string>();
        var parameters = new DynamicParameters();
        parameters.Add("Today", DateStr(today));
        parameters.Add("Plus7", DateStr(today.AddDays(7)));
        parameters.Add("Plus30", DateStr(today.AddDays(30)));
        parameters.Add("Plus60", DateStr(today.AddDays(60)));

        if (!query.IncludeDepleted && query.Status != BatchStatus.Depleted)
            where.Add("b.RemainingQuantityMilli > 0");

        if (query.Status.HasValue)
        {
            where.Add("b.Status = @Status");
            parameters.Add("Status", (int)query.Status.Value);
        }

        if (query.SupplierId.HasValue)
        {
            where.Add("b.SupplierId = @SupplierId");
            parameters.Add("SupplierId", query.SupplierId.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            where.Add("""
                (b.BatchNumber LIKE @Term COLLATE NOCASE
                 OR p.ProductName LIKE @Term COLLATE NOCASE
                 OR p.Sku LIKE @Term COLLATE NOCASE
                 OR COALESCE(s.Name, '') LIKE @Term COLLATE NOCASE)
                """);
            parameters.Add("Term", $"%{query.SearchText.Trim()}%");
        }

        switch (query.ExpiryFilter)
        {
            case ExpiryFilterOption.ExpiringOrExpired60:
                where.Add("b.ExpiryDate IS NOT NULL AND b.ExpiryDate <= @Plus60");
                break;
            case ExpiryFilterOption.Expired:
                where.Add("b.ExpiryDate IS NOT NULL AND b.ExpiryDate < @Today");
                break;
            case ExpiryFilterOption.Critical7:
                where.Add("b.ExpiryDate IS NOT NULL AND b.ExpiryDate >= @Today AND b.ExpiryDate <= @Plus7");
                break;
            case ExpiryFilterOption.Warning30:
                where.Add("b.ExpiryDate IS NOT NULL AND b.ExpiryDate > @Plus7 AND b.ExpiryDate <= @Plus30");
                break;
            case ExpiryFilterOption.Upcoming60:
                where.Add("b.ExpiryDate IS NOT NULL AND b.ExpiryDate > @Plus30 AND b.ExpiryDate <= @Plus60");
                break;
            case ExpiryFilterOption.Normal:
                where.Add("b.ExpiryDate IS NOT NULL AND b.ExpiryDate > @Plus60");
                break;
            case ExpiryFilterOption.NoExpiry:
                where.Add("b.ExpiryDate IS NULL");
                break;
        }

        var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : string.Empty;

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<BatchRow>(
            $"""
            SELECT b.*, p.ProductName, p.Sku, s.Name AS SupplierName
            FROM StockBatches b
            INNER JOIN Products p ON p.ProductId = b.ProductId
            LEFT JOIN Suppliers s ON s.SupplierId = b.SupplierId
            {whereSql}
            ORDER BY CASE WHEN b.ExpiryDate IS NULL THEN 1 ELSE 0 END, b.ExpiryDate ASC, b.ReceivedAtUtc ASC;
            """,
            parameters).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<long> GetSellableStockMilliAsync(long productId, DateTime todayLocal, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(SUM(RemainingQuantityMilli), 0)
            FROM StockBatches
            WHERE ProductId = @ProductId
              AND Status = 1
              AND RemainingQuantityMilli > 0
              AND (ExpiryDate IS NULL OR ExpiryDate >= @TodayLocal);
            """,
            new { ProductId = productId, TodayLocal = DateStr(todayLocal) }).ConfigureAwait(false);
    }

    public async Task<long> ReceiveBatchAsync(StockBatch batch, long? userId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var receivedUtc = (batch.ReceivedAtUtc == default ? DateTime.UtcNow : batch.ReceivedAtUtc).ToUniversalTime().ToString("O");
            var batchId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO StockBatches (
                    BatchNumber, ProductId, SupplierId, PurchaseId, PurchaseReference,
                    ReceivedQuantityMilli, RemainingQuantityMilli, UnitCostMinor,
                    ManufacturingDate, ExpiryDate, ReceivedAtUtc, Status
                ) VALUES (
                    @BatchNumber, @ProductId, @SupplierId, @PurchaseId, @PurchaseReference,
                    @ReceivedQuantityMilli, @RemainingQuantityMilli, @UnitCostMinor,
                    @ManufacturingDate, @ExpiryDate, @ReceivedAtUtc, @Status
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    batch.BatchNumber,
                    batch.ProductId,
                    batch.SupplierId,
                    batch.PurchaseId,
                    batch.PurchaseReference,
                    batch.ReceivedQuantityMilli,
                    RemainingQuantityMilli = batch.RemainingQuantityMilli == 0 ? batch.ReceivedQuantityMilli : batch.RemainingQuantityMilli,
                    batch.UnitCostMinor,
                    ManufacturingDate = batch.ManufacturingDate?.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ExpiryDate = batch.ExpiryDate?.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ReceivedAtUtc = receivedUtc,
                    Status = (int)batch.Status
                },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                """
                INSERT INTO StockMovements (
                    ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor,
                    ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId
                ) VALUES (
                    @ProductId, @BatchId, @MovementType, @QuantityChangeMilli, @UnitCostMinor,
                    @ReferenceType, @ReferenceId, @Reason, @CreatedAtUtc, @CreatedByUserId
                );
                """,
                new
                {
                    batch.ProductId,
                    BatchId = batchId,
                    MovementType = (int)StockMovementType.PurchaseReceipt,
                    QuantityChangeMilli = batch.ReceivedQuantityMilli,
                    batch.UnitCostMinor,
                    ReferenceType = "Batch",
                    ReferenceId = batch.PurchaseReference ?? batch.BatchNumber,
                    Reason = "Stock batch received",
                    CreatedAtUtc = receivedUtc,
                    CreatedByUserId = userId
                },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return batchId;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task UpdateBatchStatusAsync(long batchId, BatchStatus status, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            "UPDATE StockBatches SET Status = @Status WHERE BatchId = @BatchId;",
            new { BatchId = batchId, Status = (int)status }).ConfigureAwait(false);
    }

    public async Task AdjustBatchQuantityAsync(long batchId, long quantityChangeMilli, StockMovementType movementType, string reason, long? userId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var batch = await conn.QuerySingleOrDefaultAsync<BatchRow>(
                "SELECT * FROM StockBatches WHERE BatchId = @BatchId;",
                new { BatchId = batchId },
                transaction: tx).ConfigureAwait(false)
                ?? throw new EntityNotFoundException("StockBatch", batchId);

            var newRemaining = batch.RemainingQuantityMilli + quantityChangeMilli;
            if (newRemaining < 0)
                throw new DomainException($"Batch '{batch.BatchNumber}' does not have enough remaining quantity for this adjustment.");

            var newStatus = newRemaining == 0 ? (int)BatchStatus.Depleted :
                            (batch.Status == (int)BatchStatus.Depleted && newRemaining > 0 ? (int)BatchStatus.Active : (int)batch.Status);

            await conn.ExecuteAsync(
                "UPDATE StockBatches SET RemainingQuantityMilli = @NewRemaining, Status = @NewStatus WHERE BatchId = @BatchId;",
                new { BatchId = batchId, NewRemaining = newRemaining, NewStatus = newStatus },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                """
                INSERT INTO StockMovements (
                    ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor,
                    ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId
                ) VALUES (
                    @ProductId, @BatchId, @MovementType, @QuantityChangeMilli, @UnitCostMinor,
                    @ReferenceType, @ReferenceId, @Reason, @CreatedAtUtc, @CreatedByUserId
                );
                """,
                new
                {
                    batch.ProductId,
                    BatchId = batchId,
                    MovementType = (int)movementType,
                    QuantityChangeMilli = quantityChangeMilli,
                    batch.UnitCostMinor,
                    ReferenceType = movementType.ToString(),
                    ReferenceId = batch.BatchNumber,
                    Reason = reason,
                    CreatedAtUtc = DateTime.UtcNow.ToString("O"),
                    CreatedByUserId = userId
                },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<Supplier>> GetSuppliersAsync(bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var sql = includeInactive
            ? "SELECT * FROM Suppliers ORDER BY Name COLLATE NOCASE;"
            : "SELECT * FROM Suppliers WHERE IsActive = 1 ORDER BY Name COLLATE NOCASE;";
        var rows = await conn.QueryAsync<SupplierRow>(sql).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<long> CreateSupplierAsync(Supplier supplier, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO Suppliers (Name, ContactName, Phone, Email, Address, IsActive, CreatedAtUtc)
            VALUES (@Name, @ContactName, @Phone, @Email, @Address, @IsActive, @CreatedAtUtc);
            SELECT last_insert_rowid();
            """,
            new
            {
                supplier.Name,
                supplier.ContactName,
                supplier.Phone,
                supplier.Email,
                supplier.Address,
                IsActive = supplier.IsActive ? 1 : 0,
                CreatedAtUtc = (supplier.CreatedAtUtc == default ? DateTime.UtcNow : supplier.CreatedAtUtc).ToUniversalTime().ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<long> RecordPurchaseAsync(Purchase purchase, IReadOnlyList<PurchaseItem> items, long? userId, CancellationToken cancellationToken = default)
    {
        if (purchase is null)
            throw new ValidationException("Purchase is required.");
        if (string.IsNullOrWhiteSpace(purchase.ReferenceNumber))
            throw new ValidationException("Purchase reference number is required.");
        if (items is null || items.Count == 0)
            throw new ValidationException("Purchase must contain at least one item.");

        long computedTotalCost = 0;
        foreach (var item in items)
        {
            if (item.QuantityMilli <= 0)
                throw new ValidationException("Purchase item quantity must be greater than zero.");
            if (item.UnitCostMinor < 0)
                throw new ValidationException("Purchase item unit cost cannot be negative.");
            if (item.TotalCostMinor < 0)
                throw new ValidationException("Purchase item total cost cannot be negative.");

            computedTotalCost += item.TotalCostMinor > 0
                ? item.TotalCostMinor
                : Quantity.MultiplyPriceByQuantity(item.UnitCostMinor, item.QuantityMilli);
        }

        if (purchase.TotalCostMinor < 0)
            throw new ValidationException("Purchase total cost cannot be negative.");

        var referenceNumber = purchase.ReferenceNumber.Trim();
        var invoiceNumber = $"INV-{referenceNumber}";
        var totalCost = purchase.TotalCostMinor > 0 ? purchase.TotalCostMinor : computedTotalCost;
        var nowUtc = DateTime.UtcNow;
        var now = nowUtc.ToString("O");
        var purchaseDateUtc = (purchase.PurchaseDateUtc == default ? nowUtc : purchase.PurchaseDateUtc).ToUniversalTime();
        var purchaseDateStr = purchaseDateUtc.ToString("O");
        var invoiceDateStr = purchaseDateUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var purchaseId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO Purchases (
                    ReferenceNumber, SupplierId, PurchaseDateUtc, TotalCostMinor, Notes,
                    Status, SupplierInvoiceNumber, PaidAmountMinor, PaymentStatus, CreatedAtUtc, UpdatedAtUtc
                ) VALUES (
                    @ReferenceNumber, @SupplierId, @PurchaseDateUtc, @TotalCostMinor, @Notes,
                    @Status, @SupplierInvoiceNumber, 0, @PaymentStatus, @CreatedAtUtc, @UpdatedAtUtc
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    ReferenceNumber = referenceNumber,
                    purchase.SupplierId,
                    PurchaseDateUtc = purchaseDateStr,
                    TotalCostMinor = totalCost,
                    purchase.Notes,
                    Status = (int)PurchaseOrderStatus.Received,
                    SupplierInvoiceNumber = invoiceNumber,
                    PaymentStatus = (int)SupplierPaymentStatus.Unpaid,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                },
                transaction: tx).ConfigureAwait(false);

            foreach (var item in items)
            {
                var lineTotal = item.TotalCostMinor > 0
                    ? item.TotalCostMinor
                    : Quantity.MultiplyPriceByQuantity(item.UnitCostMinor, item.QuantityMilli);

                await conn.ExecuteAsync(
                    """
                    INSERT INTO PurchaseItems (
                        PurchaseId, ProductId, QuantityMilli, ReceivedQuantityMilli,
                        UnitCostMinor, TotalCostMinor, BatchNumber, ManufacturingDate, ExpiryDate
                    ) VALUES (
                        @PurchaseId, @ProductId, @QuantityMilli, @ReceivedQuantityMilli,
                        @UnitCostMinor, @TotalCostMinor, @BatchNumber, @ManufacturingDate, @ExpiryDate
                    );
                    """,
                    new
                    {
                        PurchaseId = purchaseId,
                        item.ProductId,
                        item.QuantityMilli,
                        ReceivedQuantityMilli = item.QuantityMilli,
                        item.UnitCostMinor,
                        TotalCostMinor = lineTotal,
                        item.BatchNumber,
                        ManufacturingDate = item.ManufacturingDate?.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        ExpiryDate = item.ExpiryDate?.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    },
                    transaction: tx).ConfigureAwait(false);

                var batchNo = string.IsNullOrWhiteSpace(item.BatchNumber)
                    ? $"{referenceNumber}-{item.ProductId}"
                    : item.BatchNumber.Trim();

                var batchId = await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO StockBatches (
                        BatchNumber, ProductId, SupplierId, PurchaseId, PurchaseReference,
                        ReceivedQuantityMilli, RemainingQuantityMilli, UnitCostMinor,
                        ManufacturingDate, ExpiryDate, ReceivedAtUtc, Status
                    ) VALUES (
                        @BatchNumber, @ProductId, @SupplierId, @PurchaseId, @PurchaseReference,
                        @QuantityMilli, @QuantityMilli, @UnitCostMinor,
                        @ManufacturingDate, @ExpiryDate, @ReceivedAtUtc, 1
                    );
                    SELECT last_insert_rowid();
                    """,
                    new
                    {
                        BatchNumber = batchNo,
                        item.ProductId,
                        purchase.SupplierId,
                        PurchaseId = purchaseId,
                        PurchaseReference = referenceNumber,
                        item.QuantityMilli,
                        item.UnitCostMinor,
                        ManufacturingDate = item.ManufacturingDate?.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        ExpiryDate = item.ExpiryDate?.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        ReceivedAtUtc = now
                    },
                    transaction: tx).ConfigureAwait(false);

                await conn.ExecuteAsync(
                    """
                    INSERT INTO StockMovements (
                        ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor,
                        ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId
                    ) VALUES (
                        @ProductId, @BatchId, @MovementType, @QuantityMilli, @UnitCostMinor,
                        'Purchase', @ReferenceId, 'Purchase receipt', @CreatedAtUtc, @CreatedByUserId
                    );
                    """,
                    new
                    {
                        item.ProductId,
                        BatchId = batchId,
                        MovementType = (int)StockMovementType.PurchaseReceipt,
                        item.QuantityMilli,
                        item.UnitCostMinor,
                        ReferenceId = referenceNumber,
                        CreatedAtUtc = now,
                        CreatedByUserId = userId
                    },
                    transaction: tx).ConfigureAwait(false);
            }

            await conn.ExecuteAsync(
                """
                INSERT INTO SupplierInvoices (
                    InvoiceNumber, SupplierId, PurchaseId, GoodsReceiptId,
                    InvoiceDate, TotalAmountMinor, PaidAmountMinor, Status, CreatedAtUtc
                ) VALUES (
                    @InvoiceNumber, @SupplierId, @PurchaseId, NULL,
                    @InvoiceDate, @TotalAmountMinor, 0, @Status, @CreatedAtUtc
                );
                """,
                new
                {
                    InvoiceNumber = invoiceNumber,
                    purchase.SupplierId,
                    PurchaseId = purchaseId,
                    InvoiceDate = invoiceDateStr,
                    TotalAmountMinor = totalCost,
                    Status = (int)SupplierPaymentStatus.Unpaid,
                    CreatedAtUtc = now
                },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return purchaseId;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    private sealed class BatchRow
    {
        public long BatchId { get; set; }
        public string BatchNumber { get; set; } = string.Empty;
        public long ProductId { get; set; }
        public long? SupplierId { get; set; }
        public long? PurchaseId { get; set; }
        public string? PurchaseReference { get; set; }
        public long ReceivedQuantityMilli { get; set; }
        public long RemainingQuantityMilli { get; set; }
        public long UnitCostMinor { get; set; }
        public string? ManufacturingDate { get; set; }
        public string? ExpiryDate { get; set; }
        public string ReceivedAtUtc { get; set; } = string.Empty;
        public long Status { get; set; }
        public string? ProductName { get; set; }
        public string? Sku { get; set; }
        public string? SupplierName { get; set; }

        public StockBatch ToEntity() => new()
        {
            BatchId = BatchId,
            BatchNumber = BatchNumber,
            ProductId = ProductId,
            SupplierId = SupplierId,
            PurchaseId = PurchaseId,
            PurchaseReference = PurchaseReference,
            ReceivedQuantityMilli = ReceivedQuantityMilli,
            RemainingQuantityMilli = RemainingQuantityMilli,
            UnitCostMinor = UnitCostMinor,
            ManufacturingDate = string.IsNullOrEmpty(ManufacturingDate) ? null : DateTime.ParseExact(ManufacturingDate, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            ExpiryDate = string.IsNullOrEmpty(ExpiryDate) ? null : DateTime.ParseExact(ExpiryDate, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            ReceivedAtUtc = DateTime.Parse(ReceivedAtUtc, null, DateTimeStyles.RoundtripKind),
            Status = (BatchStatus)Status,
            ProductName = ProductName,
            Sku = Sku,
            SupplierName = SupplierName
        };
    }

    private sealed class SupplierRow
    {
        public long SupplierId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? ContactName { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Address { get; set; }
        public long IsActive { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;

        public Supplier ToEntity() => new()
        {
            SupplierId = SupplierId,
            Name = Name,
            ContactName = ContactName,
            Phone = Phone,
            Email = Email,
            Address = Address,
            IsActive = IsActive != 0,
            CreatedAtUtc = DateTime.Parse(CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        };
    }
}

public sealed class StockMovementRepository : IStockMovementRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public StockMovementRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<StockMovement>> GetByProductAsync(long productId, DateTime? fromUtc = null, DateTime? toUtc = null, int limit = 200, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<MovementRow>(
            """
            SELECT * FROM StockMovements
            WHERE ProductId = @ProductId
              AND (@FromUtc IS NULL OR CreatedAtUtc >= @FromUtc)
              AND (@ToUtc IS NULL OR CreatedAtUtc <= @ToUtc)
            ORDER BY MovementId DESC
            LIMIT @Limit;
            """,
            new
            {
                ProductId = productId,
                FromUtc = fromUtc?.ToUniversalTime().ToString("O"),
                ToUtc = toUtc?.ToUniversalTime().ToString("O"),
                Limit = limit
            }).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<IReadOnlyList<StockMovement>> GetByDateRangeAsync(DateTime fromUtc, DateTime toUtc, StockMovementType? movementType = null, int limit = 500, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<MovementRow>(
            """
            SELECT * FROM StockMovements
            WHERE CreatedAtUtc >= @FromUtc AND CreatedAtUtc <= @ToUtc
              AND (@MovementType IS NULL OR MovementType = @MovementType)
            ORDER BY MovementId DESC
            LIMIT @Limit;
            """,
            new
            {
                FromUtc = fromUtc.ToUniversalTime().ToString("O"),
                ToUtc = toUtc.ToUniversalTime().ToString("O"),
                MovementType = movementType.HasValue ? (int?)movementType.Value : null,
                Limit = limit
            }).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<long> AddAsync(StockMovement movement, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO StockMovements (
                ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor,
                ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId
            ) VALUES (
                @ProductId, @BatchId, @MovementType, @QuantityChangeMilli, @UnitCostMinor,
                @ReferenceType, @ReferenceId, @Reason, @CreatedAtUtc, @CreatedByUserId
            );
            SELECT last_insert_rowid();
            """,
            new
            {
                movement.ProductId,
                movement.BatchId,
                MovementType = (int)movement.MovementType,
                movement.QuantityChangeMilli,
                movement.UnitCostMinor,
                movement.ReferenceType,
                movement.ReferenceId,
                movement.Reason,
                CreatedAtUtc = (movement.CreatedAtUtc == default ? DateTime.UtcNow : movement.CreatedAtUtc).ToUniversalTime().ToString("O"),
                movement.CreatedByUserId
            }).ConfigureAwait(false);
    }

    private sealed class MovementRow
    {
        public long MovementId { get; set; }
        public long ProductId { get; set; }
        public long? BatchId { get; set; }
        public long MovementType { get; set; }
        public long QuantityChangeMilli { get; set; }
        public long UnitCostMinor { get; set; }
        public string? ReferenceType { get; set; }
        public string? ReferenceId { get; set; }
        public string? Reason { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;
        public long? CreatedByUserId { get; set; }

        public StockMovement ToEntity() => new()
        {
            MovementId = MovementId,
            ProductId = ProductId,
            BatchId = BatchId,
            MovementType = (StockMovementType)MovementType,
            QuantityChangeMilli = QuantityChangeMilli,
            UnitCostMinor = UnitCostMinor,
            ReferenceType = ReferenceType,
            ReferenceId = ReferenceId,
            Reason = Reason,
            CreatedAtUtc = DateTime.Parse(CreatedAtUtc, null, DateTimeStyles.RoundtripKind),
            CreatedByUserId = CreatedByUserId
        };
    }
}

using System.Globalization;
using Dapper;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed class PurchasingRepository : IPurchasingRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public PurchasingRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> CreatePurchaseOrderAsync(PurchaseOrder order, IReadOnlyList<PurchaseOrderItem> items, long? userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(order.ReferenceNumber))
            throw new ValidationException("PO reference number is required.");
        if (items.Count == 0)
            throw new ValidationException("Purchase order must contain at least one item.");

        var now = DateTime.UtcNow.ToString("O");
        var total = items.Sum(i => Quantity.MultiplyPriceByQuantity(i.UnitCostMinor, i.QuantityMilli));

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            // Draft PO does NOT increase stock until goods are received via ReceiveGoodsAsync (GRN).
            var poId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO Purchases (
                    ReferenceNumber, SupplierId, PurchaseDateUtc, TotalCostMinor, Notes,
                    Status, PaymentStatus, PaidAmountMinor, CreatedAtUtc, UpdatedAtUtc
                ) VALUES (
                    @Ref, @SupplierId, @PurchaseDateUtc, @Total, @Notes,
                    1, 1, 0, @Now, @Now
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    Ref = order.ReferenceNumber.Trim(),
                    order.SupplierId,
                    PurchaseDateUtc = (order.PurchaseDateUtc == default ? DateTime.UtcNow : order.PurchaseDateUtc).ToUniversalTime().ToString("O"),
                    Total = total,
                    order.Notes,
                    Now = now
                },
                transaction: tx).ConfigureAwait(false);

            foreach (var item in items)
            {
                if (item.QuantityMilli <= 0)
                    throw new ValidationException("PO line quantity must be greater than zero.");
                if (item.UnitCostMinor < 0)
                    throw new ValidationException("PO unit cost cannot be negative.");

                var lineTotal = Quantity.MultiplyPriceByQuantity(item.UnitCostMinor, item.QuantityMilli);
                await conn.ExecuteAsync(
                    """
                    INSERT INTO PurchaseItems (
                        PurchaseId, ProductId, QuantityMilli, ReceivedQuantityMilli,
                        UnitCostMinor, TotalCostMinor, BatchNumber, ExpiryDate
                    ) VALUES (
                        @PurchaseId, @ProductId, @Qty, 0, @Cost, @Total, @BatchNo, @ExpiryDate
                    );
                    """,
                    new
                    {
                        PurchaseId = poId,
                        item.ProductId,
                        Qty = item.QuantityMilli,
                        Cost = item.UnitCostMinor,
                        Total = lineTotal,
                        BatchNo = string.IsNullOrWhiteSpace(item.BatchNumber) ? null : item.BatchNumber.Trim(),
                        ExpiryDate = item.ExpiryDate?.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    },
                    transaction: tx).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            order.PurchaseId = poId;
            order.TotalCostMinor = total;
            order.Status = PurchaseOrderStatus.Draft;
            return poId;
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw new DuplicateKeyException($"PO reference '{order.ReferenceNumber}' already exists.", ex);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task ApprovePurchaseOrderAsync(long purchaseId, long approvedByUserId, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var updated = await conn.ExecuteAsync(
            """
            UPDATE Purchases
            SET Status = 2, ApprovedByUserId = @UserId, ApprovedAtUtc = @Now, UpdatedAtUtc = @Now
            WHERE PurchaseId = @Id AND Status = 1;
            """,
            new { Id = purchaseId, UserId = approvedByUserId, Now = now }).ConfigureAwait(false);
        if (updated == 0)
            throw new DomainException("Only Draft purchase orders can be approved.");
    }

    public async Task CancelPurchaseOrderAsync(long purchaseId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var updated = await conn.ExecuteAsync(
            """
            UPDATE Purchases SET Status = 5, UpdatedAtUtc = @Now
            WHERE PurchaseId = @Id AND Status IN (1, 2);
            """,
            new { Id = purchaseId, Now = DateTime.UtcNow.ToString("O") }).ConfigureAwait(false);
        if (updated == 0)
            throw new DomainException("Only Draft or Approved purchase orders without receipts can be cancelled.");
    }

    public async Task<IReadOnlyList<PurchaseOrder>> GetPurchaseOrdersAsync(PurchaseOrderStatus? status = null, int limit = 100, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT p.*, s.Name AS SupplierName
            FROM Purchases p
            LEFT JOIN Suppliers s ON s.SupplierId = p.SupplierId
            WHERE (@Status IS NULL OR p.Status = @Status)
            ORDER BY p.PurchaseId DESC
            LIMIT @Limit;
            """,
            new { Status = status.HasValue ? (int?)status.Value : null, Limit = limit }).ConfigureAwait(false);

        return rows.Select(MapOrder).ToList();
    }

    public async Task<PurchaseOrder?> GetPurchaseOrderByIdAsync(long purchaseId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<dynamic>(
            """
            SELECT p.*, s.Name AS SupplierName
            FROM Purchases p
            LEFT JOIN Suppliers s ON s.SupplierId = p.SupplierId
            WHERE p.PurchaseId = @Id;
            """,
            new { Id = purchaseId }).ConfigureAwait(false);
        if (row is null) return null;

        var order = MapOrder(row);
        var items = await conn.QueryAsync<dynamic>(
            """
            SELECT pi.*, pr.ProductName, pr.Sku
            FROM PurchaseItems pi
            INNER JOIN Products pr ON pr.ProductId = pi.ProductId
            WHERE pi.PurchaseId = @Id
            ORDER BY pi.PurchaseItemId;
            """,
            new { Id = purchaseId }).ConfigureAwait(false);

        order.Items = items.Select(i => new PurchaseOrderItem
        {
            PurchaseItemId = (long)i.PurchaseItemId,
            PurchaseId = (long)i.PurchaseId,
            ProductId = (long)i.ProductId,
            ProductName = (string?)i.ProductName,
            Sku = (string?)i.Sku,
            QuantityMilli = (long)i.QuantityMilli,
            ReceivedQuantityMilli = (long)i.ReceivedQuantityMilli,
            UnitCostMinor = (long)i.UnitCostMinor,
            TotalCostMinor = (long)i.TotalCostMinor,
            BatchNumber = (string?)i.BatchNumber,
            ExpiryDate = string.IsNullOrEmpty((string?)i.ExpiryDate) ? null : DateTime.ParseExact((string)i.ExpiryDate, "yyyy-MM-dd", CultureInfo.InvariantCulture)
        }).ToList();

        return order;
    }

    public async Task<long> ReceiveGoodsAsync(
        long purchaseId,
        string? supplierInvoiceNumber,
        IReadOnlyList<GoodsReceiptItemInput> items,
        long? userId,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (items is null || items.Count == 0)
            throw new ValidationException("At least one item must be received.");
        foreach (var item in items)
        {
            if (item.ReceivedQuantityMilli <= 0)
                throw new ValidationException("Received quantity must be greater than zero.");
            if (item.UnitCostMinor < 0)
                throw new ValidationException("Unit cost cannot be negative.");
        }

        var now = DateTime.UtcNow;
        var nowStr = now.ToString("O");
        var dateStr = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var po = await conn.QuerySingleOrDefaultAsync<dynamic>(
                "SELECT * FROM Purchases WHERE PurchaseId = @Id;",
                new { Id = purchaseId },
                transaction: tx).ConfigureAwait(false)
                ?? throw new EntityNotFoundException("PurchaseOrder", purchaseId);

            var status = (PurchaseOrderStatus)(long)po.Status;
            if (status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.PartiallyReceived))
                throw new DomainException("Goods can only be received for Approved or Partially Received purchase orders.");

            long? supplierId = (long?)po.SupplierId;
            string poRef = (string)po.ReferenceNumber;
            var grnNumber = $"GRN-{now:yyyyMMddHHmmss}-{Random.Shared.Next(100, 999)}";
            long receiptTotal = 0;

            var grnId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO GoodsReceipts (
                    GrnNumber, PurchaseId, SupplierId, SupplierInvoiceNumber,
                    ReceivedDateUtc, TotalCostMinor, ReceivedByUserId, Notes, Status
                ) VALUES (
                    @GrnNo, @PoId, @SupId, @InvNo, @Now, 0, @UserId, @Notes, 1
                );
                SELECT last_insert_rowid();
                """,
                new { GrnNo = grnNumber, PoId = purchaseId, SupId = supplierId, InvNo = supplierInvoiceNumber, Now = nowStr, UserId = userId, Notes = notes },
                transaction: tx).ConfigureAwait(false);

            var mainLocationId = await conn.ExecuteScalarAsync<long?>(
                "SELECT LocationId FROM StockLocations WHERE Name = 'Main Store' LIMIT 1;",
                transaction: tx).ConfigureAwait(false);

            foreach (var input in items)
            {
                if (input.ReceivedQuantityMilli <= 0)
                    throw new ValidationException("Received quantity must be greater than zero.");
                if (input.UnitCostMinor < 0)
                    throw new ValidationException("Unit cost cannot be negative.");

                var poItem = await conn.QuerySingleOrDefaultAsync<dynamic>(
                    "SELECT * FROM PurchaseItems WHERE PurchaseItemId = @ItemId AND PurchaseId = @PoId;",
                    new { ItemId = input.PurchaseItemId, PoId = purchaseId },
                    transaction: tx).ConfigureAwait(false)
                    ?? throw new EntityNotFoundException("PurchaseItem", input.PurchaseItemId);

                var ordered = (long)poItem.QuantityMilli;
                var prevReceived = (long)poItem.ReceivedQuantityMilli;
                if (prevReceived + input.ReceivedQuantityMilli > ordered)
                    throw new ValidationException($"Cannot receive {Quantity.Format(input.ReceivedQuantityMilli)}; remaining ordered quantity is {Quantity.Format(Math.Max(0L, ordered - prevReceived))}.");

                var lineTotal = Quantity.MultiplyPriceByQuantity(input.UnitCostMinor, input.ReceivedQuantityMilli);
                receiptTotal += lineTotal;

                var batchNo = string.IsNullOrWhiteSpace(input.BatchNumber)
                    ? $"{poRef}-{input.ProductId}-{now:HHmmss}"
                    : input.BatchNumber.Trim();
                var expiryStr = input.ExpiryDate?.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                var batchId = await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO StockBatches (
                        BatchNumber, ProductId, SupplierId, PurchaseId, PurchaseReference,
                        ReceivedQuantityMilli, RemainingQuantityMilli, UnitCostMinor,
                        ExpiryDate, ReceivedAtUtc, Status, LocationId
                    ) VALUES (
                        @BatchNo, @ProductId, @SupId, @PoId, @PoRef,
                        @Qty, @Qty, @Cost, @Expiry, @Now, 1, @LocId
                    );
                    SELECT last_insert_rowid();
                    """,
                    new
                    {
                        BatchNo = batchNo,
                        input.ProductId,
                        SupId = supplierId,
                        PoId = purchaseId,
                        PoRef = poRef,
                        Qty = input.ReceivedQuantityMilli,
                        Cost = input.UnitCostMinor,
                        Expiry = expiryStr,
                        Now = nowStr,
                        LocId = mainLocationId
                    },
                    transaction: tx).ConfigureAwait(false);

                await conn.ExecuteAsync(
                    """
                    INSERT INTO GoodsReceiptItems (
                        GoodsReceiptId, PurchaseItemId, ProductId, BatchId,
                        ReceivedQuantityMilli, UnitCostMinor, TotalCostMinor, BatchNumber, ExpiryDate
                    ) VALUES (
                        @GrnId, @PoItemId, @ProductId, @BatchId,
                        @Qty, @Cost, @Total, @BatchNo, @Expiry
                    );
                    """,
                    new
                    {
                        GrnId = grnId,
                        PoItemId = input.PurchaseItemId,
                        input.ProductId,
                        BatchId = batchId,
                        Qty = input.ReceivedQuantityMilli,
                        Cost = input.UnitCostMinor,
                        Total = lineTotal,
                        BatchNo = batchNo,
                        Expiry = expiryStr
                    },
                    transaction: tx).ConfigureAwait(false);

                await conn.ExecuteAsync(
                    """
                    INSERT INTO StockMovements (
                        ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor,
                        ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId
                    ) VALUES (
                        @ProductId, @BatchId, @Type, @Qty, @Cost,
                        'GoodsReceipt', @RefId, 'GRN stock received', @Now, @UserId
                    );
                    """,
                    new
                    {
                        input.ProductId,
                        BatchId = batchId,
                        Type = (int)StockMovementType.PurchaseReceipt,
                        Qty = input.ReceivedQuantityMilli,
                        Cost = input.UnitCostMinor,
                        RefId = grnNumber,
                        Now = nowStr,
                        UserId = userId
                    },
                    transaction: tx).ConfigureAwait(false);

                await conn.ExecuteAsync(
                    "UPDATE PurchaseItems SET ReceivedQuantityMilli = ReceivedQuantityMilli + @Qty WHERE PurchaseItemId = @Id;",
                    new { Qty = input.ReceivedQuantityMilli, Id = input.PurchaseItemId },
                    transaction: tx).ConfigureAwait(false);
            }

            await conn.ExecuteAsync("UPDATE GoodsReceipts SET TotalCostMinor = @Total WHERE GoodsReceiptId = @Id;", new { Total = receiptTotal, Id = grnId }, transaction: tx).ConfigureAwait(false);

            // Create supplier invoice payable for the received goods only
            var invNo = string.IsNullOrWhiteSpace(supplierInvoiceNumber) ? $"INV-{grnNumber}" : supplierInvoiceNumber.Trim();
            await conn.ExecuteAsync(
                """
                INSERT INTO SupplierInvoices (
                    InvoiceNumber, SupplierId, PurchaseId, GoodsReceiptId,
                    InvoiceDate, TotalAmountMinor, PaidAmountMinor, Status, CreatedAtUtc
                ) VALUES (
                    @InvNo, @SupId, @PoId, @GrnId, @InvDate, @Total, 0, 1, @Now
                );
                """,
                new { InvNo = invNo, SupId = supplierId, PoId = purchaseId, GrnId = grnId, InvDate = dateStr, Total = receiptTotal, Now = nowStr },
                transaction: tx).ConfigureAwait(false);

            // Determine whether PO is PartiallyReceived or fully Received
            var pendingLines = await conn.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM PurchaseItems WHERE PurchaseId = @PoId AND ReceivedQuantityMilli < QuantityMilli;",
                new { PoId = purchaseId },
                transaction: tx).ConfigureAwait(false);

            var newPoStatus = pendingLines == 0 ? (int)PurchaseOrderStatus.Received : (int)PurchaseOrderStatus.PartiallyReceived;
            await conn.ExecuteAsync(
                "UPDATE Purchases SET Status = @Status, SupplierInvoiceNumber = COALESCE(@InvNo, SupplierInvoiceNumber), UpdatedAtUtc = @Now WHERE PurchaseId = @PoId;",
                new { Status = newPoStatus, InvNo = invNo, Now = nowStr, PoId = purchaseId },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return grnId;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task ReverseGoodsReceiptAsync(long goodsReceiptId, string reason, long userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ValidationException("Void reason is required.");

        var trimmedReason = reason.Trim();
        var nowStr = DateTime.UtcNow.ToString("O");

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var grn = await conn.QuerySingleOrDefaultAsync<dynamic>(
                "SELECT * FROM GoodsReceipts WHERE GoodsReceiptId = @Id;",
                new { Id = goodsReceiptId },
                transaction: tx).ConfigureAwait(false)
                ?? throw new EntityNotFoundException("GoodsReceipt", goodsReceiptId);

            if ((long)grn.Status != 1)
                throw new DomainException("Goods receipt has already been voided.");

            long purchaseId = (long)grn.PurchaseId;
            string grnNumber = (string)grn.GrnNumber;

            var invoices = (await conn.QueryAsync<dynamic>(
                "SELECT InvoiceId, PaidAmountMinor FROM SupplierInvoices WHERE GoodsReceiptId = @GrnId;",
                new { GrnId = goodsReceiptId },
                transaction: tx).ConfigureAwait(false)).ToList();

            foreach (var inv in invoices)
            {
                if ((long)inv.PaidAmountMinor != 0)
                    throw new DomainException("Cannot void a goods receipt whose supplier invoice has payments recorded.");
            }

            var grnItems = (await conn.QueryAsync<dynamic>(
                "SELECT * FROM GoodsReceiptItems WHERE GoodsReceiptId = @GrnId;",
                new { GrnId = goodsReceiptId },
                transaction: tx).ConfigureAwait(false)).ToList();

            foreach (var item in grnItems)
            {
                long? batchId = (long?)item.BatchId;
                if (batchId.HasValue)
                {
                    var batch = await conn.QuerySingleOrDefaultAsync<dynamic>(
                        "SELECT BatchId, ReceivedQuantityMilli, RemainingQuantityMilli FROM StockBatches WHERE BatchId = @BatchId;",
                        new { BatchId = batchId.Value },
                        transaction: tx).ConfigureAwait(false)
                        ?? throw new EntityNotFoundException("StockBatch", batchId.Value);

                    if ((long)batch.RemainingQuantityMilli != (long)batch.ReceivedQuantityMilli ||
                        (long)batch.RemainingQuantityMilli != (long)item.ReceivedQuantityMilli)
                    {
                        throw new DomainException("Cannot void goods receipt because stock from one or more batches has already been sold, adjusted, or transferred.");
                    }
                }
            }

            foreach (var item in grnItems)
            {
                long receivedQty = (long)item.ReceivedQuantityMilli;
                long unitCost = (long)item.UnitCostMinor;
                long productId = (long)item.ProductId;
                long? batchId = (long?)item.BatchId;
                long? purchaseItemId = (long?)item.PurchaseItemId;

                if (batchId.HasValue)
                {
                    await conn.ExecuteAsync(
                        """
                        UPDATE StockBatches
                        SET RemainingQuantityMilli = 0,
                            Status = 4
                        WHERE BatchId = @BatchId;
                        """,
                        new { BatchId = batchId.Value },
                        transaction: tx).ConfigureAwait(false);

                    await conn.ExecuteAsync(
                        """
                        INSERT INTO StockMovements (
                            ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor,
                            ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId
                        ) VALUES (
                            @ProductId, @BatchId, @Type, @Qty, @Cost,
                            'GrnVoid', @RefId, @Reason, @Now, @UserId
                        );
                        """,
                        new
                        {
                            ProductId = productId,
                            BatchId = batchId.Value,
                            Type = (int)StockMovementType.ManualAdjustment,
                            Qty = -receivedQty,
                            Cost = unitCost,
                            RefId = grnNumber,
                            Reason = $"GRN void: {trimmedReason}",
                            Now = nowStr,
                            UserId = userId
                        },
                        transaction: tx).ConfigureAwait(false);
                }

                if (purchaseItemId.HasValue)
                {
                    await conn.ExecuteAsync(
                        "UPDATE PurchaseItems SET ReceivedQuantityMilli = MAX(0, ReceivedQuantityMilli - @Qty) WHERE PurchaseItemId = @Id;",
                        new { Qty = receivedQty, Id = purchaseItemId.Value },
                        transaction: tx).ConfigureAwait(false);
                }
            }

            var totalReceived = await conn.ExecuteScalarAsync<long>(
                "SELECT COALESCE(SUM(ReceivedQuantityMilli), 0) FROM PurchaseItems WHERE PurchaseId = @PoId;",
                new { PoId = purchaseId },
                transaction: tx).ConfigureAwait(false);

            var newPoStatus = totalReceived == 0
                ? (int)PurchaseOrderStatus.Approved
                : (int)PurchaseOrderStatus.PartiallyReceived;

            await conn.ExecuteAsync(
                "UPDATE Purchases SET Status = @Status, UpdatedAtUtc = @Now WHERE PurchaseId = @PoId;",
                new { Status = newPoStatus, Now = nowStr, PoId = purchaseId },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                "UPDATE SupplierInvoices SET TotalAmountMinor = 0, Status = @Status WHERE GoodsReceiptId = @GrnId;",
                new { Status = (int)SupplierPaymentStatus.Paid, GrnId = goodsReceiptId },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                """
                UPDATE GoodsReceipts
                SET Status = 2,
                    VoidedAtUtc = @Now,
                    VoidedByUserId = @UserId,
                    VoidReason = @Reason
                WHERE GoodsReceiptId = @Id;
                """,
                new { Now = nowStr, UserId = userId, Reason = trimmedReason, Id = goodsReceiptId },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<SupplierInvoice>> GetSupplierInvoicesAsync(long? supplierId = null, bool unpaidOnly = false, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT si.*, s.Name AS SupplierName
            FROM SupplierInvoices si
            LEFT JOIN Suppliers s ON s.SupplierId = si.SupplierId
            WHERE (@SupId IS NULL OR si.SupplierId = @SupId)
              AND (@UnpaidOnly = 0 OR si.Status <> 3)
            ORDER BY si.InvoiceId DESC;
            """,
            new { SupId = supplierId, UnpaidOnly = unpaidOnly ? 1 : 0 }).ConfigureAwait(false);

        return rows.Select(r => new SupplierInvoice
        {
            InvoiceId = (long)r.InvoiceId,
            InvoiceNumber = (string)r.InvoiceNumber,
            SupplierId = (long?)r.SupplierId,
            SupplierName = (string?)r.SupplierName,
            PurchaseId = (long?)r.PurchaseId,
            GoodsReceiptId = (long?)r.GoodsReceiptId,
            InvoiceDate = (string)r.InvoiceDate,
            DueDate = (string?)r.DueDate,
            TotalAmountMinor = (long)r.TotalAmountMinor,
            PaidAmountMinor = (long)r.PaidAmountMinor,
            Status = (SupplierPaymentStatus)(long)r.Status,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task<long> GetSupplierOutstandingBalanceAsync(long supplierId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            "SELECT COALESCE(SUM(MAX(0, TotalAmountMinor - PaidAmountMinor)), 0) FROM SupplierInvoices WHERE SupplierId = @SupId;",
            new { SupId = supplierId }).ConfigureAwait(false);
    }

    public async Task<long> RecordSupplierPaymentAsync(
        long invoiceId,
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
            var inv = await conn.QuerySingleOrDefaultAsync<dynamic>(
                "SELECT * FROM SupplierInvoices WHERE InvoiceId = @Id;",
                new { Id = invoiceId },
                transaction: tx).ConfigureAwait(false)
                ?? throw new EntityNotFoundException("SupplierInvoice", invoiceId);

            var total = (long)inv.TotalAmountMinor;
            var paid = (long)inv.PaidAmountMinor;
            var due = total - paid;
            if (amountMinor > due)
                throw new ValidationException($"Payment exceeds invoice balance due ({Money.Format(Math.Max(0L, due))}).");

            var newPaid = paid + amountMinor;
            var newStatus = newPaid >= total ? (int)SupplierPaymentStatus.Paid : (int)SupplierPaymentStatus.Partial;

            await conn.ExecuteAsync(
                "UPDATE SupplierInvoices SET PaidAmountMinor = @Paid, Status = @Status WHERE InvoiceId = @Id;",
                new { Paid = newPaid, Status = newStatus, Id = invoiceId },
                transaction: tx).ConfigureAwait(false);

            long? purchaseId = (long?)inv.PurchaseId;
            if (purchaseId.HasValue)
            {
                var poRow = await conn.QuerySingleOrDefaultAsync<dynamic>(
                    "SELECT PaidAmountMinor, TotalCostMinor FROM Purchases WHERE PurchaseId = @PoId;",
                    new { PoId = purchaseId.Value },
                    transaction: tx).ConfigureAwait(false);
                if (poRow is not null)
                {
                    var poNewPaid = (long)poRow.PaidAmountMinor + amountMinor;
                    var poTotal = (long)poRow.TotalCostMinor;
                    var poPayStatus = poNewPaid <= 0
                        ? (int)SupplierPaymentStatus.Unpaid
                        : poNewPaid >= poTotal
                            ? (int)SupplierPaymentStatus.Paid
                            : (int)SupplierPaymentStatus.Partial;

                    await conn.ExecuteAsync(
                        """
                        UPDATE Purchases
                        SET PaidAmountMinor = @Paid,
                            PaymentStatus = @PayStatus,
                            UpdatedAtUtc = @Now
                        WHERE PurchaseId = @PoId;
                        """,
                        new { Paid = poNewPaid, PayStatus = poPayStatus, Now = now, PoId = purchaseId.Value },
                        transaction: tx).ConfigureAwait(false);
                }
            }

            var payId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO SupplierPayments (
                    SupplierId, InvoiceId, AmountMinor, PaymentMethod, Reference, Notes, PaidByUserId, CashSessionId, PaidAtUtc
                ) VALUES (
                    @SupId, @InvId, @Amount, @Method, @Ref, @Notes, @UserId, @SessionId, @Now
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    SupId = (long?)inv.SupplierId,
                    InvId = invoiceId,
                    Amount = amountMinor,
                    Method = (int)method,
                    Ref = reference,
                    Notes = notes,
                    UserId = userId,
                    SessionId = method == PaymentMethod.Cash ? cashSessionId : null,
                    Now = now
                },
                transaction: tx).ConfigureAwait(false);

            // Physical cash payment reduces drawer; bank/card hits bank account.
            var acctType = method == PaymentMethod.Cash ? 1 : 2;
            var acctId = await conn.ExecuteScalarAsync<long?>(
                "SELECT AccountId FROM FinancialAccounts WHERE AccountType = @Type AND IsActive = 1 ORDER BY AccountId LIMIT 1;",
                new { Type = acctType },
                transaction: tx).ConfigureAwait(false);

            if (!acctId.HasValue)
                throw new DomainException($"No active financial account found for payment method '{method}'.");

            await conn.ExecuteAsync(
                """
                INSERT INTO CashMovements (
                    CashSessionId, AccountId, MovementType, AmountMinor,
                    ReferenceType, ReferenceId, Reason, CreatedByUserId, CreatedAtUtc
                ) VALUES (
                    @SessionId, @AcctId, @MoveType, @Amount,
                    'SupplierPayment', @RefId, @Reason, @UserId, @Now
                );
                """,
                new
                {
                    SessionId = method == PaymentMethod.Cash ? cashSessionId : null,
                    AcctId = acctId.Value,
                    MoveType = (int)CashMovementType.SupplierPayment,
                    Amount = -amountMinor,
                    RefId = (string)inv.InvoiceNumber,
                    Reason = notes ?? $"Supplier payment ({method})",
                    UserId = userId,
                    Now = now
                },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return payId;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<ReorderSuggestion>> GetReorderSuggestionsAsync(DateTime todayLocal, CancellationToken cancellationToken = default)
    {
        var today = todayLocal.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT p.ProductId, p.Sku, p.ProductName, u.Code AS UnitCode,
                   p.ReorderLevelMilli, p.CostPriceMinor,
                   COALESCE(SUM(CASE WHEN b.Status = 1 AND b.RemainingQuantityMilli > 0 AND (b.ExpiryDate IS NULL OR b.ExpiryDate >= @Today)
                                     THEN b.RemainingQuantityMilli ELSE 0 END), 0) AS Available
            FROM Products p
            INNER JOIN Units u ON u.UnitId = p.UnitId
            LEFT JOIN StockBatches b ON b.ProductId = p.ProductId
            WHERE p.IsActive = 1 AND p.ReorderLevelMilli > 0
            GROUP BY p.ProductId, p.Sku, p.ProductName, u.Code, p.ReorderLevelMilli, p.CostPriceMinor
            HAVING Available <= p.ReorderLevelMilli
            ORDER BY (p.ReorderLevelMilli - Available) DESC, p.ProductName COLLATE NOCASE;
            """,
            new { Today = today }).ConfigureAwait(false);

        return rows.Select(r =>
        {
            var avail = (long)r.Available;
            var reorder = (long)r.ReorderLevelMilli;
            var suggested = Math.Max(reorder, (reorder * 2) - avail);
            return new ReorderSuggestion(
                (long)r.ProductId,
                (string)r.Sku,
                (string)r.ProductName,
                (string)r.UnitCode,
                avail,
                reorder,
                suggested,
                (long)r.CostPriceMinor);
        }).ToList();
    }

    private static PurchaseOrder MapOrder(dynamic r) => new()
    {
        PurchaseId = (long)r.PurchaseId,
        ReferenceNumber = (string)r.ReferenceNumber,
        SupplierId = (long?)r.SupplierId,
        SupplierName = (string?)r.SupplierName,
        PurchaseDateUtc = DateTime.Parse((string)r.PurchaseDateUtc, null, DateTimeStyles.RoundtripKind),
        TotalCostMinor = (long)r.TotalCostMinor,
        Notes = (string?)r.Notes,
        Status = (PurchaseOrderStatus)(long)r.Status,
        ApprovedByUserId = (long?)r.ApprovedByUserId,
        ApprovedAtUtc = string.IsNullOrEmpty((string?)r.ApprovedAtUtc) ? null : DateTime.Parse((string)r.ApprovedAtUtc, null, DateTimeStyles.RoundtripKind),
        SupplierInvoiceNumber = (string?)r.SupplierInvoiceNumber,
        PaidAmountMinor = (long)r.PaidAmountMinor,
        PaymentStatus = (SupplierPaymentStatus)(long)r.PaymentStatus,
        CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
    };
}

public sealed class StockControlRepository : IStockControlRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public StockControlRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<StockLocation>> GetLocationsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>("SELECT * FROM StockLocations WHERE IsActive = 1 ORDER BY LocationId;").ConfigureAwait(false);
        return rows.Select(r => new StockLocation
        {
            LocationId = (long)r.LocationId,
            Name = (string)r.Name,
            Description = (string?)r.Description,
            IsActive = (long)r.IsActive != 0
        }).ToList();
    }

    public async Task<long> CreateStockCountAsync(long locationId, long? userId, string? notes = null, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var countNo = $"CNT-{now:yyyyMMddHHmmss}-{Random.Shared.Next(100, 999)}";
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO StockCounts (CountNumber, LocationId, Status, Notes, CreatedByUserId, CreatedAtUtc)
            VALUES (@No, @LocId, 1, @Notes, @Uid, @Now);
            SELECT last_insert_rowid();
            """,
            new { No = countNo, LocId = locationId, Notes = notes, Uid = userId, Now = now.ToString("O") }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<StockCount>> GetStockCountsAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT sc.*, l.Name AS LocationName
            FROM StockCounts sc
            INNER JOIN StockLocations l ON l.LocationId = sc.LocationId
            ORDER BY sc.StockCountId DESC
            LIMIT @Limit;
            """,
            new { Limit = limit }).ConfigureAwait(false);
        return rows.Select(r => new StockCount
        {
            StockCountId = (long)r.StockCountId,
            CountNumber = (string)r.CountNumber,
            LocationId = (long)r.LocationId,
            LocationName = (string?)r.LocationName,
            Status = (StockCountStatus)(long)r.Status,
            Notes = (string?)r.Notes,
            CreatedByUserId = (long?)r.CreatedByUserId,
            ReconciledByUserId = (long?)r.ReconciledByUserId,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind),
            ReconciledAtUtc = string.IsNullOrEmpty((string?)r.ReconciledAtUtc) ? null : DateTime.Parse((string)r.ReconciledAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task<StockCount?> GetStockCountByIdAsync(long stockCountId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<dynamic>(
            """
            SELECT sc.*, l.Name AS LocationName
            FROM StockCounts sc
            INNER JOIN StockLocations l ON l.LocationId = sc.LocationId
            WHERE sc.StockCountId = @Id;
            """,
            new { Id = stockCountId }).ConfigureAwait(false);
        if (row is null) return null;

        var count = new StockCount
        {
            StockCountId = (long)row.StockCountId,
            CountNumber = (string)row.CountNumber,
            LocationId = (long)row.LocationId,
            LocationName = (string?)row.LocationName,
            Status = (StockCountStatus)(long)row.Status,
            Notes = (string?)row.Notes,
            CreatedAtUtc = DateTime.Parse((string)row.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        };

        var items = await conn.QueryAsync<dynamic>(
            """
            SELECT sci.*, p.ProductName, b.BatchNumber
            FROM StockCountItems sci
            INNER JOIN Products p ON p.ProductId = sci.ProductId
            INNER JOIN StockBatches b ON b.BatchId = sci.BatchId
            WHERE sci.StockCountId = @Id;
            """,
            new { Id = stockCountId }).ConfigureAwait(false);

        count.Items = items.Select(i => new StockCountItem
        {
            StockCountItemId = (long)i.StockCountItemId,
            StockCountId = (long)i.StockCountId,
            ProductId = (long)i.ProductId,
            ProductName = (string?)i.ProductName,
            BatchId = (long)i.BatchId,
            BatchNumber = (string?)i.BatchNumber,
            SystemQuantityMilli = (long)i.SystemQuantityMilli,
            CountedQuantityMilli = (long)i.CountedQuantityMilli,
            VarianceQuantityMilli = (long)i.VarianceQuantityMilli,
            Reason = (string?)i.Reason
        }).ToList();

        return count;
    }

    public async Task UpsertCountItemAsync(long stockCountId, long batchId, long countedQuantityMilli, string? reason = null, CancellationToken cancellationToken = default)
    {
        if (countedQuantityMilli < 0)
            throw new ValidationException("Counted quantity cannot be negative.");

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var countStatus = await conn.ExecuteScalarAsync<long?>(
                "SELECT Status FROM StockCounts WHERE StockCountId = @Id;",
                new { Id = stockCountId },
                transaction: tx).ConfigureAwait(false);
            if (!countStatus.HasValue || countStatus.Value != (long)StockCountStatus.Open)
                throw new DomainException("Stock count is not Open.");

            var batch = await conn.QuerySingleOrDefaultAsync<dynamic>(
                "SELECT ProductId, RemainingQuantityMilli FROM StockBatches WHERE BatchId = @Id;",
                new { Id = batchId },
                transaction: tx).ConfigureAwait(false)
                ?? throw new EntityNotFoundException("StockBatch", batchId);

            var sysQty = (long)batch.RemainingQuantityMilli;
            var variance = countedQuantityMilli - sysQty;

            var existingId = await conn.ExecuteScalarAsync<long?>(
                "SELECT StockCountItemId FROM StockCountItems WHERE StockCountId = @Cid AND BatchId = @Bid;",
                new { Cid = stockCountId, Bid = batchId },
                transaction: tx).ConfigureAwait(false);

            if (existingId.HasValue)
            {
                await conn.ExecuteAsync(
                    """
                    UPDATE StockCountItems
                    SET SystemQuantityMilli = @Sys, CountedQuantityMilli = @Cnt, VarianceQuantityMilli = @Var, Reason = @Reason
                    WHERE StockCountItemId = @Id;
                    """,
                    new { Id = existingId.Value, Sys = sysQty, Cnt = countedQuantityMilli, Var = variance, Reason = reason },
                    transaction: tx).ConfigureAwait(false);
            }
            else
            {
                await conn.ExecuteAsync(
                    """
                    INSERT INTO StockCountItems (StockCountId, ProductId, BatchId, SystemQuantityMilli, CountedQuantityMilli, VarianceQuantityMilli, Reason)
                    VALUES (@Cid, @Pid, @Bid, @Sys, @Cnt, @Var, @Reason);
                    """,
                    new { Cid = stockCountId, Pid = (long)batch.ProductId, Bid = batchId, Sys = sysQty, Cnt = countedQuantityMilli, Var = variance, Reason = reason },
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

    public async Task ReconcileStockCountAsync(long stockCountId, long userId, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var count = await conn.QuerySingleOrDefaultAsync<dynamic>(
                "SELECT * FROM StockCounts WHERE StockCountId = @Id;",
                new { Id = stockCountId },
                transaction: tx).ConfigureAwait(false)
                ?? throw new EntityNotFoundException("StockCount", stockCountId);

            if ((long)count.Status != (long)StockCountStatus.Open)
                throw new DomainException("Only Open stock counts can be reconciled.");

            var items = (await conn.QueryAsync<dynamic>(
                "SELECT * FROM StockCountItems WHERE StockCountId = @Id;",
                new { Id = stockCountId },
                transaction: tx).ConfigureAwait(false)).ToList();

            foreach (var it in items)
            {
                var batchId = (long)it.BatchId;
                var batch = await conn.QuerySingleOrDefaultAsync<dynamic>(
                    "SELECT UnitCostMinor, RemainingQuantityMilli FROM StockBatches WHERE BatchId = @Id;",
                    new { Id = batchId },
                    transaction: tx).ConfigureAwait(false)
                    ?? throw new EntityNotFoundException("StockBatch", batchId);

                if ((long)batch.RemainingQuantityMilli != (long)it.SystemQuantityMilli)
                    throw new DomainException("Batch quantity changed since count was recorded; refresh count before reconciling.");

                var variance = (long)it.VarianceQuantityMilli;
                if (variance == 0) continue;

                var productId = (long)it.ProductId;
                var unitCost = (long)batch.UnitCostMinor;
                var newQty = (long)it.CountedQuantityMilli;

                await conn.ExecuteAsync(
                    """
                    UPDATE StockBatches
                    SET RemainingQuantityMilli = @NewQty,
                        Status = CASE WHEN Status = 2 THEN 2 WHEN Status = 3 THEN 3 WHEN @NewQty <= 0 THEN 4 ELSE 1 END
                    WHERE BatchId = @Id;
                    """,
                    new { Id = batchId, NewQty = newQty },
                    transaction: tx).ConfigureAwait(false);

                await conn.ExecuteAsync(
                    """
                    INSERT INTO StockMovements (
                        ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor,
                        ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId
                    ) VALUES (
                        @Pid, @Bid, 7, @Delta, @Cost, 'StockCount', @Ref, @Reason, @Now, @Uid
                    );
                    """,
                    new
                    {
                        Pid = productId,
                        Bid = batchId,
                        Delta = variance,
                        Cost = unitCost,
                        Ref = (string)count.CountNumber,
                        Reason = (string?)it.Reason ?? "Physical stock count reconciliation",
                        Now = now,
                        Uid = userId
                    },
                    transaction: tx).ConfigureAwait(false);
            }

            await conn.ExecuteAsync(
                "UPDATE StockCounts SET Status = 2, ReconciledByUserId = @Uid, ReconciledAtUtc = @Now WHERE StockCountId = @Id;",
                new { Id = stockCountId, Uid = userId, Now = now },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<long> TransferStockAsync(long sourceBatchId, long toLocationId, long quantityMilli, string? notes, long userId, CancellationToken cancellationToken = default)
    {
        if (quantityMilli <= 0)
            throw new ValidationException("Transfer quantity must be greater than zero.");

        var now = DateTime.UtcNow;
        var nowStr = now.ToString("O");
        var transferNo = $"TRF-{now:yyyyMMddHHmmss}-{Random.Shared.Next(100, 999)}";

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var src = await conn.QuerySingleOrDefaultAsync<dynamic>(
                "SELECT * FROM StockBatches WHERE BatchId = @Id;",
                new { Id = sourceBatchId },
                transaction: tx).ConfigureAwait(false)
                ?? throw new EntityNotFoundException("StockBatch", sourceBatchId);

            long srcStatus = (long)src.Status;
            if (srcStatus is (long)BatchStatus.Blocked or (long)BatchStatus.Expired or (long)BatchStatus.Depleted)
                throw new DomainException($"Cannot transfer stock from a {(BatchStatus)srcStatus} batch.");

            long remaining = (long)src.RemainingQuantityMilli;
            if (quantityMilli > remaining)
                throw new InsufficientStockException((long)src.ProductId, (string)src.BatchNumber, quantityMilli, remaining);

            long? fromLoc = (long?)src.LocationId;
            if (fromLoc == toLocationId)
                throw new ValidationException("Destination location must be different from the source location.");

            await conn.ExecuteAsync(
                """
                UPDATE StockBatches
                SET RemainingQuantityMilli = RemainingQuantityMilli - @Qty,
                    Status = CASE WHEN RemainingQuantityMilli - @Qty <= 0 THEN 4 ELSE Status END
                WHERE BatchId = @Id;
                """,
                new { Id = sourceBatchId, Qty = quantityMilli },
                transaction: tx).ConfigureAwait(false);

            var destBatchNo = $"{(string)src.BatchNumber}-L{toLocationId}-{now:HHmmss}";
            var destBatchId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO StockBatches (
                    BatchNumber, ProductId, SupplierId, PurchaseId, PurchaseReference,
                    ReceivedQuantityMilli, RemainingQuantityMilli, UnitCostMinor,
                    ExpiryDate, ReceivedAtUtc, Status, LocationId
                ) VALUES (
                    @BatchNo, @ProductId, @SupId, @PoId, @PoRef,
                    @Qty, @Qty, @Cost, @Expiry, @Now, @Status, @ToLoc
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    BatchNo = destBatchNo,
                    ProductId = (long)src.ProductId,
                    SupId = (long?)src.SupplierId,
                    PoId = (long?)src.PurchaseId,
                    PoRef = (string?)src.PurchaseReference,
                    Qty = quantityMilli,
                    Cost = (long)src.UnitCostMinor,
                    Expiry = (string?)src.ExpiryDate,
                    Now = nowStr,
                    Status = srcStatus,
                    ToLoc = toLocationId
                },
                transaction: tx).ConfigureAwait(false);

            var transferId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO StockTransfers (TransferNumber, FromLocationId, ToLocationId, Status, Notes, CreatedByUserId, CreatedAtUtc)
                VALUES (@No, @FromLoc, @ToLoc, 1, @Notes, @Uid, @Now);
                SELECT last_insert_rowid();
                """,
                new { No = transferNo, FromLoc = fromLoc ?? 1L, ToLoc = toLocationId, Notes = notes, Uid = userId, Now = nowStr },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                """
                INSERT INTO StockTransferItems (TransferId, ProductId, SourceBatchId, DestinationBatchId, QuantityMilli)
                VALUES (@Tid, @Pid, @Src, @Dst, @Qty);
                """,
                new { Tid = transferId, Pid = (long)src.ProductId, Src = sourceBatchId, Dst = destBatchId, Qty = quantityMilli },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                """
                INSERT INTO StockMovements (ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor, ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId)
                VALUES (@Pid, @Src, 7, @NegQty, @Cost, 'StockTransferOut', @No, @Reason, @Now, @Uid);
                INSERT INTO StockMovements (ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor, ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId)
                VALUES (@Pid, @Dst, 7, @Qty, @Cost, 'StockTransferIn', @No, @Reason, @Now, @Uid);
                """,
                new
                {
                    Pid = (long)src.ProductId,
                    Src = sourceBatchId,
                    Dst = destBatchId,
                    NegQty = -quantityMilli,
                    Qty = quantityMilli,
                    Cost = (long)src.UnitCostMinor,
                    No = transferNo,
                    Reason = notes ?? "Location transfer",
                    Now = nowStr,
                    Uid = userId
                },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return transferId;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }
}

using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Application.Services;

public sealed record FefoAllocation(long BatchId, string BatchNumber, long QuantityMilli, long UnitCostMinor, long TotalCostMinor);

public sealed class InventoryService
{
    private readonly IInventoryRepository _inventory;
    private readonly IProductRepository? _products;

    public InventoryService(IInventoryRepository inventory, IProductRepository? products = null)
    {
        _inventory = inventory;
        _products = products;
    }

    /// <summary>
    /// Allocates requested quantity using FEFO (First Expired, First Out).
    /// Batches without expiry are allocated oldest-received first after expiring batches.
    /// Expired and blocked batches are excluded.
    /// </summary>
    public static IReadOnlyList<FefoAllocation> CalculateFefoAllocation(
        long productId,
        string productName,
        long requestedMilli,
        IReadOnlyList<StockBatch> sellableBatches)
    {
        if (requestedMilli <= 0)
            throw new ValidationException("Quantity must be greater than zero.");

        var allocations = new List<FefoAllocation>();
        var remaining = requestedMilli;

        foreach (var batch in sellableBatches)
        {
            if (remaining <= 0) break;
            if (batch.RemainingQuantityMilli <= 0) continue;

            var take = Math.Min(remaining, batch.RemainingQuantityMilli);
            var cost = Quantity.MultiplyPriceByQuantity(batch.UnitCostMinor, take);
            allocations.Add(new FefoAllocation(batch.BatchId, batch.BatchNumber, take, batch.UnitCostMinor, cost));
            remaining -= take;
        }

        if (remaining > 0)
        {
            var available = requestedMilli - remaining;
            throw new InsufficientStockException(productId, productName, requestedMilli, available);
        }

        return allocations;
    }

    public Task<long> ReceiveBatchAsync(StockBatch batch, long? userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(batch.BatchNumber))
            throw new ValidationException("Batch number is required.");
        if (batch.ReceivedQuantityMilli <= 0)
            throw new ValidationException("Received quantity must be greater than zero.");
        if (batch.UnitCostMinor < 0)
            throw new ValidationException("Unit cost cannot be negative.");

        batch.RemainingQuantityMilli = batch.ReceivedQuantityMilli;
        batch.Status = BatchStatus.Active;
        return _inventory.ReceiveBatchAsync(batch, userId, ct);
    }

    public Task RecordLossAsync(long batchId, long quantityMilli, StockMovementType lossType, string reason, long? userId, CancellationToken ct = default)
    {
        if (lossType is not (StockMovementType.DamagedGoods or StockMovementType.ExpiredGoods))
            throw new ValidationException("Loss type must be DamagedGoods or ExpiredGoods.");
        if (quantityMilli <= 0)
            throw new ValidationException("Loss quantity must be greater than zero.");
        return _inventory.AdjustBatchQuantityAsync(batchId, -quantityMilli, lossType, reason, userId, ct);
    }

    public Task BlockBatchAsync(long batchId, CancellationToken ct = default) =>
        _inventory.UpdateBatchStatusAsync(batchId, BatchStatus.Blocked, ct);

    public Task UnblockBatchAsync(long batchId, CancellationToken ct = default) =>
        _inventory.UpdateBatchStatusAsync(batchId, BatchStatus.Active, ct);

    public Task<IReadOnlyList<StockBatch>> GetExpiryAlertsAsync(int withinDays, DateTime todayLocal, CancellationToken ct = default)
    {
        var cutoff = todayLocal.Date.AddDays(withinDays);
        return _inventory.GetBatchesExpiringBeforeAsync(cutoff, includeExpired: true, todayLocal: todayLocal, cancellationToken: ct);
    }

    public Task<IReadOnlyList<StockBatch>> SearchBatchesAsync(BatchFilterQuery query, DateTime todayLocal, CancellationToken ct = default) =>
        _inventory.SearchBatchesAsync(query, todayLocal, ct);

    public async Task<StockExpiryAlertSummary> GetAlertSummaryAsync(DateTime todayLocal, CancellationToken ct = default)
    {
        var allActiveBatches = await _inventory.SearchBatchesAsync(
            new BatchFilterQuery { IncludeDepleted = false }, todayLocal, ct).ConfigureAwait(false);

        int expired = 0, critical = 0, warning = 0, upcoming = 0, blocked = 0;
        long expiredValue = 0;
        foreach (var b in allActiveBatches)
        {
            if (b.Status == BatchStatus.Blocked) blocked++;
            var expStatus = b.GetExpiryStatus(todayLocal);
            switch (expStatus)
            {
                case ExpiryStatus.Expired:
                    expired++;
                    expiredValue += Quantity.MultiplyPriceByQuantity(b.UnitCostMinor, b.RemainingQuantityMilli);
                    break;
                case ExpiryStatus.Critical:
                    critical++;
                    break;
                case ExpiryStatus.Warning:
                    warning++;
                    break;
                case ExpiryStatus.Upcoming:
                    upcoming++;
                    break;
            }
        }

        int outOfStock = 0, lowStock = 0;
        if (_products is not null)
        {
            var outPage = await _products.SearchAsync(
                new ProductSearchQuery { StockFilter = StockStatusFilter.OutOfStock, Page = 1, PageSize = 1 }, ct).ConfigureAwait(false);
            var lowPage = await _products.SearchAsync(
                new ProductSearchQuery { StockFilter = StockStatusFilter.LowStock, Page = 1, PageSize = 1 }, ct).ConfigureAwait(false);
            outOfStock = outPage.TotalCount;
            lowStock = lowPage.TotalCount;
        }

        return new StockExpiryAlertSummary(outOfStock, lowStock, expired, critical, warning, upcoming, blocked, expiredValue);
    }
}

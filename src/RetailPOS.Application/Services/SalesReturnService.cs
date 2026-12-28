using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Application.Services;

/// <summary>
/// Coordinates customer and supplier returns with strict quantity validation,
/// discount-prorated refund calculation, and original batch allocation lookup.
/// </summary>
public sealed class SalesReturnService
{
    private readonly ISalesRepository _sales;
    private readonly IInventoryRepository _inventory;

    public SalesReturnService(ISalesRepository sales, IInventoryRepository inventory)
    {
        _sales = sales;
        _inventory = inventory;
    }

    public Task<Sale?> FindSaleByReceiptAsync(string receiptNumber, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(receiptNumber)
            ? Task.FromResult<Sale?>(null)
            : _sales.GetByReceiptNumberAsync(receiptNumber.Trim(), ct);

    public Task<IReadOnlyDictionary<long, long>> GetReturnedQuantitiesAsync(long saleId, CancellationToken ct = default) =>
        _sales.GetReturnedQuantitiesBySaleAsync(saleId, ct);

    public async Task<long> ProcessCustomerReturnAsync(
        Sale sale,
        SaleItem saleItem,
        long returnQtyMilli,
        ItemInspectionStatus inspectionStatus,
        string reason,
        long userId,
        DateTime? localDate = null,
        PaymentMethod refundMethod = PaymentMethod.Cash,
        long? cashSessionId = null,
        CancellationToken ct = default)
    {
        if (sale.Status == SaleStatus.Voided)
            throw new DomainException("Cannot return a voided sale.");

        if (returnQtyMilli <= 0)
            throw new ValidationException("Return quantity must be greater than zero.");

        var returnedByItem = await _sales.GetReturnedQuantitiesBySaleAsync(sale.SaleId, ct).ConfigureAwait(false);
        var alreadyReturned = returnedByItem.TryGetValue(saleItem.SaleItemId, out var prev) ? prev : 0L;
        var returnable = saleItem.QuantityMilli - alreadyReturned;

        if (returnQtyMilli > returnable)
            throw new ValidationException(
                $"Cannot return {Quantity.Format(returnQtyMilli)} of '{saleItem.ProductName}'. Remaining returnable quantity: {Quantity.Format(Math.Max(0L, returnable))}.");

        // Compute discount-prorated unit refund from the actual net line total (and prorated bill discount).
        var lineNetRefund = CalculateProratedRefundMinor(sale, saleItem, returnQtyMilli);
        var unitAmount = (long)Math.Round((decimal)lineNetRefund * Quantity.Scale / returnQtyMilli, 0, MidpointRounding.AwayFromZero);

        // Distribute returnQtyMilli across original FEFO batch allocations in LIFO order
        // (accounting for quantities already returned), falling back cleanly on any remaining quantity.
        var allocations = await _sales.GetBatchAllocationsForSaleItemAsync(saleItem.SaleItemId, ct).ConfigureAwait(false);
        var splitAllocations = new List<(long? BatchId, long QuantityMilli)>();
        var remainingToReturn = returnQtyMilli;
        var remainingToSkip = alreadyReturned;

        for (var i = allocations.Count - 1; i >= 0 && remainingToReturn > 0; i--)
        {
            var allocQty = Math.Max(0L, allocations[i].QuantityMilli);
            if (allocQty <= 0)
                continue;

            var skip = Math.Min(remainingToSkip, allocQty);
            remainingToSkip -= skip;

            var available = allocQty - skip;
            if (available <= 0)
                continue;

            var take = Math.Min(remainingToReturn, available);
            splitAllocations.Add((allocations[i].BatchId, take));
            remainingToReturn -= take;
        }

        if (remainingToReturn > 0)
        {
            var batches = await _inventory.GetBatchesForProductAsync(saleItem.ProductId, includeDepleted: true, ct).ConfigureAwait(false);
            var fallbackBatchId = batches.FirstOrDefault()?.BatchId;
            splitAllocations.Add((fallbackBatchId, remainingToReturn));
        }

        var normalizedReason = string.IsNullOrWhiteSpace(reason) ? "Customer return" : reason.Trim();
        var items = new List<ReturnItem>(splitAllocations.Count);
        long cumulativeQty = 0;
        long allocatedRefund = 0;

        for (var i = 0; i < splitAllocations.Count; i++)
        {
            var (batchId, qtyMilli) = splitAllocations[i];
            cumulativeQty += qtyMilli;
            var cumulativeTarget = i == splitAllocations.Count - 1
                ? lineNetRefund
                : (long)Math.Round((decimal)lineNetRefund * cumulativeQty / returnQtyMilli, 0, MidpointRounding.AwayFromZero);
            var itemRefund = cumulativeTarget - allocatedRefund;
            allocatedRefund += itemRefund;

            items.Add(new ReturnItem
            {
                ProductId = saleItem.ProductId,
                SaleItemId = saleItem.SaleItemId,
                BatchId = batchId,
                QuantityMilli = qtyMilli,
                UnitAmountMinor = unitAmount,
                LineTotalMinor = itemRefund,
                InspectionStatus = inspectionStatus,
                Reason = normalizedReason
            });
        }

        var record = new ReturnRecord
        {
            ReturnNumber = $"RET-{DateTime.Now:yyyyMMddHHmmss}-{Random.Shared.Next(100, 999)}",
            ReturnType = ReturnType.Customer,
            SaleId = sale.SaleId,
            ReturnDateLocal = (localDate ?? DateTime.Today).ToString("yyyy-MM-dd"),
            CreatedByUserId = userId,
            TotalRefundMinor = lineNetRefund,
            RefundMethod = refundMethod,
            CashSessionId = cashSessionId,
            Reason = normalizedReason,
            Items = items
        };

        return await _sales.RecordReturnAsync(record, ct).ConfigureAwait(false);
    }

    public async Task<long> ProcessSupplierReturnAsync(
        StockBatch batch,
        long returnQtyMilli,
        string reason,
        long userId,
        DateTime? localDate = null,
        CancellationToken ct = default)
    {
        if (returnQtyMilli <= 0)
            throw new ValidationException("Return quantity must be greater than zero.");

        var currentBatch = await _inventory.GetBatchByIdAsync(batch.BatchId, ct).ConfigureAwait(false)
            ?? throw new EntityNotFoundException("StockBatch", batch.BatchId);

        if (returnQtyMilli > currentBatch.RemainingQuantityMilli)
            throw new InsufficientStockException(
                currentBatch.ProductId,
                currentBatch.ProductName ?? currentBatch.BatchNumber,
                returnQtyMilli,
                currentBatch.RemainingQuantityMilli);

        var lineTotal = Quantity.MultiplyPriceByQuantity(currentBatch.UnitCostMinor, returnQtyMilli);
        var record = new ReturnRecord
        {
            ReturnNumber = $"SRET-{DateTime.Now:yyyyMMddHHmmss}-{Random.Shared.Next(100, 999)}",
            ReturnType = ReturnType.Supplier,
            SupplierId = currentBatch.SupplierId,
            ReturnDateLocal = (localDate ?? DateTime.Today).ToString("yyyy-MM-dd"),
            CreatedByUserId = userId,
            TotalRefundMinor = lineTotal,
            Reason = string.IsNullOrWhiteSpace(reason) ? "Supplier return" : reason.Trim(),
            Items = new List<ReturnItem>
            {
                new()
                {
                    ProductId = currentBatch.ProductId,
                    BatchId = currentBatch.BatchId,
                    QuantityMilli = returnQtyMilli,
                    UnitAmountMinor = currentBatch.UnitCostMinor,
                    LineTotalMinor = lineTotal,
                    InspectionStatus = ItemInspectionStatus.Damaged,
                    Reason = string.IsNullOrWhiteSpace(reason) ? "Supplier return" : reason.Trim()
                }
            }
        };

        return await _sales.RecordReturnAsync(record, ct).ConfigureAwait(false);
    }

    public static long CalculateProratedRefundMinor(Sale sale, SaleItem saleItem, long returnQtyMilli)
    {
        if (saleItem.QuantityMilli <= 0 || returnQtyMilli <= 0)
            return 0L;

        var qtyRatio = (decimal)Math.Min(returnQtyMilli, saleItem.QuantityMilli) / saleItem.QuantityMilli;
        var netLine = saleItem.LineTotalMinor * qtyRatio;

        // Also prorate any bill-level discount across net item totals.
        var afterItemDiscounts = Math.Max(0L, sale.SubtotalMinor - sale.ItemDiscountTotalMinor);
        if (sale.BillDiscountMinor > 0 && afterItemDiscounts > 0)
        {
            var effectiveMultiplier = (decimal)Math.Max(0L, afterItemDiscounts - sale.BillDiscountMinor) / afterItemDiscounts;
            netLine *= effectiveMultiplier;
        }

        return (long)Math.Round(netLine, 0, MidpointRounding.AwayFromZero);
    }
}

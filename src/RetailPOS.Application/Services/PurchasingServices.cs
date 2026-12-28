using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Application.Services;

public sealed class PurchasingService
{
    private readonly IPurchasingRepository _purchasing;

    public PurchasingService(IPurchasingRepository purchasing) => _purchasing = purchasing;

    public Task<long> CreateDraftOrderAsync(PurchaseOrder order, IReadOnlyList<PurchaseOrderItem> items, long? userId, CancellationToken ct = default) =>
        _purchasing.CreatePurchaseOrderAsync(order, items, userId, ct);

    public Task ApproveOrderAsync(long purchaseId, long approvedByUserId, CancellationToken ct = default) =>
        _purchasing.ApprovePurchaseOrderAsync(purchaseId, approvedByUserId, ct);

    public Task CancelOrderAsync(long purchaseId, CancellationToken ct = default) =>
        _purchasing.CancelPurchaseOrderAsync(purchaseId, ct);

    public Task<IReadOnlyList<PurchaseOrder>> GetOrdersAsync(PurchaseOrderStatus? status = null, int limit = 100, CancellationToken ct = default) =>
        _purchasing.GetPurchaseOrdersAsync(status, limit, ct);

    public Task<PurchaseOrder?> GetOrderByIdAsync(long purchaseId, CancellationToken ct = default) =>
        _purchasing.GetPurchaseOrderByIdAsync(purchaseId, ct);

    public Task<long> ReceiveGoodsAsync(long purchaseId, string? supplierInvoiceNumber, IReadOnlyList<GoodsReceiptItemInput> items, long? userId, string? notes = null, CancellationToken ct = default)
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
        return _purchasing.ReceiveGoodsAsync(purchaseId, supplierInvoiceNumber, items, userId, notes, ct);
    }

    public Task ReverseGoodsReceiptAsync(long goodsReceiptId, string reason, long userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ValidationException("Void reason is required.");
        return _purchasing.ReverseGoodsReceiptAsync(goodsReceiptId, reason.Trim(), userId, ct);
    }

    public Task<IReadOnlyList<SupplierInvoice>> GetInvoicesAsync(long? supplierId = null, bool unpaidOnly = false, CancellationToken ct = default) =>
        _purchasing.GetSupplierInvoicesAsync(supplierId, unpaidOnly, ct);

    public Task<long> GetSupplierBalanceAsync(long supplierId, CancellationToken ct = default) =>
        _purchasing.GetSupplierOutstandingBalanceAsync(supplierId, ct);

    public Task<long> RecordSupplierPaymentAsync(long invoiceId, long amountMinor, PaymentMethod method, string? reference, string? notes, long userId, long? cashSessionId = null, CancellationToken ct = default)
    {
        if (method is not (PaymentMethod.Cash or PaymentMethod.Card or PaymentMethod.BankTransfer))
            throw new ValidationException("Supplier payment must be Cash, Card, or Bank Transfer.");
        return _purchasing.RecordSupplierPaymentAsync(invoiceId, amountMinor, method, reference, notes, userId, cashSessionId, ct);
    }

    public Task<IReadOnlyList<ReorderSuggestion>> GetReorderSuggestionsAsync(DateTime todayLocal, CancellationToken ct = default) =>
        _purchasing.GetReorderSuggestionsAsync(todayLocal, ct);
}

public sealed class StockControlService
{
    private readonly IStockControlRepository _stock;

    public StockControlService(IStockControlRepository stock) => _stock = stock;

    public Task<IReadOnlyList<StockLocation>> GetLocationsAsync(CancellationToken ct = default) =>
        _stock.GetLocationsAsync(ct);

    public Task<long> CreateStockCountAsync(long locationId, long? userId, string? notes = null, CancellationToken ct = default) =>
        _stock.CreateStockCountAsync(locationId, userId, notes, ct);

    public Task<IReadOnlyList<StockCount>> GetStockCountsAsync(int limit = 50, CancellationToken ct = default) =>
        _stock.GetStockCountsAsync(limit, ct);

    public Task<StockCount?> GetStockCountByIdAsync(long stockCountId, CancellationToken ct = default) =>
        _stock.GetStockCountByIdAsync(stockCountId, ct);

    public Task SaveCountItemAsync(long stockCountId, long batchId, long countedQuantityMilli, string? reason = null, CancellationToken ct = default) =>
        _stock.UpsertCountItemAsync(stockCountId, batchId, countedQuantityMilli, reason, ct);

    public Task ReconcileStockCountAsync(long stockCountId, long userId, CancellationToken ct = default) =>
        _stock.ReconcileStockCountAsync(stockCountId, userId, ct);

    public Task<long> TransferStockAsync(long sourceBatchId, long toLocationId, long quantityMilli, string? notes, long userId, CancellationToken ct = default) =>
        _stock.TransferStockAsync(sourceBatchId, toLocationId, quantityMilli, notes, userId, ct);
}

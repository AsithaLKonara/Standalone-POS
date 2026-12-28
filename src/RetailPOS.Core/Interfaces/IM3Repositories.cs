using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;

namespace RetailPOS.Core.Interfaces;

public interface IPurchasingRepository
{
    Task<long> CreatePurchaseOrderAsync(PurchaseOrder order, IReadOnlyList<PurchaseOrderItem> items, long? userId, CancellationToken cancellationToken = default);
    Task ApprovePurchaseOrderAsync(long purchaseId, long approvedByUserId, CancellationToken cancellationToken = default);
    Task CancelPurchaseOrderAsync(long purchaseId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PurchaseOrder>> GetPurchaseOrdersAsync(PurchaseOrderStatus? status = null, int limit = 100, CancellationToken cancellationToken = default);
    Task<PurchaseOrder?> GetPurchaseOrderByIdAsync(long purchaseId, CancellationToken cancellationToken = default);
    Task<long> ReceiveGoodsAsync(long purchaseId, string? supplierInvoiceNumber, IReadOnlyList<GoodsReceiptItemInput> items, long? userId, string? notes = null, CancellationToken cancellationToken = default);
    Task ReverseGoodsReceiptAsync(long goodsReceiptId, string reason, long userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SupplierInvoice>> GetSupplierInvoicesAsync(long? supplierId = null, bool unpaidOnly = false, CancellationToken cancellationToken = default);
    Task<long> GetSupplierOutstandingBalanceAsync(long supplierId, CancellationToken cancellationToken = default);
    Task<long> RecordSupplierPaymentAsync(long invoiceId, long amountMinor, PaymentMethod method, string? reference, string? notes, long userId, long? cashSessionId = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ReorderSuggestion>> GetReorderSuggestionsAsync(DateTime todayLocal, CancellationToken cancellationToken = default);
}

public interface IStockControlRepository
{
    Task<IReadOnlyList<StockLocation>> GetLocationsAsync(CancellationToken cancellationToken = default);
    Task<long> CreateStockCountAsync(long locationId, long? userId, string? notes = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StockCount>> GetStockCountsAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task<StockCount?> GetStockCountByIdAsync(long stockCountId, CancellationToken cancellationToken = default);
    Task UpsertCountItemAsync(long stockCountId, long batchId, long countedQuantityMilli, string? reason = null, CancellationToken cancellationToken = default);
    Task ReconcileStockCountAsync(long stockCountId, long userId, CancellationToken cancellationToken = default);
    Task<long> TransferStockAsync(long sourceBatchId, long toLocationId, long quantityMilli, string? notes, long userId, CancellationToken cancellationToken = default);
}

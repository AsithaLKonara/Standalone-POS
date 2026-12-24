using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;

namespace RetailPOS.Core.Interfaces;

public interface IInventoryRepository
{
    Task<StockBatch?> GetBatchByIdAsync(long batchId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StockBatch>> GetBatchesForProductAsync(long productId, bool includeDepleted = false, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StockBatch>> GetSellableBatchesFefoAsync(long productId, DateTime todayLocal, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StockBatch>> GetBatchesExpiringBeforeAsync(DateTime cutoffDateLocal, bool includeExpired = true, DateTime? todayLocal = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StockBatch>> SearchBatchesAsync(BatchFilterQuery query, DateTime todayLocal, CancellationToken cancellationToken = default);
    Task<long> GetSellableStockMilliAsync(long productId, DateTime todayLocal, CancellationToken cancellationToken = default);
    Task<long> ReceiveBatchAsync(StockBatch batch, long? userId, CancellationToken cancellationToken = default);
    Task UpdateBatchStatusAsync(long batchId, BatchStatus status, CancellationToken cancellationToken = default);
    Task AdjustBatchQuantityAsync(long batchId, long quantityChangeMilli, StockMovementType movementType, string reason, long? userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Supplier>> GetSuppliersAsync(bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<long> CreateSupplierAsync(Supplier supplier, CancellationToken cancellationToken = default);
    Task<long> RecordPurchaseAsync(Purchase purchase, IReadOnlyList<PurchaseItem> items, long? userId, CancellationToken cancellationToken = default);
}

public interface IStockMovementRepository
{
    Task<IReadOnlyList<StockMovement>> GetByProductAsync(long productId, DateTime? fromUtc = null, DateTime? toUtc = null, int limit = 200, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StockMovement>> GetByDateRangeAsync(DateTime fromUtc, DateTime toUtc, StockMovementType? movementType = null, int limit = 500, CancellationToken cancellationToken = default);
    Task<long> AddAsync(StockMovement movement, CancellationToken cancellationToken = default);
}

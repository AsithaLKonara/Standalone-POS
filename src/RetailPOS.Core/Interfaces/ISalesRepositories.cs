using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;

namespace RetailPOS.Core.Interfaces;

public interface ISalesRepository
{
    Task<Sale?> GetByIdAsync(long saleId, CancellationToken cancellationToken = default);
    Task<Sale?> GetByReceiptNumberAsync(string receiptNumber, CancellationToken cancellationToken = default);
    Task<Sale?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Sale>> GetByDateRangeAsync(string fromDateLocal, string toDateLocal, int limit = 500, CancellationToken cancellationToken = default);
    Task<string> GenerateNextReceiptNumberAsync(string terminalId, string dateLocal, CancellationToken cancellationToken = default);
    /// <summary>
    /// Atomically persists the sale, items, batch allocations, payments, batch decrements, and stock movements.
    /// </summary>
    Task<long> CommitSaleAtomicAsync(Sale sale, DateTime todayLocal, CancellationToken cancellationToken = default);
    Task VoidSaleAtomicAsync(long saleId, string reason, long voidedByUserId, DateTime todayLocal, long? cashSessionId = null, CancellationToken cancellationToken = default);
    Task<long> HoldCartAsync(HeldCart heldCart, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<HeldCart>> GetHeldCartsAsync(CancellationToken cancellationToken = default);
    Task DeleteHeldCartAsync(long heldCartId, CancellationToken cancellationToken = default);
    Task<long> RecordReturnAsync(ReturnRecord returnRecord, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<long, long>> GetReturnedQuantitiesBySaleAsync(long saleId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SaleBatchAllocation>> GetBatchAllocationsForSaleItemAsync(long saleItemId, CancellationToken cancellationToken = default);
}

public interface IReportRepository
{
    Task<DashboardKpis> GetDashboardKpisAsync(string businessDateLocal, DateTime todayLocal, CancellationToken cancellationToken = default);
}

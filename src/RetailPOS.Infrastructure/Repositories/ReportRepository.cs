using System.Globalization;
using Dapper;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed record SalesSummaryRow(string SaleDate, int Transactions, long GrossSalesMinor, long DiscountsMinor, long NetSalesMinor, long CogsMinor, long GrossProfitMinor);
public sealed record ProductSalesRow(long ProductId, string ProductName, string Sku, long QuantitySoldMilli, long NetSalesMinor, long CogsMinor, long GrossProfitMinor);
public sealed record PaymentReportRow(PaymentMethod Method, int Count, long TotalMinor);
public sealed record LossReportRow(long MovementId, long ProductId, string ProductName, StockMovementType MovementType, long QuantityLostMilli, long LossValueMinor, string? Reason, string CreatedAtUtc);
public sealed record CashierSalesRow(long UserId, string CashierName, int Transactions, long NetSalesMinor, long CogsMinor, long GrossProfitMinor);
public sealed record CategorySalesRow(long CategoryId, string CategoryName, long QuantitySoldMilli, long NetSalesMinor, long CogsMinor, long GrossProfitMinor);
public sealed record DeadStockRow(long ProductId, string Sku, string ProductName, long AvailableStockMilli, long StockValueMinor);
public sealed record InventoryValuationRow(long ProductId, string Sku, string ProductName, long QuantityMilli, long TotalValueMinor);

public sealed class ReportRepository : IReportRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public ReportRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public Task<DashboardKpis> GetDashboardKpisAsync(string businessDateLocal, DateTime todayLocal, CancellationToken cancellationToken = default) =>
        GetKpisForRangeAsync(businessDateLocal, businessDateLocal, todayLocal, cancellationToken);

    public async Task<DashboardKpis> GetKpisForRangeAsync(string fromDateLocal, string toDateLocal, DateTime todayLocal, CancellationToken cancellationToken = default)
    {
        var today = todayLocal.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var criticalCutoff = todayLocal.Date.AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var warningCutoff = todayLocal.Date.AddDays(30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        var salesStats = await conn.QuerySingleAsync<(long Revenue, int TxCount, long Discounts, long Cogs)>(
            """
            SELECT COALESCE(SUM(TotalMinor), 0) AS Revenue,
                   COUNT(*) AS TxCount,
                   COALESCE(SUM(ItemDiscountTotalMinor + BillDiscountMinor), 0) AS Discounts,
                   COALESCE(SUM(TotalCogsMinor), 0) AS Cogs
            FROM Sales
            WHERE SaleDate >= @From AND SaleDate <= @To AND Status <> 4;
            """,
            new { From = fromDateLocal, To = toDateLocal }).ConfigureAwait(false);

        var returnsMinor = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(SUM(TotalRefundMinor), 0)
            FROM Returns
            WHERE ReturnDate >= @From AND ReturnDate <= @To AND ReturnType = 1;
            """,
            new { From = fromDateLocal, To = toDateLocal }).ConfigureAwait(false);

        // Reverse COGS for customer return items that were restocked back into inventory.
        var returnedCogsMinor = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(SUM(
                CASE WHEN ri.Restocked = 1 AND si.QuantityMilli > 0
                     THEN CAST(((ri.QuantityMilli * si.CogsMinor) + (si.QuantityMilli / 2)) / si.QuantityMilli AS INTEGER)
                     ELSE 0 END
            ), 0)
            FROM ReturnItems ri
            INNER JOIN Returns r ON r.ReturnId = ri.ReturnId
            LEFT JOIN SaleItems si ON si.SaleItemId = ri.SaleItemId
            WHERE r.ReturnDate >= @From AND r.ReturnDate <= @To AND r.ReturnType = 1;
            """,
            new { From = fromDateLocal, To = toDateLocal }).ConfigureAwait(false);

        var lowStockCount = await conn.ExecuteScalarAsync<int>(
            """
            SELECT COUNT(*) FROM (
                SELECT p.ProductId, p.ReorderLevelMilli,
                       COALESCE(SUM(CASE WHEN b.Status = 1 AND b.RemainingQuantityMilli > 0 AND (b.ExpiryDate IS NULL OR b.ExpiryDate >= @Today)
                                         THEN b.RemainingQuantityMilli ELSE 0 END), 0) AS Available
                FROM Products p
                LEFT JOIN StockBatches b ON b.ProductId = p.ProductId
                WHERE p.IsActive = 1 AND p.ReorderLevelMilli > 0
                GROUP BY p.ProductId
                HAVING Available <= p.ReorderLevelMilli
            );
            """,
            new { Today = today }).ConfigureAwait(false);

        var expiry = await conn.QuerySingleAsync<(int Expired, int Critical, int Warning)>(
            """
            SELECT COALESCE(SUM(CASE WHEN ExpiryDate < @Today THEN 1 ELSE 0 END), 0) AS Expired,
                   COALESCE(SUM(CASE WHEN ExpiryDate >= @Today AND ExpiryDate <= @Critical THEN 1 ELSE 0 END), 0) AS Critical,
                   COALESCE(SUM(CASE WHEN ExpiryDate > @Critical AND ExpiryDate <= @Warning THEN 1 ELSE 0 END), 0) AS Warning
            FROM StockBatches
            WHERE ExpiryDate IS NOT NULL AND RemainingQuantityMilli > 0;
            """,
            new { Today = today, Critical = criticalCutoff, Warning = warningCutoff }).ConfigureAwait(false);

        var netSales = salesStats.Revenue - returnsMinor;
        var netCogs = Math.Max(0L, salesStats.Cogs - returnedCogsMinor);
        var grossProfit = netSales - netCogs;

        return new DashboardKpis(
            fromDateLocal == toDateLocal ? fromDateLocal : $"{fromDateLocal}..{toDateLocal}",
            salesStats.Revenue,
            salesStats.TxCount,
            grossProfit,
            salesStats.Discounts,
            returnsMinor,
            lowStockCount,
            expiry.Expired,
            expiry.Critical,
            expiry.Warning);
    }

    public async Task<IReadOnlyList<SalesSummaryRow>> GetDailySalesReportAsync(string fromDateLocal, string toDateLocal, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            WITH DailySales AS (
                SELECT SaleDate,
                       COUNT(*) AS Transactions,
                       COALESCE(SUM(SubtotalMinor), 0) AS GrossSalesMinor,
                       COALESCE(SUM(ItemDiscountTotalMinor + BillDiscountMinor), 0) AS DiscountsMinor,
                       COALESCE(SUM(TotalMinor), 0) AS SaleTotalMinor,
                       COALESCE(SUM(TotalCogsMinor), 0) AS CogsMinor
                FROM Sales
                WHERE SaleDate >= @From AND SaleDate <= @To AND Status <> 4
                GROUP BY SaleDate
            ),
            DailyReturns AS (
                SELECT r.ReturnDate AS SaleDate,
                       COALESCE(SUM(r.TotalRefundMinor), 0) AS RefundMinor,
                       COALESCE(SUM((
                           SELECT COALESCE(SUM(
                               CASE WHEN ri.Restocked = 1 AND si.QuantityMilli > 0
                                    THEN CAST(((ri.QuantityMilli * si.CogsMinor) + (si.QuantityMilli / 2)) / si.QuantityMilli AS INTEGER)
                                    ELSE 0 END
                           ), 0)
                           FROM ReturnItems ri
                           LEFT JOIN SaleItems si ON si.SaleItemId = ri.SaleItemId
                           WHERE ri.ReturnId = r.ReturnId
                       )), 0) AS ReturnedCogsMinor
                FROM Returns r
                WHERE r.ReturnType = 1 AND r.ReturnDate >= @From AND r.ReturnDate <= @To
                GROUP BY r.ReturnDate
            )
            SELECT ds.SaleDate,
                   ds.Transactions,
                   ds.GrossSalesMinor,
                   ds.DiscountsMinor,
                   (ds.SaleTotalMinor - COALESCE(dr.RefundMinor, 0)) AS NetSalesMinor,
                   MAX(0, ds.CogsMinor - COALESCE(dr.ReturnedCogsMinor, 0)) AS CogsMinor
            FROM DailySales ds
            LEFT JOIN DailyReturns dr ON dr.SaleDate = ds.SaleDate
            ORDER BY ds.SaleDate DESC;
            """,
            new { From = fromDateLocal, To = toDateLocal }).ConfigureAwait(false);

        return rows.Select(r => new SalesSummaryRow(
            (string)r.SaleDate,
            (int)(long)r.Transactions,
            (long)r.GrossSalesMinor,
            (long)r.DiscountsMinor,
            (long)r.NetSalesMinor,
            (long)r.CogsMinor,
            (long)r.NetSalesMinor - (long)r.CogsMinor)).ToList();
    }

    public async Task<IReadOnlyList<ProductSalesRow>> GetProductSalesReportAsync(string fromDateLocal, string toDateLocal, long? productId = null, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            WITH Sold AS (
                SELECT si.ProductId, si.ProductName, si.Sku,
                       COALESCE(SUM(si.QuantityMilli), 0) AS QuantitySoldMilli,
                       COALESCE(SUM(
                           CASE WHEN (s.SubtotalMinor - s.ItemDiscountTotalMinor) > 0
                                THEN CAST(((si.LineTotalMinor * (s.SubtotalMinor - s.ItemDiscountTotalMinor - s.BillDiscountMinor))
                                           + ((s.SubtotalMinor - s.ItemDiscountTotalMinor) / 2))
                                          / (s.SubtotalMinor - s.ItemDiscountTotalMinor) AS INTEGER)
                                ELSE si.LineTotalMinor END
                       ), 0) AS SalesMinor,
                       COALESCE(SUM(si.CogsMinor), 0) AS CogsMinor
                FROM SaleItems si
                INNER JOIN Sales s ON s.SaleId = si.SaleId
                WHERE s.SaleDate >= @From AND s.SaleDate <= @To AND s.Status <> 4
                  AND (@ProductId IS NULL OR si.ProductId = @ProductId)
                GROUP BY si.ProductId, si.ProductName, si.Sku
            ),
            Ret AS (
                SELECT ri.ProductId,
                       COALESCE(SUM(ri.QuantityMilli), 0) AS QtyReturnedMilli,
                       COALESCE(SUM(ri.LineTotalMinor), 0) AS RefundMinor,
                       COALESCE(SUM(
                           CASE WHEN ri.Restocked = 1 AND si.QuantityMilli > 0
                                THEN CAST(((ri.QuantityMilli * si.CogsMinor) + (si.QuantityMilli / 2)) / si.QuantityMilli AS INTEGER)
                                ELSE 0 END
                       ), 0) AS ReturnedCogsMinor
                FROM ReturnItems ri
                INNER JOIN Returns r ON r.ReturnId = ri.ReturnId
                LEFT JOIN SaleItems si ON si.SaleItemId = ri.SaleItemId
                WHERE r.ReturnType = 1
                  AND r.ReturnDate >= @From AND r.ReturnDate <= @To
                  AND (@ProductId IS NULL OR ri.ProductId = @ProductId)
                GROUP BY ri.ProductId
            )
            SELECT s.ProductId, s.ProductName, s.Sku,
                   MAX(0, s.QuantitySoldMilli - COALESCE(rt.QtyReturnedMilli, 0)) AS QuantitySoldMilli,
                   (s.SalesMinor - COALESCE(rt.RefundMinor, 0)) AS NetSalesMinor,
                   MAX(0, s.CogsMinor - COALESCE(rt.ReturnedCogsMinor, 0)) AS CogsMinor
            FROM Sold s
            LEFT JOIN Ret rt ON rt.ProductId = s.ProductId
            ORDER BY NetSalesMinor DESC;
            """,
            new { From = fromDateLocal, To = toDateLocal, ProductId = productId }).ConfigureAwait(false);

        return rows.Select(r => new ProductSalesRow(
            (long)r.ProductId,
            (string)r.ProductName,
            (string)r.Sku,
            (long)r.QuantitySoldMilli,
            (long)r.NetSalesMinor,
            (long)r.CogsMinor,
            (long)r.NetSalesMinor - (long)r.CogsMinor)).ToList();
    }

    public async Task<IReadOnlyList<PaymentReportRow>> GetPaymentReportAsync(string fromDateLocal, string toDateLocal, PaymentMethod? method = null, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // Subtract over-tendered cash change from Cash payments so collected totals match actual net revenue.
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT p.Method,
                   COUNT(*) AS Cnt,
                   COALESCE(SUM(MAX(0, p.AmountMinor - CASE WHEN p.Method = 1 THEN s.ChangeMinor ELSE 0 END)), 0) AS TotalMinor
            FROM Payments p
            INNER JOIN Sales s ON s.SaleId = p.SaleId
            WHERE s.SaleDate >= @From AND s.SaleDate <= @To AND s.Status <> 4
              AND (@Method IS NULL OR p.Method = @Method)
            GROUP BY p.Method
            ORDER BY TotalMinor DESC;
            """,
            new { From = fromDateLocal, To = toDateLocal, Method = method.HasValue ? (int?)method.Value : null }).ConfigureAwait(false);

        return rows.Select(r => new PaymentReportRow((PaymentMethod)(long)r.Method, (int)(long)r.Cnt, (long)r.TotalMinor)).ToList();
    }

    public async Task<IReadOnlyList<LossReportRow>> GetLossReportAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT m.MovementId, m.ProductId, p.ProductName, m.MovementType,
                   ABS(m.QuantityChangeMilli) AS QuantityLostMilli,
                   CAST(((ABS(m.QuantityChangeMilli) * m.UnitCostMinor) + 500) / 1000 AS INTEGER) AS LossValueMinor,
                   m.Reason, m.CreatedAtUtc
            FROM StockMovements m
            INNER JOIN Products p ON p.ProductId = m.ProductId
            WHERE m.MovementType IN (5, 6)
              AND m.CreatedAtUtc >= @FromUtc AND m.CreatedAtUtc <= @ToUtc
            ORDER BY m.MovementId DESC;
            """,
            new { FromUtc = fromUtc.ToUniversalTime().ToString("O"), ToUtc = toUtc.ToUniversalTime().ToString("O") }).ConfigureAwait(false);

        return rows.Select(r => new LossReportRow(
            (long)r.MovementId,
            (long)r.ProductId,
            (string)r.ProductName,
            (StockMovementType)(long)r.MovementType,
            (long)r.QuantityLostMilli,
            (long)r.LossValueMinor,
            (string?)r.Reason,
            (string)r.CreatedAtUtc)).ToList();
    }

    public async Task<IReadOnlyList<CashierSalesRow>> GetSalesByCashierReportAsync(string fromDateLocal, string toDateLocal, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT u.UserId, u.DisplayName AS CashierName,
                   COUNT(*) AS Transactions,
                   COALESCE(SUM(s.TotalMinor), 0) AS NetSalesMinor,
                   COALESCE(SUM(s.TotalCogsMinor), 0) AS CogsMinor
            FROM Sales s
            INNER JOIN Users u ON u.UserId = s.CashierUserId
            WHERE s.SaleDate >= @From AND s.SaleDate <= @To AND s.Status <> 4
            GROUP BY u.UserId, u.DisplayName
            ORDER BY NetSalesMinor DESC;
            """,
            new { From = fromDateLocal, To = toDateLocal }).ConfigureAwait(false);

        return rows.Select(r => new CashierSalesRow(
            (long)r.UserId,
            (string)r.CashierName,
            (int)(long)r.Transactions,
            (long)r.NetSalesMinor,
            (long)r.CogsMinor,
            (long)r.NetSalesMinor - (long)r.CogsMinor)).ToList();
    }

    public async Task<IReadOnlyList<CategorySalesRow>> GetSalesByCategoryReportAsync(string fromDateLocal, string toDateLocal, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT c.CategoryId, c.Name AS CategoryName,
                   COALESCE(SUM(si.QuantityMilli), 0) AS QtySoldMilli,
                   COALESCE(SUM(si.LineTotalMinor), 0) AS NetSalesMinor,
                   COALESCE(SUM(si.CogsMinor), 0) AS CogsMinor
            FROM SaleItems si
            INNER JOIN Sales s ON s.SaleId = si.SaleId
            INNER JOIN Products p ON p.ProductId = si.ProductId
            INNER JOIN Categories c ON c.CategoryId = p.CategoryId
            WHERE s.SaleDate >= @From AND s.SaleDate <= @To AND s.Status <> 4
            GROUP BY c.CategoryId, c.Name
            ORDER BY NetSalesMinor DESC;
            """,
            new { From = fromDateLocal, To = toDateLocal }).ConfigureAwait(false);

        return rows.Select(r => new CategorySalesRow(
            (long)r.CategoryId,
            (string)r.CategoryName,
            (long)r.QtySoldMilli,
            (long)r.NetSalesMinor,
            (long)r.CogsMinor,
            (long)r.NetSalesMinor - (long)r.CogsMinor)).ToList();
    }

    public async Task<IReadOnlyList<DeadStockRow>> GetDeadStockReportAsync(string fromDateLocal, string toDateLocal, DateTime todayLocal, CancellationToken cancellationToken = default)
    {
        var today = todayLocal.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT p.ProductId, p.Sku, p.ProductName,
                   SUM(b.RemainingQuantityMilli) AS StockMilli,
                   SUM(CAST(((b.RemainingQuantityMilli * b.UnitCostMinor) + 500) / 1000 AS INTEGER)) AS StockValueMinor
            FROM Products p
            INNER JOIN StockBatches b ON b.ProductId = p.ProductId
            WHERE p.IsActive = 1
              AND b.Status = 1
              AND b.RemainingQuantityMilli > 0
              AND (b.ExpiryDate IS NULL OR b.ExpiryDate >= @Today)
              AND NOT EXISTS (
                  SELECT 1 FROM SaleItems si
                  INNER JOIN Sales s ON s.SaleId = si.SaleId
                  WHERE si.ProductId = p.ProductId
                    AND s.Status <> 4
                    AND s.SaleDate >= @From AND s.SaleDate <= @To
              )
            GROUP BY p.ProductId, p.Sku, p.ProductName
            ORDER BY StockValueMinor DESC;
            """,
            new { From = fromDateLocal, To = toDateLocal, Today = today }).ConfigureAwait(false);

        return rows.Select(r => new DeadStockRow(
            (long)r.ProductId,
            (string)r.Sku,
            (string)r.ProductName,
            (long)r.StockMilli,
            (long)r.StockValueMinor)).ToList();
    }

    public async Task<IReadOnlyList<InventoryValuationRow>> GetInventoryValuationAsync(DateTime todayLocal, CancellationToken cancellationToken = default)
    {
        var today = todayLocal.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT p.ProductId, p.Sku, p.ProductName,
                   SUM(b.RemainingQuantityMilli) AS QtyMilli,
                   SUM(CAST(((b.RemainingQuantityMilli * b.UnitCostMinor) + 500) / 1000 AS INTEGER)) AS TotalValueMinor
            FROM Products p
            INNER JOIN StockBatches b ON b.ProductId = p.ProductId
            WHERE b.Status = 1
              AND b.RemainingQuantityMilli > 0
              AND (b.ExpiryDate IS NULL OR b.ExpiryDate >= @Today)
            GROUP BY p.ProductId, p.Sku, p.ProductName
            ORDER BY TotalValueMinor DESC;
            """,
            new { Today = today }).ConfigureAwait(false);

        return rows.Select(r => new InventoryValuationRow(
            (long)r.ProductId,
            (string)r.Sku,
            (string)r.ProductName,
            (long)r.QtyMilli,
            (long)r.TotalValueMinor)).ToList();
    }
}

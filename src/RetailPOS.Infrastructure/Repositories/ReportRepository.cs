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
            ),
            AllDates AS (
                SELECT SaleDate FROM DailySales
                UNION
                SELECT SaleDate FROM DailyReturns
            )
            SELECT d.SaleDate,
                   COALESCE(ds.Transactions, 0) AS Transactions,
                   COALESCE(ds.GrossSalesMinor, 0) AS GrossSalesMinor,
                   COALESCE(ds.DiscountsMinor, 0) AS DiscountsMinor,
                   (COALESCE(ds.SaleTotalMinor, 0) - COALESCE(dr.RefundMinor, 0)) AS NetSalesMinor,
                   MAX(0, COALESCE(ds.CogsMinor, 0) - COALESCE(dr.ReturnedCogsMinor, 0)) AS CogsMinor
            FROM AllDates d
            LEFT JOIN DailySales ds ON ds.SaleDate = d.SaleDate
            LEFT JOIN DailyReturns dr ON dr.SaleDate = d.SaleDate
            ORDER BY d.SaleDate DESC;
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
                SELECT si.ProductId,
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
                GROUP BY si.ProductId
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
            ),
            AllProducts AS (
                SELECT ProductId FROM Sold
                UNION
                SELECT ProductId FROM Ret
            )
            SELECT ap.ProductId,
                   COALESCE(p.ProductName, '') AS ProductName,
                   COALESCE(p.Sku, '') AS Sku,
                   MAX(0, COALESCE(sd.QuantitySoldMilli, 0) - COALESCE(rt.QtyReturnedMilli, 0)) AS QuantitySoldMilli,
                   (COALESCE(sd.SalesMinor, 0) - COALESCE(rt.RefundMinor, 0)) AS NetSalesMinor,
                   MAX(0, COALESCE(sd.CogsMinor, 0) - COALESCE(rt.ReturnedCogsMinor, 0)) AS CogsMinor
            FROM AllProducts ap
            LEFT JOIN Products p ON p.ProductId = ap.ProductId
            LEFT JOIN Sold sd ON sd.ProductId = ap.ProductId
            LEFT JOIN Ret rt ON rt.ProductId = ap.ProductId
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
            WITH CashBySale AS (
                SELECT s.SaleId,
                       COUNT(*) AS PaymentCount,
                       COALESCE(SUM(p.AmountMinor), 0) AS CashGrossMinor,
                       s.ChangeMinor
                FROM Payments p
                INNER JOIN Sales s ON s.SaleId = p.SaleId
                WHERE s.SaleDate >= @From AND s.SaleDate <= @To AND s.Status <> 4
                  AND p.Method = 1
                  AND (@Method IS NULL OR @Method = 1)
                GROUP BY s.SaleId, s.ChangeMinor
            ),
            Combined AS (
                SELECT 1 AS Method,
                       PaymentCount AS Cnt,
                       MAX(0, CashGrossMinor - ChangeMinor) AS NetMinor
                FROM CashBySale

                UNION ALL

                SELECT p.Method,
                       1 AS Cnt,
                       p.AmountMinor AS NetMinor
                FROM Payments p
                INNER JOIN Sales s ON s.SaleId = p.SaleId
                WHERE s.SaleDate >= @From AND s.SaleDate <= @To AND s.Status <> 4
                  AND p.Method <> 1
                  AND (@Method IS NULL OR p.Method = @Method)
            )
            SELECT Method,
                   SUM(Cnt) AS Cnt,
                   COALESCE(SUM(NetMinor), 0) AS TotalMinor
            FROM Combined
            GROUP BY Method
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
            WITH CashierSales AS (
                SELECT s.CashierUserId AS UserId,
                       COUNT(*) AS Transactions,
                       COALESCE(SUM(s.TotalMinor), 0) AS SalesMinor,
                       COALESCE(SUM(s.TotalCogsMinor), 0) AS CogsMinor
                FROM Sales s
                WHERE s.SaleDate >= @From AND s.SaleDate <= @To AND s.Status <> 4
                GROUP BY s.CashierUserId
            ),
            CashierReturns AS (
                SELECT COALESCE(orig.CashierUserId, r.CreatedByUserId) AS UserId,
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
                LEFT JOIN Sales orig ON orig.SaleId = r.SaleId
                WHERE r.ReturnType = 1 AND r.ReturnDate >= @From AND r.ReturnDate <= @To
                GROUP BY COALESCE(orig.CashierUserId, r.CreatedByUserId)
            ),
            AllUsers AS (
                SELECT UserId FROM CashierSales
                UNION
                SELECT UserId FROM CashierReturns
            )
            SELECT u.UserId,
                   u.DisplayName AS CashierName,
                   COALESCE(cs.Transactions, 0) AS Transactions,
                   (COALESCE(cs.SalesMinor, 0) - COALESCE(cr.RefundMinor, 0)) AS NetSalesMinor,
                   MAX(0, COALESCE(cs.CogsMinor, 0) - COALESCE(cr.ReturnedCogsMinor, 0)) AS CogsMinor
            FROM AllUsers au
            INNER JOIN Users u ON u.UserId = au.UserId
            LEFT JOIN CashierSales cs ON cs.UserId = au.UserId
            LEFT JOIN CashierReturns cr ON cr.UserId = au.UserId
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
            WITH Sold AS (
                SELECT COALESCE(c.CategoryId, 0) AS CategoryId,
                       COALESCE(c.Name, 'Uncategorized') AS CategoryName,
                       COALESCE(SUM(si.QuantityMilli), 0) AS QtySoldMilli,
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
                LEFT JOIN Products p ON p.ProductId = si.ProductId
                LEFT JOIN Categories c ON c.CategoryId = p.CategoryId
                WHERE s.SaleDate >= @From AND s.SaleDate <= @To AND s.Status <> 4
                GROUP BY COALESCE(c.CategoryId, 0), COALESCE(c.Name, 'Uncategorized')
            ),
            Ret AS (
                SELECT COALESCE(c.CategoryId, 0) AS CategoryId,
                       COALESCE(c.Name, 'Uncategorized') AS CategoryName,
                       COALESCE(SUM(ri.QuantityMilli), 0) AS QtyReturnedMilli,
                       COALESCE(SUM(ri.LineTotalMinor), 0) AS RefundMinor,
                       COALESCE(SUM(
                           CASE WHEN ri.Restocked = 1 AND si.QuantityMilli > 0
                                THEN CAST(((ri.QuantityMilli * si.CogsMinor) + (si.QuantityMilli / 2)) / si.QuantityMilli AS INTEGER)
                                ELSE 0 END
                       ), 0) AS ReturnedCogsMinor
                FROM ReturnItems ri
                INNER JOIN Returns r ON r.ReturnId = ri.ReturnId
                LEFT JOIN Products p ON p.ProductId = ri.ProductId
                LEFT JOIN Categories c ON c.CategoryId = p.CategoryId
                LEFT JOIN SaleItems si ON si.SaleItemId = ri.SaleItemId
                WHERE r.ReturnType = 1 AND r.ReturnDate >= @From AND r.ReturnDate <= @To
                GROUP BY COALESCE(c.CategoryId, 0), COALESCE(c.Name, 'Uncategorized')
            ),
            AllCategories AS (
                SELECT CategoryId, CategoryName FROM Sold
                UNION
                SELECT CategoryId, CategoryName FROM Ret
            )
            SELECT ac.CategoryId,
                   ac.CategoryName,
                   MAX(0, COALESCE(sd.QtySoldMilli, 0) - COALESCE(rt.QtyReturnedMilli, 0)) AS QtySoldMilli,
                   (COALESCE(sd.SalesMinor, 0) - COALESCE(rt.RefundMinor, 0)) AS NetSalesMinor,
                   MAX(0, COALESCE(sd.CogsMinor, 0) - COALESCE(rt.ReturnedCogsMinor, 0)) AS CogsMinor
            FROM AllCategories ac
            LEFT JOIN Sold sd ON sd.CategoryId = ac.CategoryId AND sd.CategoryName = ac.CategoryName
            LEFT JOIN Ret rt ON rt.CategoryId = ac.CategoryId AND rt.CategoryName = ac.CategoryName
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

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

public sealed class ReportRepository : IReportRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public ReportRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<DashboardKpis> GetDashboardKpisAsync(string businessDateLocal, DateTime todayLocal, CancellationToken cancellationToken = default)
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
            WHERE SaleDate = @Date;
            """,
            new { Date = businessDateLocal }).ConfigureAwait(false);

        var returnsMinor = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(SUM(TotalRefundMinor), 0)
            FROM Returns
            WHERE ReturnDate = @Date AND ReturnType = 1;
            """,
            new { Date = businessDateLocal }).ConfigureAwait(false);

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
        var grossProfit = netSales - salesStats.Cogs;

        return new DashboardKpis(
            businessDateLocal,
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
            SELECT SaleDate,
                   COUNT(*) AS Transactions,
                   COALESCE(SUM(SubtotalMinor), 0) AS GrossSalesMinor,
                   COALESCE(SUM(ItemDiscountTotalMinor + BillDiscountMinor), 0) AS DiscountsMinor,
                   COALESCE(SUM(TotalMinor), 0) AS NetSalesMinor,
                   COALESCE(SUM(TotalCogsMinor), 0) AS CogsMinor
            FROM Sales
            WHERE SaleDate >= @From AND SaleDate <= @To
            GROUP BY SaleDate
            ORDER BY SaleDate DESC;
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
            SELECT si.ProductId, si.ProductName, si.Sku,
                   COALESCE(SUM(si.QuantityMilli), 0) AS QuantitySoldMilli,
                   COALESCE(SUM(si.LineTotalMinor), 0) AS NetSalesMinor,
                   COALESCE(SUM(si.CogsMinor), 0) AS CogsMinor
            FROM SaleItems si
            INNER JOIN Sales s ON s.SaleId = si.SaleId
            WHERE s.SaleDate >= @From AND s.SaleDate <= @To
              AND (@ProductId IS NULL OR si.ProductId = @ProductId)
            GROUP BY si.ProductId, si.ProductName, si.Sku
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
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT p.Method, COUNT(*) AS Cnt, COALESCE(SUM(p.AmountMinor), 0) AS TotalMinor
            FROM Payments p
            INNER JOIN Sales s ON s.SaleId = p.SaleId
            WHERE s.SaleDate >= @From AND s.SaleDate <= @To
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
                   CAST(ROUND(ABS(m.QuantityChangeMilli) * m.UnitCostMinor / 1000.0) AS INTEGER) AS LossValueMinor,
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
}

using System.Drawing;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

/// <summary>
/// V2 Module 01 — Owner/Manager Dashboard with date presets, live KPIs,
/// native GDI+ sales trend chart, top products, and recent activity.
/// </summary>
public sealed class DashboardView : UserControl
{
    private readonly AppServices _services;
    private readonly Action<InventoryInitialMode> _openInventory;
    private readonly DateRangePresetBar _rangeBar;
    private readonly Label _revenueLbl = new();
    private readonly Label _profitLbl = new();
    private readonly Label _txLbl = new();
    private readonly Label _avgBillLbl = new();
    private readonly Label _cashLbl = new();
    private readonly Label _cardLbl = new();
    private readonly Label _lowStockLbl = new();
    private readonly Label _expiryLbl = new();
    private readonly SalesTrendChart _chart;
    private readonly DataGridView _topProductsGrid;
    private readonly DataGridView _activityGrid;

    public DashboardView(AppServices services, Action<InventoryInitialMode> openInventory)
    {
        _services = services;
        _openInventory = openInventory;

        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        _rangeBar = new DateRangePresetBar(initialPresetIndex: 2); // Default: This Week
        _rangeBar.RangeChanged += async (from, to) => await LoadAsync(from, to);

        // KPI strip (8 live verified metrics)
        var kpiPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 96,
            BackColor = XonitTheme.Background,
            Padding = new Padding(0, 10, 0, 0),
            WrapContents = true
        };
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Sales Revenue", _revenueLbl, XonitTheme.Primary, XonitTheme.PrimarySoft, 155, 76));
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Gross Profit", _profitLbl, XonitTheme.SuccessText, XonitTheme.SuccessSoft, 150, 76));
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Transactions", _txLbl, XonitTheme.DarkNavy, XonitTheme.SurfaceMuted, 118, 76));
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Avg. Bill", _avgBillLbl, XonitTheme.Primary, XonitTheme.PrimarySoft, 130, 76));
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Cash Collected", _cashLbl, XonitTheme.SuccessText, XonitTheme.SuccessSoft, 145, 76));
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Card Collected", _cardLbl, XonitTheme.DarkNavy, XonitTheme.SurfaceMuted, 145, 76));

        var lowCard = XonitTheme.CreateKpiCard("Low Stock", _lowStockLbl, XonitTheme.Warning, XonitTheme.WarningSoft, 110, 76);
        var expCard = XonitTheme.CreateKpiCard("Expiry Alerts", _expiryLbl, XonitTheme.Danger, XonitTheme.DangerSoft, 116, 76);
        WireClick(lowCard, () => _openInventory(InventoryInitialMode.LowStockAlerts));
        WireClick(expCard, () => _openInventory(InventoryInitialMode.ExpiryAlerts));
        kpiPanel.Controls.Add(lowCard);
        kpiPanel.Controls.Add(expCard);

        // Sales chart card
        var chartCard = XonitTheme.CreateCard(new Padding(14));
        chartCard.Dock = DockStyle.Top;
        chartCard.Height = 220;
        chartCard.Controls.Add(new Label
        {
            Text = "NET SALES TREND",
            Dock = DockStyle.Top,
            Height = 22,
            Font = XonitTheme.SmallBoldFont,
            ForeColor = XonitTheme.TextSecondary
        });
        _chart = new SalesTrendChart { Dock = DockStyle.Fill };
        chartCard.Controls.Add(_chart);

        // Bottom 2-column grid layout (Top Products + Recent Activity)
        var bottomSplit = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = XonitTheme.Background
        };
        bottomSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52f));
        bottomSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48f));

        var topProdCard = XonitTheme.CreateCard(new Padding(10));
        topProdCard.Dock = DockStyle.Fill;
        topProdCard.Margin = new Padding(0, 0, 6, 0);
        topProdCard.Controls.Add(new Label
        {
            Text = "TOP SELLING PRODUCTS",
            Dock = DockStyle.Top,
            Height = 24,
            Font = XonitTheme.SmallBoldFont,
            ForeColor = XonitTheme.TextSecondary
        });
        _topProductsGrid = XonitTheme.CreateStyledGrid();
        _topProductsGrid.Columns.Add("Product", "PRODUCT");
        _topProductsGrid.Columns.Add("Qty", "QTY");
        _topProductsGrid.Columns.Add("Sales", "NET SALES");
        _topProductsGrid.Columns.Add("Profit", "PROFIT");
        topProdCard.Controls.Add(_topProductsGrid);

        var activityCard = XonitTheme.CreateCard(new Padding(10));
        activityCard.Dock = DockStyle.Fill;
        activityCard.Margin = new Padding(6, 0, 0, 0);
        activityCard.Controls.Add(new Label
        {
            Text = "RECENT STOCK & SALES ACTIVITY",
            Dock = DockStyle.Top,
            Height = 24,
            Font = XonitTheme.SmallBoldFont,
            ForeColor = XonitTheme.TextSecondary
        });
        _activityGrid = XonitTheme.CreateStyledGrid();
        _activityGrid.Columns.Add("Time", "TIME");
        _activityGrid.Columns.Add("Type", "ACTIVITY");
        _activityGrid.Columns.Add("Detail", "REF / QTY");
        activityCard.Controls.Add(_activityGrid);

        bottomSplit.Controls.Add(topProdCard, 0, 0);
        bottomSplit.Controls.Add(activityCard, 1, 0);

        Controls.Add(bottomSplit);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        Controls.Add(chartCard);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6 });
        Controls.Add(kpiPanel);
        Controls.Add(_rangeBar);

        Load += async (_, _) => await LoadAsync(_rangeBar.FromDate, _rangeBar.ToDate);
    }

    private static void WireClick(Control root, Action onClick)
    {
        root.Cursor = Cursors.Hand;
        root.Click += (_, _) => onClick();
        foreach (Control child in root.Controls)
        {
            child.Cursor = Cursors.Hand;
            child.Click += (_, _) => onClick();
        }
    }

    private async Task LoadAsync(DateTime fromDate, DateTime toDate)
    {
        var fromStr = fromDate.Date.ToString("yyyy-MM-dd");
        var toStr = toDate.Date.ToString("yyyy-MM-dd");
        var today = DateTime.Today;

        var kpis = await _services.Reports.GetKpisForRangeAsync(fromStr, toStr, today);
        var payments = await _services.Reports.GetPaymentReportAsync(fromStr, toStr);
        var daily = await _services.Reports.GetDailySalesReportAsync(fromStr, toStr);
        var topProducts = await _services.Reports.GetProductSalesReportAsync(fromStr, toStr);
        var movements = await _services.StockMovements.GetByDateRangeAsync(
            fromDate.Date.ToUniversalTime(),
            toDate.Date.AddDays(1).AddTicks(-1).ToUniversalTime(),
            limit: 15);

        _revenueLbl.Text = Money.Format(kpis.RevenueMinor);
        _profitLbl.Text = Money.Format(kpis.GrossProfitMinor);
        _txLbl.Text = kpis.TransactionCount.ToString("N0");
        _avgBillLbl.Text = kpis.TransactionCount > 0 ? Money.Format(kpis.RevenueMinor / kpis.TransactionCount) : "Rs. 0.00";
        _cashLbl.Text = Money.Format(payments.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.TotalMinor));
        _cardLbl.Text = Money.Format(payments.Where(p => p.Method == PaymentMethod.Card).Sum(p => p.TotalMinor));
        _lowStockLbl.Text = kpis.LowStockCount.ToString("N0");
        _expiryLbl.Text = (kpis.ExpiredBatchCount + kpis.CriticalExpiryCount).ToString("N0");

        _chart.SetData(daily.OrderBy(d => d.SaleDate).Select(d => (d.SaleDate, d.NetSalesMinor)).ToList());

        _topProductsGrid.SuspendLayout();
        _topProductsGrid.Rows.Clear();
        foreach (var p in topProducts.Take(10))
        {
            _topProductsGrid.Rows.Add(
                p.ProductName,
                Quantity.Format(p.QuantitySoldMilli),
                Money.Format(p.NetSalesMinor),
                Money.Format(p.GrossProfitMinor));
        }
        _topProductsGrid.ResumeLayout();

        _activityGrid.SuspendLayout();
        _activityGrid.Rows.Clear();
        foreach (var m in movements)
        {
            var local = m.CreatedAtUtc.ToLocalTime();
            _activityGrid.Rows.Add(
                local.ToString("MM-dd HH:mm"),
                m.MovementType.ToString(),
                $"{m.ReferenceId ?? "-"} ({Quantity.Format(m.QuantityChangeMilli)})");
        }
        _activityGrid.ResumeLayout();
    }
}

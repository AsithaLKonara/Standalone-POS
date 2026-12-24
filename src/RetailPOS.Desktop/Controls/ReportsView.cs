using System.Drawing;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

public sealed class ReportsView : UserControl
{
    private readonly AppServices _services;
    private readonly DateTimePicker _fromPicker;
    private readonly DateTimePicker _toPicker;
    private readonly Label _revenueValue = new();
    private readonly Label _txValue = new();
    private readonly Label _profitValue = new();
    private readonly Label _discountValue = new();
    private readonly Label _returnsValue = new();
    private readonly Label _lowStockValue = new();
    private readonly Label _expiryValue = new();

    private readonly DataGridView _dailyGrid;
    private readonly DataGridView _productGrid;
    private readonly DataGridView _paymentGrid;
    private readonly DataGridView _lossGrid;
    private readonly DataGridView _movementGrid;

    public ReportsView(AppServices services, Action<InventoryInitialMode>? onOpenInventoryAlerts = null)
    {
        _services = services;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Date filter bar
        var filterBar = XonitTheme.CreateCard(new Padding(12));
        filterBar.Dock = DockStyle.Top;
        filterBar.Height = 54;
        _fromPicker = new DateTimePicker { Location = new Point(58, 14), Width = 140, Format = DateTimePickerFormat.Short, Value = DateTime.Today.AddDays(-30) };
        _toPicker = new DateTimePicker { Location = new Point(236, 14), Width = 140, Format = DateTimePickerFormat.Short, Value = DateTime.Today };
        var applyBtn = XonitTheme.CreatePrimaryButton("Run Reports", 30);
        applyBtn.Location = new Point(390, 11);
        applyBtn.Width = 120;
        applyBtn.Click += async (_, _) => await LoadReportsAsync();
        filterBar.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("FROM", 14, 18), _fromPicker,
            XonitTheme.CreateFieldLabel("TO", 208, 18), _toPicker,
            applyBtn
        });

        // All 7 KPI cards (Plan.md §4.6); Low Stock & Expiry Alerts jump straight to filtered Inventory view
        var kpiPanel = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 100, BackColor = XonitTheme.Background, Padding = new Padding(0, 8, 0, 4), WrapContents = true };
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Revenue", _revenueValue, XonitTheme.Primary, XonitTheme.PrimarySoft, 155, 76));
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Transactions", _txValue, XonitTheme.DarkNavy, XonitTheme.SurfaceMuted, 120, 76));
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Gross Profit", _profitValue, XonitTheme.Success, XonitTheme.SuccessSoft, 155, 76));
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Discounts", _discountValue, XonitTheme.Warning, XonitTheme.WarningSoft, 130, 76));
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Returns", _returnsValue, XonitTheme.Danger, XonitTheme.DangerSoft, 130, 76));
        var lowStockCard = XonitTheme.CreateKpiCard("Low Stock", _lowStockValue, XonitTheme.Warning, XonitTheme.WarningSoft, 110, 76);
        var expiryCard = XonitTheme.CreateKpiCard("Expiry Alerts", _expiryValue, XonitTheme.Danger, XonitTheme.DangerSoft, 115, 76);
        if (onOpenInventoryAlerts is not null)
        {
            WireClick(lowStockCard, () => onOpenInventoryAlerts(InventoryInitialMode.LowStockAlerts));
            WireClick(expiryCard, () => onOpenInventoryAlerts(InventoryInitialMode.ExpiryAlerts));
        }
        kpiPanel.Controls.Add(lowStockCard);
        kpiPanel.Controls.Add(expiryCard);

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = XonitTheme.BodyFont };

        _dailyGrid = XonitTheme.CreateStyledGrid();
        _dailyGrid.Columns.Add("Date", "DATE");
        _dailyGrid.Columns.Add("Tx", "TRANSACTIONS");
        _dailyGrid.Columns.Add("Gross", "GROSS SALES");
        _dailyGrid.Columns.Add("Discounts", "DISCOUNTS");
        _dailyGrid.Columns.Add("Net", "NET SALES");
        _dailyGrid.Columns.Add("COGS", "ACTUAL COGS");
        _dailyGrid.Columns.Add("Profit", "GROSS PROFIT");

        _productGrid = XonitTheme.CreateStyledGrid();
        _productGrid.Columns.Add("SKU", "SKU");
        _productGrid.Columns.Add("Product", "PRODUCT");
        _productGrid.Columns.Add("Qty", "QTY SOLD");
        _productGrid.Columns.Add("Net", "NET SALES");
        _productGrid.Columns.Add("COGS", "ACTUAL COGS");
        _productGrid.Columns.Add("Profit", "GROSS PROFIT");

        _paymentGrid = XonitTheme.CreateStyledGrid();
        _paymentGrid.Columns.Add("Method", "PAYMENT METHOD");
        _paymentGrid.Columns.Add("Count", "TRANSACTIONS");
        _paymentGrid.Columns.Add("Total", "TOTAL AMOUNT");

        _lossGrid = XonitTheme.CreateStyledGrid();
        _lossGrid.Columns.Add("Date", "DATE (UTC)");
        _lossGrid.Columns.Add("Product", "PRODUCT");
        _lossGrid.Columns.Add("Type", "LOSS TYPE");
        _lossGrid.Columns.Add("Qty", "QTY LOST");
        _lossGrid.Columns.Add("Value", "LOSS VALUE");
        _lossGrid.Columns.Add("Reason", "REASON");

        _movementGrid = XonitTheme.CreateStyledGrid();
        _movementGrid.Columns.Add("Date", "DATE (UTC)");
        _movementGrid.Columns.Add("ProductId", "PRODUCT ID");
        _movementGrid.Columns.Add("Type", "MOVEMENT");
        _movementGrid.Columns.Add("Delta", "QTY CHANGE");
        _movementGrid.Columns.Add("Ref", "REFERENCE");
        _movementGrid.Columns.Add("Reason", "REASON");

        tabs.TabPages.Add(MakeTab("Daily Sales & Profit", _dailyGrid));
        tabs.TabPages.Add(MakeTab("Product Sales", _productGrid));
        tabs.TabPages.Add(MakeTab("Payments", _paymentGrid));
        tabs.TabPages.Add(MakeTab("Inventory Losses", _lossGrid));
        tabs.TabPages.Add(MakeTab("Stock Movements", _movementGrid));

        Controls.Add(tabs);
        Controls.Add(kpiPanel);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        Controls.Add(filterBar);

        Load += async (_, _) => await LoadReportsAsync();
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

    private static TabPage MakeTab(string title, Control grid)
    {
        var page = new TabPage(title) { BackColor = XonitTheme.Surface, Padding = new Padding(4) };
        page.Controls.Add(grid);
        return page;
    }

    private async Task LoadReportsAsync()
    {
        var today = DateTime.Today;
        var fromStr = _fromPicker.Value.Date.ToString("yyyy-MM-dd");
        var toStr = _toPicker.Value.Date.ToString("yyyy-MM-dd");
        var fromUtc = _fromPicker.Value.Date.ToUniversalTime();
        var toUtc = _toPicker.Value.Date.AddDays(1).AddTicks(-1).ToUniversalTime();

        var kpis = await _services.Reports.GetKpisForRangeAsync(fromStr, toStr, today);
        _revenueValue.Text = Money.Format(kpis.RevenueMinor);
        _txValue.Text = kpis.TransactionCount.ToString();
        _profitValue.Text = Money.Format(kpis.GrossProfitMinor);
        _discountValue.Text = Money.Format(kpis.TotalDiscountsMinor);
        _returnsValue.Text = Money.Format(kpis.ReturnsMinor);
        _lowStockValue.Text = kpis.LowStockCount.ToString();
        _expiryValue.Text = (kpis.ExpiredBatchCount + kpis.CriticalExpiryCount).ToString();

        _dailyGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetDailySalesReportAsync(fromStr, toStr))
            _dailyGrid.Rows.Add(r.SaleDate, r.Transactions, Money.Format(r.GrossSalesMinor), Money.Format(r.DiscountsMinor), Money.Format(r.NetSalesMinor), Money.Format(r.CogsMinor), Money.Format(r.GrossProfitMinor));

        _productGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetProductSalesReportAsync(fromStr, toStr))
            _productGrid.Rows.Add(r.Sku, r.ProductName, Quantity.Format(r.QuantitySoldMilli), Money.Format(r.NetSalesMinor), Money.Format(r.CogsMinor), Money.Format(r.GrossProfitMinor));

        _paymentGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetPaymentReportAsync(fromStr, toStr))
            _paymentGrid.Rows.Add(r.Method.ToString(), r.Count, Money.Format(r.TotalMinor));

        _lossGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetLossReportAsync(fromUtc, toUtc))
            _lossGrid.Rows.Add(r.CreatedAtUtc[..10], r.ProductName, r.MovementType.ToString(), Quantity.Format(r.QuantityLostMilli), Money.Format(r.LossValueMinor), r.Reason ?? "-");

        _movementGrid.Rows.Clear();
        foreach (var m in await _services.StockMovements.GetByDateRangeAsync(fromUtc, toUtc))
            _movementGrid.Rows.Add(m.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm"), m.ProductId, m.MovementType.ToString(), Quantity.Format(m.QuantityChangeMilli), m.ReferenceId ?? "-", m.Reason ?? "-");
    }
}

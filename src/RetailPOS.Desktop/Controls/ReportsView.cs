using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

public sealed class ReportsView : UserControl
{
    private readonly AppServices _services;
    private readonly long _currentUserId;
    private readonly DateTimePicker _fromPicker;
    private readonly DateTimePicker _toPicker;
    private readonly TabControl _tabs;
    private readonly Label _revenueValue = new();
    private readonly Label _txValue = new();
    private readonly Label _profitValue = new();
    private readonly Label _discountValue = new();
    private readonly Label _returnsValue = new();
    private readonly Label _lowStockValue = new();
    private readonly Label _expiryValue = new();

    private readonly DataGridView _dailyGrid;
    private readonly DataGridView _productGrid;
    private readonly DataGridView _cashierGrid;
    private readonly DataGridView _categoryGrid;
    private readonly DataGridView _paymentGrid;
    private readonly DataGridView _valuationGrid;
    private readonly DataGridView _deadStockGrid;
    private readonly DataGridView _lossGrid;
    private readonly DataGridView _movementGrid;

    public ReportsView(AppServices services, Action<InventoryInitialMode>? onOpenInventoryAlerts = null, long currentUserId = 1)
    {
        _services = services;
        _currentUserId = currentUserId;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Date filter & touch export bar (wrapping flow so zero clipping on 1366x768)
        var filterBar = XonitTheme.CreateCard(new Padding(10, 8, 10, 8));
        filterBar.Dock = DockStyle.Top;
        filterBar.AutoSize = true;
        filterBar.AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var filterFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            BackColor = XonitTheme.Surface,
            Margin = Padding.Empty
        };

        var fromLbl = new Label { Text = "FROM", AutoSize = true, ForeColor = XonitTheme.TextSecondary, Font = XonitTheme.SmallBoldFont, Margin = new Padding(4, 13, 4, 4) };
        _fromPicker = new DateTimePicker { Width = 128, Format = DateTimePickerFormat.Short, Value = DateTime.Today.AddDays(-30), Margin = new Padding(0, 8, 10, 4) };
        var toLbl = new Label { Text = "TO", AutoSize = true, ForeColor = XonitTheme.TextSecondary, Font = XonitTheme.SmallBoldFont, Margin = new Padding(0, 13, 4, 4) };
        _toPicker = new DateTimePicker { Width = 128, Format = DateTimePickerFormat.Short, Value = DateTime.Today, Margin = new Padding(0, 8, 12, 4) };

        var applyBtn = XonitTheme.CreatePrimaryButton("Run Reports", 42);
        applyBtn.Width = 120;
        applyBtn.Margin = new Padding(0, 0, 8, 4);
        applyBtn.Click += async (_, _) => await LoadReportsAsync();

        var exportBtn = XonitTheme.CreateSecondaryButton("CSV Export", 42);
        exportBtn.Width = 110;
        exportBtn.Margin = new Padding(0, 0, 8, 4);
        exportBtn.Click += (_, _) => ExportActiveTabToCsv();

        var htmlBtn = XonitTheme.CreateSecondaryButton("HTML / Print", 42);
        htmlBtn.Width = 116;
        htmlBtn.Margin = new Padding(0, 0, 8, 4);
        htmlBtn.Click += async (_, _) => await ExportActiveTabToHtmlAsync();

        var xReportBtn = XonitTheme.CreateSecondaryButton("X-Report", 42);
        xReportBtn.Width = 96;
        xReportBtn.Margin = new Padding(0, 0, 8, 4);
        xReportBtn.Click += async (_, _) => await ShowXReportAsync();

        var zReportBtn = XonitTheme.CreateSecondaryButton("Z-Report", 42);
        zReportBtn.Width = 96;
        zReportBtn.Margin = new Padding(0, 0, 8, 4);
        zReportBtn.Click += async (_, _) => await RunZReportAsync();

        var ramisBtn = XonitTheme.CreateSecondaryButton("RAMIS JSON", 42);
        ramisBtn.Width = 112;
        ramisBtn.Margin = new Padding(0, 0, 0, 4);
        ramisBtn.Click += async (_, _) => await ExportRamisJsonAsync();

        filterFlow.Controls.AddRange(new Control[]
        {
            fromLbl, _fromPicker, toLbl, _toPicker,
            applyBtn, exportBtn, htmlBtn, xReportBtn, zReportBtn, ramisBtn
        });
        filterBar.Controls.Add(filterFlow);

        // 7 KPI cards (Low Stock & Expiry Alerts jump straight to filtered Inventory view)
        var kpiPanel = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 96, BackColor = XonitTheme.Background, Padding = new Padding(0, 8, 0, 4), WrapContents = true };
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Net Revenue", _revenueValue, XonitTheme.Primary, XonitTheme.PrimarySoft, 155, 76));
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Transactions", _txValue, XonitTheme.DarkNavy, XonitTheme.SurfaceMuted, 120, 76));
        kpiPanel.Controls.Add(XonitTheme.CreateKpiCard("Gross Profit", _profitValue, XonitTheme.SuccessText, XonitTheme.SuccessSoft, 155, 76));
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

        _tabs = new TabControl { Dock = DockStyle.Fill, Font = XonitTheme.BodyFont };

        _dailyGrid = MakeGrid(("Date", "DATE"), ("Tx", "TRANSACTIONS"), ("Gross", "GROSS SALES"), ("Discounts", "DISCOUNTS"), ("Net", "NET SALES"), ("COGS", "ACTUAL COGS"), ("Profit", "GROSS PROFIT"));
        _productGrid = MakeGrid(("SKU", "SKU"), ("Product", "PRODUCT"), ("Qty", "QTY SOLD"), ("Net", "NET SALES"), ("COGS", "ACTUAL COGS"), ("Profit", "GROSS PROFIT"));
        _cashierGrid = MakeGrid(("Cashier", "CASHIER"), ("Tx", "TRANSACTIONS"), ("Sales", "NET SALES"), ("COGS", "ACTUAL COGS"), ("Profit", "GROSS PROFIT"));
        _categoryGrid = MakeGrid(("Category", "CATEGORY"), ("Qty", "QTY SOLD"), ("Sales", "NET SALES"), ("COGS", "ACTUAL COGS"), ("Profit", "GROSS PROFIT"));
        _paymentGrid = MakeGrid(("Method", "PAYMENT METHOD"), ("Count", "TRANSACTIONS"), ("Total", "TOTAL AMOUNT"));
        _valuationGrid = MakeGrid(("SKU", "SKU"), ("Product", "PRODUCT"), ("Qty", "SELLABLE QTY"), ("Value", "STOCK VALUE (COST)"));
        _deadStockGrid = MakeGrid(("SKU", "SKU"), ("Product", "PRODUCT"), ("Qty", "IDLE QTY"), ("Value", "TIED-UP VALUE"));
        _lossGrid = MakeGrid(("Date", "DATE (UTC)"), ("Product", "PRODUCT"), ("Type", "LOSS TYPE"), ("Qty", "QTY LOST"), ("Value", "LOSS VALUE"), ("Reason", "REASON"));
        _movementGrid = MakeGrid(("Date", "DATE (UTC)"), ("ProductId", "PRODUCT ID"), ("Type", "MOVEMENT"), ("Delta", "QTY CHANGE"), ("Ref", "REFERENCE"), ("Reason", "REASON"));

        _tabs.TabPages.Add(MakeTab("Daily Sales & Profit", _dailyGrid));
        _tabs.TabPages.Add(MakeTab("Product Sales", _productGrid));
        _tabs.TabPages.Add(MakeTab("By Cashier", _cashierGrid));
        _tabs.TabPages.Add(MakeTab("By Category", _categoryGrid));
        _tabs.TabPages.Add(MakeTab("Payments", _paymentGrid));
        _tabs.TabPages.Add(MakeTab("Inventory Valuation", _valuationGrid));
        _tabs.TabPages.Add(MakeTab("Dead Stock", _deadStockGrid));
        _tabs.TabPages.Add(MakeTab("Inventory Losses", _lossGrid));
        _tabs.TabPages.Add(MakeTab("Stock Movements", _movementGrid));

        Controls.Add(_tabs);
        Controls.Add(kpiPanel);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        Controls.Add(filterBar);

        Load += async (_, _) => await LoadReportsAsync();
    }

    private static DataGridView MakeGrid(params (string Name, string Header)[] columns)
    {
        var grid = XonitTheme.CreateStyledGrid();
        foreach (var (name, header) in columns)
            grid.Columns.Add(name, header);
        return grid;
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
        var page = new TabPage(title) { BackColor = XonitTheme.Surface, Padding = new Padding(4), Tag = grid };
        page.Controls.Add(grid);
        return page;
    }

    private void ExportActiveTabToCsv()
    {
        if (_tabs.SelectedTab?.Tag is not DataGridView grid) return;
        using var sfd = new SaveFileDialog
        {
            Filter = "CSV File (*.csv)|*.csv",
            FileName = $"XONIT_{_tabs.SelectedTab.Text.Replace(" ", "_").Replace("&", "and")}_{DateTime.Today:yyyyMMdd}.csv"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        var headers = grid.Columns.Cast<DataGridViewColumn>().Select(c => c.HeaderText).ToList();
        var rows = grid.Rows.Cast<DataGridViewRow>()
            .Select(r => (IReadOnlyList<string?>)r.Cells.Cast<DataGridViewCell>().Select(c => c.Value?.ToString()).ToList())
            .ToList();

        CsvExportService.WriteCsvFile(sfd.FileName, headers, rows);
        MessageBox.Show($"Exported {rows.Count} row(s) to:\n{sfd.FileName}", "CSV Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task ExportActiveTabToHtmlAsync()
    {
        if (_tabs.SelectedTab?.Tag is not DataGridView grid) return;
        using var sfd = new SaveFileDialog
        {
            Filter = "HTML Print Report (*.html)|*.html",
            FileName = $"XONIT_{_tabs.SelectedTab.Text.Replace(" ", "_").Replace("&", "and")}_{DateTime.Today:yyyyMMdd}.html"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        var storeName = await _services.Settings.GetValueAsync("store.name") ?? "XONIT Retail Store";
        var storeTin = await _services.GetStoreTinAsync();
        var headers = grid.Columns.Cast<DataGridViewColumn>().Select(c => c.HeaderText).ToList();
        var rows = grid.Rows.Cast<DataGridViewRow>()
            .Select(r => (IReadOnlyList<string?>)r.Cells.Cast<DataGridViewCell>().Select(c => c.Value?.ToString()).ToList())
            .ToList();

        var html = HtmlReportExporter.BuildTableReportHtml(
            storeName,
            storeTin,
            _tabs.SelectedTab.Text,
            $"{_fromPicker.Value:yyyy-MM-dd} to {_toPicker.Value:yyyy-MM-dd}",
            headers,
            rows,
            new[] { ("Net Revenue", _revenueValue.Text), ("Gross Profit", _profitValue.Text), ("Transactions", _txValue.Text) });
        HtmlReportExporter.WriteHtmlFile(sfd.FileName, html);
        MessageBox.Show($"Print-ready HTML report saved to:\n{sfd.FileName}\n\nOpen in any browser and use Print → Save as PDF.", "HTML Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task ShowXReportAsync()
    {
        var todayStr = DateTime.Today.ToString("yyyy-MM-dd");
        var session = await _services.CashSessionService.GetOpenSessionAsync(_services.ActiveTerminalId);
        var x = await _services.ZReports.BuildXReportAsync(todayStr, session?.CashSessionId);
        MessageBox.Show(
            $"X-REPORT ({x.ZReportNumber})\nDate: {x.BusinessDate}\n\n" +
            $"Gross Sales: {Money.Format(x.GrossSalesMinor)}\n" +
            $"Discounts: {Money.Format(x.DiscountsMinor)}\n" +
            $"Returns: {Money.Format(x.ReturnsMinor)}\n" +
            $"Net Sales: {Money.Format(x.NetSalesMinor)}\n" +
            $"VAT Total: {Money.Format(x.VatTotalMinor)}\n" +
            $"Voids: {x.VoidCount} ({Money.Format(x.VoidTotalMinor)})\n" +
            $"Expected Cash: {Money.Format(x.ExpectedCashMinor)}",
            "X-Report (Mid-Day Summary)",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private async Task RunZReportAsync()
    {
        var todayStr = DateTime.Today.ToString("yyyy-MM-dd");
        var session = await _services.CashSessionService.GetOpenSessionAsync(_services.ActiveTerminalId);
        long expectedMinor;
        if (session is not null)
        {
            expectedMinor = await _services.CashSessionService.GetExpectedCashAsync(session.CashSessionId);
        }
        else
        {
            var cashPayments = await _services.Reports.GetPaymentReportAsync(todayStr, todayStr, PaymentMethod.Cash);
            expectedMinor = cashPayments.Sum(p => p.TotalMinor);
        }

        using var pad = new RetailPOS.Desktop.Components.TouchNumericDialog("Blind Cash Count — Actual Drawer Cash (Rs.)", "0.00", allowDecimal: true);
        if (pad.ShowDialog(this) != DialogResult.OK) return;
        decimal.TryParse(pad.ValueText, out var actual);
        var actualMinor = Money.ToMinorUnits(Math.Max(0m, actual));

        var z = await _services.ZReports.CloseAndSaveZReportAsync(
            todayStr,
            _services.ActiveTerminalId,
            session?.CashSessionId,
            userId: _currentUserId,
            actualCashMinor: actualMinor,
            expectedCashMinor: expectedMinor);

        MessageBox.Show(
            $"Z-REPORT CLOSED & ARCHIVED ({z.ZReportNumber})\nDate: {z.BusinessDate}\n\n" +
            $"Gross Sales: {Money.Format(z.GrossSalesMinor)}\n" +
            $"Discounts: {Money.Format(z.DiscountsMinor)}\n" +
            $"Returns: {Money.Format(z.ReturnsMinor)}\n" +
            $"Net Sales: {Money.Format(z.NetSalesMinor)}\n" +
            $"VAT Total: {Money.Format(z.VatTotalMinor)}\n" +
            $"Voids: {z.VoidCount} ({Money.Format(z.VoidTotalMinor)})\n" +
            $"Expected Cash: {Money.Format(z.ExpectedCashMinor)}\n" +
            $"Actual Cash: {Money.Format(z.ActualCashMinor)}\n" +
            $"Variance: {Money.Format(z.VarianceMinor)}\n\n" +
            $"Committed to tamper-evident Electronic Journal.",
            "Z-Report Saved",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private async Task ExportRamisJsonAsync()
    {
        using var sfd = new SaveFileDialog
        {
            Filter = "IRD RAMIS JSON (*.json)|*.json",
            FileName = $"XONIT_RAMIS_{_fromPicker.Value:yyyyMMdd}_{_toPicker.Value:yyyyMMdd}.json"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        var profile = await _services.GetStoreProfileAsync();
        var fromStr = _fromPicker.Value.Date.ToString("yyyy-MM-dd");
        var toStr = _toPicker.Value.Date.ToString("yyyy-MM-dd");
        var sales = await _services.Sales.GetByDateRangeAsync(fromStr, toStr, limit: 1000);
        var lastEj = (await _services.ElectronicJournal.GetRecentAsync(1)).FirstOrDefault()?.EntryHash ?? "GENESIS";

        var payloads = sales
            .Where(s => s.Status != Core.Enums.SaleStatus.Voided)
            .Select(s =>
            {
                var vat = TaxCalculator.Calculate(s.TotalMinor, TaxCalculator.StandardVatBasisPoints, isTaxInclusive: true);
                return new FiscalInvoicePayload(
                    profile.StoreName,
                    profile.Tin ?? string.Empty,
                    null,
                    null,
                    s.ReceiptNumber,
                    s.ReceiptNumber,
                    s.SaleDateLocal,
                    vat.NetExclVatMinor,
                    vat.VatMinor,
                    vat.GrossInclVatMinor,
                    "LKR",
                    lastEj);
            }).ToList();

        var json = new RamisComplianceExporter().ExportJsonBundle(payloads, DateTime.UtcNow);
        await File.WriteAllTextAsync(sfd.FileName, json);
        MessageBox.Show($"Exported {payloads.Count} invoice(s) in IRD-RAMIS-1.0 JSON format to:\n{sfd.FileName}", "RAMIS Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

        _dailyGrid.SuspendLayout();
        _dailyGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetDailySalesReportAsync(fromStr, toStr))
            _dailyGrid.Rows.Add(r.SaleDate, r.Transactions, Money.Format(r.GrossSalesMinor), Money.Format(r.DiscountsMinor), Money.Format(r.NetSalesMinor), Money.Format(r.CogsMinor), Money.Format(r.GrossProfitMinor));
        _dailyGrid.ResumeLayout();

        _productGrid.SuspendLayout();
        _productGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetProductSalesReportAsync(fromStr, toStr))
            _productGrid.Rows.Add(r.Sku, r.ProductName, Quantity.Format(r.QuantitySoldMilli), Money.Format(r.NetSalesMinor), Money.Format(r.CogsMinor), Money.Format(r.GrossProfitMinor));
        _productGrid.ResumeLayout();

        _cashierGrid.SuspendLayout();
        _cashierGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetSalesByCashierReportAsync(fromStr, toStr))
            _cashierGrid.Rows.Add(r.CashierName, r.Transactions, Money.Format(r.NetSalesMinor), Money.Format(r.CogsMinor), Money.Format(r.GrossProfitMinor));
        _cashierGrid.ResumeLayout();

        _categoryGrid.SuspendLayout();
        _categoryGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetSalesByCategoryReportAsync(fromStr, toStr))
            _categoryGrid.Rows.Add(r.CategoryName, Quantity.Format(r.QuantitySoldMilli), Money.Format(r.NetSalesMinor), Money.Format(r.CogsMinor), Money.Format(r.GrossProfitMinor));
        _categoryGrid.ResumeLayout();

        _paymentGrid.SuspendLayout();
        _paymentGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetPaymentReportAsync(fromStr, toStr))
            _paymentGrid.Rows.Add(r.Method.ToString(), r.Count, Money.Format(r.TotalMinor));
        _paymentGrid.ResumeLayout();

        _valuationGrid.SuspendLayout();
        _valuationGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetInventoryValuationAsync(today))
            _valuationGrid.Rows.Add(r.Sku, r.ProductName, Quantity.Format(r.QuantityMilli), Money.Format(r.TotalValueMinor));
        _valuationGrid.ResumeLayout();

        _deadStockGrid.SuspendLayout();
        _deadStockGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetDeadStockReportAsync(fromStr, toStr, today))
            _deadStockGrid.Rows.Add(r.Sku, r.ProductName, Quantity.Format(r.AvailableStockMilli), Money.Format(r.StockValueMinor));
        _deadStockGrid.ResumeLayout();

        _lossGrid.SuspendLayout();
        _lossGrid.Rows.Clear();
        foreach (var r in await _services.Reports.GetLossReportAsync(fromUtc, toUtc))
            _lossGrid.Rows.Add(r.CreatedAtUtc[..10], r.ProductName, r.MovementType.ToString(), Quantity.Format(r.QuantityLostMilli), Money.Format(r.LossValueMinor), r.Reason ?? "-");
        _lossGrid.ResumeLayout();

        _movementGrid.SuspendLayout();
        _movementGrid.Rows.Clear();
        foreach (var m in await _services.StockMovements.GetByDateRangeAsync(fromUtc, toUtc))
            _movementGrid.Rows.Add(m.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm"), m.ProductId, m.MovementType.ToString(), Quantity.Format(m.QuantityChangeMilli), m.ReferenceId ?? "-", m.Reason ?? "-");
        _movementGrid.ResumeLayout();
    }
}

using System.Drawing;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Forms;

namespace RetailPOS.Desktop.Controls;

public enum InventoryInitialMode
{
    AllBatches = 0,
    LowStockAlerts = 1,
    ExpiryAlerts = 2
}

public sealed class InventoryView : UserControl
{
    private readonly AppServices _services;
    private readonly User _user;
    private readonly DataGridView _grid;
    private readonly ComboBox _expiryFilterCombo;
    private readonly TextBox _scanSearchBox;
    private readonly Label _expiredValueLabel;
    private readonly Label _alertCountLabel;
    private IReadOnlyList<StockBatch> _batches = Array.Empty<StockBatch>();

    public InventoryView(AppServices services, User user, InventoryInitialMode initialMode = InventoryInitialMode.AllBatches)
    {
        _services = services;
        _user = user;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Top KPI strip
        var kpiStrip = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 92, BackColor = XonitTheme.Background };
        _alertCountLabel = new Label();
        _expiredValueLabel = new Label();
        kpiStrip.Controls.Add(XonitTheme.CreateKpiCard("Expiring / Expired (60d)", _alertCountLabel, XonitTheme.Warning, XonitTheme.WarningSoft, 220, 78));
        kpiStrip.Controls.Add(XonitTheme.CreateKpiCard("Expired Stock Value", _expiredValueLabel, XonitTheme.Danger, XonitTheme.DangerSoft, 220, 78));

        // Toolbar card
        var toolbar = XonitTheme.CreateCard(new Padding(10));
        toolbar.Dock = DockStyle.Top;
        toolbar.Height = 54;

        var refreshBtn = XonitTheme.CreateSecondaryButton("Refresh Alerts", 32);
        refreshBtn.Location = new Point(10, 10);
        refreshBtn.Width = 115;
        refreshBtn.Click += async (_, _) => await LoadExpiryAlertsAsync();

        var receiveBtn = XonitTheme.CreatePrimaryButton("+ Receive Batch", 32);
        receiveBtn.Location = new Point(133, 10);
        receiveBtn.Width = 128;
        receiveBtn.Click += async (_, _) => await OpenReceiveBatchDialogAsync();

        var lossBtn = XonitTheme.CreateDangerButton("Record Loss", 32);
        lossBtn.Location = new Point(269, 10);
        lossBtn.Width = 110;
        lossBtn.Click += async (_, _) => await OpenLossDialogAsync();

        var adjustBtn = XonitTheme.CreateSecondaryButton("Adjust Stock", 32);
        adjustBtn.Location = new Point(387, 10);
        adjustBtn.Width = 108;
        adjustBtn.Click += async (_, _) => await OpenAdjustDialogAsync();

        var blockBtn = XonitTheme.CreateSecondaryButton("Block Batch", 32);
        blockBtn.Location = new Point(503, 10);
        blockBtn.Width = 104;
        blockBtn.Click += async (_, _) => await BlockSelectedBatchAsync();

        var custReturnBtn = XonitTheme.CreateSecondaryButton("Customer Return", 32);
        custReturnBtn.Location = new Point(615, 10);
        custReturnBtn.Width = 122;
        custReturnBtn.Click += async (_, _) => await OpenCustomerReturnDialogAsync();

        var transferBtn = XonitTheme.CreateSecondaryButton("Transfer", 32);
        transferBtn.Location = new Point(745, 10);
        transferBtn.Width = 76;
        transferBtn.Click += async (_, _) => await OpenTransferDialogAsync();

        var countBtn = XonitTheme.CreateSecondaryButton("Stock Count", 32);
        countBtn.Location = new Point(829, 10);
        countBtn.Width = 94;
        countBtn.Click += async (_, _) => await OpenStockCountDialogAsync();

        _expiryFilterCombo = new ComboBox { Location = new Point(931, 13), Width = 158, DropDownStyle = ComboBoxStyle.DropDownList };
        _expiryFilterCombo.Items.AddRange(new object[]
        {
            "All Active Batches",
            "Expiring / Expired (60d)",
            "Expired Only",
            "Critical (<= 7d)",
            "Warning (<= 30d)",
            "Upcoming (<= 60d)",
            "Normal (> 60d)",
            "No Expiry Date"
        });
        _expiryFilterCombo.SelectedIndex = initialMode == InventoryInitialMode.ExpiryAlerts ? 1 : 0;
        _expiryFilterCombo.SelectedIndexChanged += async (_, _) => await LoadExpiryAlertsAsync();

        _scanSearchBox = new TextBox
        {
            Location = new Point(10, 52),
            Width = 340,
            PlaceholderText = "Scan barcode or search batch / product name..."
        };
        _scanSearchBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await LoadExpiryAlertsAsync();
                _scanSearchBox.SelectAll();
            }
        };
        var scanSearchBtn = XonitTheme.CreatePrimaryButton("Search", 30);
        scanSearchBtn.Location = new Point(358, 49);
        scanSearchBtn.Width = 86;
        scanSearchBtn.Click += async (_, _) => { await LoadExpiryAlertsAsync(); _scanSearchBox.SelectAll(); };

        var scanClearBtn = XonitTheme.CreateSecondaryButton("Clear", 30);
        scanClearBtn.Location = new Point(450, 49);
        scanClearBtn.Width = 72;
        scanClearBtn.Click += async (_, _) => { _scanSearchBox.Clear(); await LoadExpiryAlertsAsync(); };

        toolbar.Height = 90;
        toolbar.Controls.AddRange(new Control[] { refreshBtn, receiveBtn, lossBtn, adjustBtn, blockBtn, custReturnBtn, transferBtn, countBtn, _expiryFilterCombo, _scanSearchBox, scanSearchBtn, scanClearBtn });

        var gridCard = XonitTheme.CreateCard(new Padding(1));
        gridCard.Dock = DockStyle.Fill;
        _grid = XonitTheme.CreateStyledGrid();
        _grid.Columns.Add("Batch", "BATCH #");
        _grid.Columns.Add("Product", "PRODUCT");
        _grid.Columns.Add("Remaining", "REMAINING");
        _grid.Columns.Add("Cost", "UNIT COST");
        _grid.Columns.Add("Value", "BATCH VALUE");
        _grid.Columns.Add("Expiry", "EXPIRY DATE");
        _grid.Columns.Add("ExpiryStatus", "EXPIRY STATUS");
        _grid.Columns.Add("Status", "BATCH STATUS");
        gridCard.Controls.Add(_grid);

        Controls.Add(gridCard);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        Controls.Add(toolbar);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6 });
        Controls.Add(kpiStrip);

        Load += async (_, _) => await LoadExpiryAlertsAsync();
    }

    private StockBatch? GetSelected()
    {
        if (_grid.SelectedRows.Count == 0) return null;
        var idx = _grid.SelectedRows[0].Index;
        return idx >= 0 && idx < _batches.Count ? _batches[idx] : null;
    }

    private async Task LoadExpiryAlertsAsync()
    {
        var filterOption = _expiryFilterCombo.SelectedIndex switch
        {
            1 => ExpiryFilterOption.ExpiringOrExpired60,
            2 => ExpiryFilterOption.Expired,
            3 => ExpiryFilterOption.Critical7,
            4 => ExpiryFilterOption.Warning30,
            5 => ExpiryFilterOption.Upcoming60,
            6 => ExpiryFilterOption.Normal,
            7 => ExpiryFilterOption.NoExpiry,
            _ => ExpiryFilterOption.All
        };

        _batches = await _services.InventoryService.SearchBatchesAsync(
            new BatchFilterQuery { ExpiryFilter = filterOption, IncludeDepleted = false },
            DateTime.Today);

        var rawSearch = _scanSearchBox?.Text.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(rawSearch))
        {
            var effective = rawSearch;
            var analysis = RetailPOS.Application.Services.BarcodeIntelligenceEngine.Analyze(rawSearch);
            if (!string.IsNullOrEmpty(analysis.LookupBarcode) && analysis.Format is Core.Enums.BarcodeFormat.Gs1128 or Core.Enums.BarcodeFormat.Gtin14)
                effective = analysis.LookupBarcode;

            var matchedProduct = await _services.Products.GetByBarcodeAsync(effective);
            _batches = matchedProduct is not null
                ? _batches.Where(b => b.ProductId == matchedProduct.ProductId).ToList()
                : _batches.Where(b =>
                    (b.ProductName?.Contains(effective, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (b.BatchNumber?.Contains(effective, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        }

        _grid.SuspendLayout();
        _grid.Rows.Clear();
        foreach (var b in _batches)
        {
            var status = b.GetExpiryStatus(DateTime.Today);
            var batchValue = Quantity.MultiplyPriceByQuantity(b.UnitCostMinor, b.RemainingQuantityMilli);

            var rowIdx = _grid.Rows.Add(
                b.BatchNumber,
                b.ProductName ?? b.ProductId.ToString(),
                Quantity.Format(b.RemainingQuantityMilli),
                Money.Format(b.UnitCostMinor),
                Money.Format(batchValue),
                b.ExpiryDate?.ToString("yyyy-MM-dd") ?? "None",
                status.ToString(),
                b.Status.ToString());

            var cell = _grid.Rows[rowIdx].Cells["ExpiryStatus"];
            if (status == ExpiryStatus.Expired) { cell.Style.ForeColor = XonitTheme.Danger; cell.Style.BackColor = XonitTheme.DangerSoft; }
            else if (status == ExpiryStatus.Critical) { cell.Style.ForeColor = XonitTheme.Warning; cell.Style.BackColor = XonitTheme.WarningSoft; }
            else if (status == ExpiryStatus.Normal) { cell.Style.ForeColor = XonitTheme.Success; cell.Style.BackColor = XonitTheme.SuccessSoft; }
        }
        _grid.ResumeLayout();

        var summary = await _services.InventoryService.GetAlertSummaryAsync(DateTime.Today);
        _alertCountLabel.Text = (summary.ExpiredBatchCount + summary.CriticalExpiryCount + summary.WarningExpiryCount + summary.UpcomingExpiryCount).ToString();
        _expiredValueLabel.Text = Money.Format(summary.ExpiredStockValueMinor);
    }

    private async Task BlockSelectedBatchAsync()
    {
        var b = GetSelected();
        if (b is null) return;
        await _services.InventoryService.BlockBatchAsync(b.BatchId);
        await LoadExpiryAlertsAsync();
    }

    private async Task OpenLossDialogAsync()
    {
        var b = GetSelected();
        if (b is null) { MessageBox.Show("Select a batch first.", "Record Loss", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }

        using var dlg = XonitTheme.CreateModalDialog($"Record Loss — {b.BatchNumber}", 380, 260);
        var typeCombo = new ComboBox { Location = new Point(20, 42), Width = 336, DropDownStyle = ComboBoxStyle.DropDownList };
        typeCombo.Items.AddRange(new object[] { "Damaged Goods", "Expired Goods" });
        typeCombo.SelectedIndex = b.GetExpiryStatus(DateTime.Today) == ExpiryStatus.Expired ? 1 : 0;

        var qtyBox = new TextBox { Location = new Point(20, 96), Width = 336, Text = "1" };
        var reasonBox = new TextBox { Location = new Point(20, 148), Width = 336, Text = "Damaged / expired write-off" };
        var saveBtn = XonitTheme.CreateDangerButton("Record Write-Off", 38);
        saveBtn.Location = new Point(20, 198);
        saveBtn.Width = 336;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(qtyBox.Text, out var qty);
                var lossType = typeCombo.SelectedIndex == 0 ? StockMovementType.DamagedGoods : StockMovementType.ExpiredGoods;
                await _services.InventoryService.RecordLossAsync(b.BatchId, Quantity.ToMilliUnits(qty), lossType, reasonBox.Text.Trim(), _user.UserId);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Loss Type", 20, 22), typeCombo,
            XonitTheme.CreateFieldLabel("Quantity Lost", 20, 76), qtyBox,
            XonitTheme.CreateFieldLabel("Reason", 20, 128), reasonBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadExpiryAlertsAsync();
    }

    private async Task OpenAdjustDialogAsync()
    {
        var b = GetSelected();
        if (b is null) { MessageBox.Show("Select a batch first.", "Adjust Stock", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }

        using var dlg = XonitTheme.CreateModalDialog($"Manual Adjustment — {b.BatchNumber}", 380, 220);
        var qtyBox = new TextBox { Location = new Point(20, 44), Width = 336, Text = "0", PlaceholderText = "Positive to add, negative to deduct" };
        var reasonBox = new TextBox { Location = new Point(20, 98), Width = 336, Text = "Stock count correction" };
        var saveBtn = XonitTheme.CreatePrimaryButton("Apply Adjustment", 38);
        saveBtn.Location = new Point(20, 150);
        saveBtn.Width = 336;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(qtyBox.Text, out var delta);
                await _services.Inventory.AdjustBatchQuantityAsync(b.BatchId, Quantity.ToMilliUnits(delta), StockMovementType.ManualAdjustment, reasonBox.Text.Trim(), _user.UserId);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Quantity Change (+/-)", 20, 24), qtyBox,
            XonitTheme.CreateFieldLabel("Reason", 20, 78), reasonBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadExpiryAlertsAsync();
    }

    private async Task OpenCustomerReturnDialogAsync()
    {
        using var dlg = XonitTheme.CreateModalDialog("Customer Return", 480, 320);
        var receiptBox = new TextBox { Location = new Point(20, 42), Width = 320, PlaceholderText = "Original receipt number..." };
        var findBtn = XonitTheme.CreateSecondaryButton("Find", 28);
        findBtn.Location = new Point(348, 39);
        findBtn.Width = 108;
        var itemCombo = new ComboBox { Location = new Point(20, 98), Width = 436, DropDownStyle = ComboBoxStyle.DropDownList };
        var qtyBox = new TextBox { Location = new Point(20, 150), Width = 206, Text = "1" };
        var inspectCombo = new ComboBox { Location = new Point(246, 150), Width = 210, DropDownStyle = ComboBoxStyle.DropDownList };
        inspectCombo.Items.AddRange(new object[] { "Acceptable (Restock)", "Damaged (No Restock)", "Expired (No Restock)" });
        inspectCombo.SelectedIndex = 0;
        var reasonBox = new TextBox { Location = new Point(20, 202), Width = 436, Text = "Customer return" };
        var saveBtn = XonitTheme.CreatePrimaryButton("Record Return", 38);
        saveBtn.Location = new Point(20, 250);
        saveBtn.Width = 436;

        Sale? foundSale = null;
        findBtn.Click += async (_, _) =>
        {
            foundSale = await _services.SalesReturnService.FindSaleByReceiptAsync(receiptBox.Text);
            itemCombo.Items.Clear();
            if (foundSale is null) { MessageBox.Show("Receipt not found.", "Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            var returnedQty = await _services.SalesReturnService.GetReturnedQuantitiesAsync(foundSale.SaleId);
            foreach (var it in foundSale.Items)
            {
                var prev = returnedQty.TryGetValue(it.SaleItemId, out var r) ? r : 0L;
                var rem = Math.Max(0L, it.QuantityMilli - prev);
                itemCombo.Items.Add($"{it.ProductName} (Sold: {Quantity.Format(it.QuantityMilli)}, Returnable: {Quantity.Format(rem)})");
            }
            if (itemCombo.Items.Count > 0) itemCombo.SelectedIndex = 0;
        };

        saveBtn.Click += async (_, _) =>
        {
            if (foundSale is null || itemCombo.SelectedIndex < 0) return;
            try
            {
                var it = foundSale.Items[itemCombo.SelectedIndex];
                if (!decimal.TryParse(qtyBox.Text, out var qty) || qty <= 0)
                {
                    MessageBox.Show("Enter a valid positive return quantity.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                var qtyMilli = Quantity.ToMilliUnits(qty);
                var inspect = (ItemInspectionStatus)(inspectCombo.SelectedIndex + 1);
                await _services.SalesReturnService.ProcessCustomerReturnAsync(
                    foundSale, it, qtyMilli, inspect, reasonBox.Text.Trim(), _user.UserId, DateTime.Today);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Return Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Original Receipt Number", 20, 22), receiptBox, findBtn,
            XonitTheme.CreateFieldLabel("Select Item", 20, 78), itemCombo,
            XonitTheme.CreateFieldLabel("Return Qty", 20, 130), qtyBox,
            XonitTheme.CreateFieldLabel("Inspection Status", 246, 130), inspectCombo,
            XonitTheme.CreateFieldLabel("Reason", 20, 182), reasonBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadExpiryAlertsAsync();
    }

    private async Task OpenReceiveBatchDialogAsync()
    {
        using var picker = new ProductPickerDialog(_services, "Select Product for Batch Receipt");
        if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedProduct is null)
            return;

        var selectedProduct = picker.SelectedProduct;

        using var dlg = XonitTheme.CreateModalDialog($"Receive Stock Batch — {selectedProduct.ProductName}", 440, 320);
        var prodLabel = new Label { Location = new Point(155, 24), Width = 250, AutoEllipsis = true, Font = XonitTheme.BodyBoldFont, Text = $"{selectedProduct.ProductName} ({selectedProduct.Sku})" };
        var batchBox = new TextBox { Location = new Point(155, 58), Width = 250, Text = $"B-{DateTime.Now:yyyyMMddHHmm}" };
        var qtyBox = new TextBox { Location = new Point(155, 94), Width = 250, Text = "10" };
        var costBox = new TextBox { Location = new Point(155, 130), Width = 250, Text = Money.FromMinorUnits(selectedProduct.CostPriceMinor).ToString("0.00") };
        var expiryPicker = new DateTimePicker { Location = new Point(155, 166), Width = 250, ShowCheckBox = true, Checked = true, Value = DateTime.Today.AddDays(30) };

        var saveBtn = XonitTheme.CreatePrimaryButton("Receive Batch", 38);
        saveBtn.Location = new Point(155, 218);
        saveBtn.Width = 250;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(qtyBox.Text, out var qty);
                decimal.TryParse(costBox.Text, out var cost);
                await _services.InventoryService.ReceiveBatchAsync(new StockBatch
                {
                    ProductId = selectedProduct.ProductId,
                    BatchNumber = batchBox.Text,
                    ReceivedQuantityMilli = Quantity.ToMilliUnits(qty),
                    UnitCostMinor = Money.ToMinorUnits(cost),
                    ExpiryDate = expiryPicker.Checked ? expiryPicker.Value.Date : null
                }, _user.UserId);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Product", 24, 26), prodLabel,
            XonitTheme.CreateFieldLabel("Batch Number", 24, 62), batchBox,
            XonitTheme.CreateFieldLabel("Quantity", 24, 98), qtyBox,
            XonitTheme.CreateFieldLabel("Unit Cost", 24, 134), costBox,
            XonitTheme.CreateFieldLabel("Expiry Date", 24, 170), expiryPicker,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadExpiryAlertsAsync();
    }

    private async Task OpenTransferDialogAsync()
    {
        var b = GetSelected();
        if (b is null) { MessageBox.Show("Select a batch to transfer.", "Transfer Stock", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }

        var locations = await _services.StockControlService.GetLocationsAsync();
        using var dlg = XonitTheme.CreateModalDialog($"Transfer Batch — {b.BatchNumber}", 380, 240);
        var locCombo = new ComboBox { Location = new Point(20, 42), Width = 336, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = locations.ToList(), DisplayMember = "Name", ValueMember = "LocationId" };
        var qtyBox = new TextBox { Location = new Point(20, 96), Width = 336, Text = "1" };
        var notesBox = new TextBox { Location = new Point(20, 146), Width = 336, Text = "Store location transfer" };
        var btn = XonitTheme.CreatePrimaryButton("Transfer Stock", 36);
        btn.Location = new Point(20, 188);
        btn.Width = 336;
        btn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(qtyBox.Text, out var qty);
                await _services.StockControlService.TransferStockAsync(b.BatchId, (long)locCombo.SelectedValue!, Quantity.ToMilliUnits(qty), notesBox.Text.Trim(), _user.UserId);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Transfer Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("DESTINATION LOCATION", 20, 22), locCombo,
            XonitTheme.CreateFieldLabel($"QUANTITY (REM: {Quantity.Format(b.RemainingQuantityMilli)})", 20, 76), qtyBox,
            XonitTheme.CreateFieldLabel("NOTES", 20, 126), notesBox,
            btn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadExpiryAlertsAsync();
    }

    private async Task OpenStockCountDialogAsync()
    {
        var b = GetSelected();
        if (b is null) { MessageBox.Show("Select a batch to count and reconcile.", "Stock Count", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }

        var locations = await _services.StockControlService.GetLocationsAsync();
        using var dlg = XonitTheme.CreateModalDialog($"Physical Count — {b.BatchNumber}", 380, 220);
        var countedBox = new TextBox { Location = new Point(20, 44), Width = 336, Text = Quantity.FromMilliUnits(b.RemainingQuantityMilli).ToString("0.###") };
        var reasonBox = new TextBox { Location = new Point(20, 98), Width = 336, Text = "Physical stock verification" };
        var btn = XonitTheme.CreatePrimaryButton("Record Count & Reconcile", 36);
        btn.Location = new Point(20, 152);
        btn.Width = 336;
        btn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(countedBox.Text, out var counted);
                var countId = await _services.StockControlService.CreateStockCountAsync(locations[0].LocationId, _user.UserId, reasonBox.Text.Trim());
                await _services.StockControlService.SaveCountItemAsync(countId, b.BatchId, Quantity.ToMilliUnits(counted), reasonBox.Text.Trim());
                await _services.StockControlService.ReconcileStockCountAsync(countId, _user.UserId);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Stock Count Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel($"COUNTED QTY (SYSTEM: {Quantity.Format(b.RemainingQuantityMilli)})", 20, 24), countedBox,
            XonitTheme.CreateFieldLabel("REASON", 20, 78), reasonBox,
            btn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadExpiryAlertsAsync();
    }
}

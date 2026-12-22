using System.Drawing;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

public sealed class InventoryView : UserControl
{
    private readonly AppServices _services;
    private readonly User _user;
    private readonly DataGridView _grid;
    private readonly Label _expiredValueLabel;
    private readonly Label _alertCountLabel;
    private IReadOnlyList<StockBatch> _batches = Array.Empty<StockBatch>();

    public InventoryView(AppServices services, User user)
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
        custReturnBtn.Width = 128;
        custReturnBtn.Click += async (_, _) => await OpenCustomerReturnDialogAsync();

        toolbar.Controls.AddRange(new Control[] { refreshBtn, receiveBtn, lossBtn, adjustBtn, blockBtn, custReturnBtn });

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
        _batches = await _services.InventoryService.GetExpiryAlertsAsync(365, DateTime.Today);
        long expiredValue = 0;
        int alert60 = 0;

        _grid.Rows.Clear();
        foreach (var b in _batches)
        {
            var status = b.GetExpiryStatus(DateTime.Today);
            var batchValue = Quantity.MultiplyPriceByQuantity(b.UnitCostMinor, b.RemainingQuantityMilli);
            if (status == ExpiryStatus.Expired) expiredValue += batchValue;
            if (status is ExpiryStatus.Expired or ExpiryStatus.Critical or ExpiryStatus.Warning or ExpiryStatus.Upcoming) alert60++;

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

        _alertCountLabel.Text = alert60.ToString();
        _expiredValueLabel.Text = Money.Format(expiredValue);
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
        using var dlg = XonitTheme.CreateModalDialog("Customer Return", 460, 320);
        var receiptBox = new TextBox { Location = new Point(20, 42), Width = 300, PlaceholderText = "Original receipt number..." };
        var findBtn = XonitTheme.CreateSecondaryButton("Find", 28);
        findBtn.Location = new Point(328, 39);
        findBtn.Width = 108;
        var itemCombo = new ComboBox { Location = new Point(20, 98), Width = 416, DropDownStyle = ComboBoxStyle.DropDownList };
        var qtyBox = new TextBox { Location = new Point(20, 150), Width = 196, Text = "1" };
        var inspectCombo = new ComboBox { Location = new Point(236, 150), Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
        inspectCombo.Items.AddRange(new object[] { "Acceptable (Restock)", "Damaged (No Restock)", "Expired (No Restock)" });
        inspectCombo.SelectedIndex = 0;
        var reasonBox = new TextBox { Location = new Point(20, 202), Width = 416, Text = "Customer return" };
        var saveBtn = XonitTheme.CreatePrimaryButton("Record Return", 38);
        saveBtn.Location = new Point(20, 250);
        saveBtn.Width = 416;

        Sale? foundSale = null;
        findBtn.Click += async (_, _) =>
        {
            foundSale = await _services.Sales.GetByReceiptNumberAsync(receiptBox.Text.Trim());
            itemCombo.Items.Clear();
            if (foundSale is null) { MessageBox.Show("Receipt not found.", "Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            foreach (var it in foundSale.Items) itemCombo.Items.Add($"{it.ProductName} (x{Quantity.Format(it.QuantityMilli)})");
            if (itemCombo.Items.Count > 0) itemCombo.SelectedIndex = 0;
        };

        saveBtn.Click += async (_, _) =>
        {
            if (foundSale is null || itemCombo.SelectedIndex < 0) return;
            var it = foundSale.Items[itemCombo.SelectedIndex];
            decimal.TryParse(qtyBox.Text, out var qty);
            var qtyMilli = Quantity.ToMilliUnits(qty);
            var inspect = (ItemInspectionStatus)(inspectCombo.SelectedIndex + 1);
            var refund = Quantity.MultiplyPriceByQuantity(it.UnitPriceMinor, qtyMilli);
            var batches = await _services.Inventory.GetBatchesForProductAsync(it.ProductId, includeDepleted: true);

            await _services.Sales.RecordReturnAsync(new ReturnRecord
            {
                ReturnNumber = $"RET-{DateTime.Now:yyyyMMddHHmmss}",
                ReturnType = ReturnType.Customer,
                SaleId = foundSale.SaleId,
                ReturnDateLocal = DateTime.Today.ToString("yyyy-MM-dd"),
                CreatedByUserId = _user.UserId,
                TotalRefundMinor = refund,
                Reason = reasonBox.Text.Trim(),
                Items = new List<ReturnItem>
                {
                    new()
                    {
                        ProductId = it.ProductId,
                        SaleItemId = it.SaleItemId,
                        BatchId = batches.FirstOrDefault()?.BatchId,
                        QuantityMilli = qtyMilli,
                        UnitAmountMinor = it.UnitPriceMinor,
                        LineTotalMinor = refund,
                        InspectionStatus = inspect,
                        Reason = reasonBox.Text.Trim()
                    }
                }
            });
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Original Receipt Number", 20, 22), receiptBox, findBtn,
            XonitTheme.CreateFieldLabel("Select Item", 20, 78), itemCombo,
            XonitTheme.CreateFieldLabel("Return Qty", 20, 130), qtyBox,
            XonitTheme.CreateFieldLabel("Inspection Status", 236, 130), inspectCombo,
            XonitTheme.CreateFieldLabel("Reason", 20, 182), reasonBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadExpiryAlertsAsync();
    }

    private async Task OpenReceiveBatchDialogAsync()
    {
        var products = (await _services.ProductService.SearchAsync(new ProductSearchQuery { Page = 1, PageSize = 100 })).Items;
        if (products.Count == 0)
        {
            MessageBox.Show("Register a product first before receiving stock.", "Receive Batch", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dlg = XonitTheme.CreateModalDialog("Receive Stock Batch", 440, 320);
        var prodCombo = new ComboBox { Location = new Point(155, 22), Width = 250, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = products.ToList(), DisplayMember = "ProductName", ValueMember = "ProductId" };
        var batchBox = new TextBox { Location = new Point(155, 58), Width = 250, Text = $"B-{DateTime.Now:yyyyMMddHHmm}" };
        var qtyBox = new TextBox { Location = new Point(155, 94), Width = 250, Text = "10" };
        var costBox = new TextBox { Location = new Point(155, 130), Width = 250, Text = "0.00" };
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
                    ProductId = (long)prodCombo.SelectedValue!,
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
            XonitTheme.CreateFieldLabel("Product", 24, 26), prodCombo,
            XonitTheme.CreateFieldLabel("Batch Number", 24, 62), batchBox,
            XonitTheme.CreateFieldLabel("Quantity", 24, 98), qtyBox,
            XonitTheme.CreateFieldLabel("Unit Cost", 24, 134), costBox,
            XonitTheme.CreateFieldLabel("Expiry Date", 24, 170), expiryPicker,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadExpiryAlertsAsync();
    }
}

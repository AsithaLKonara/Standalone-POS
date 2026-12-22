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
    private IReadOnlyList<StockBatch> _batches = Array.Empty<StockBatch>();

    public InventoryView(AppServices services, User user)
    {
        _services = services;
        _user = user;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var toolbar = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = XonitTheme.Surface, Padding = new Padding(10) };
        var refreshBtn = XonitTheme.CreateSecondaryButton("Expiry Alerts (60d)", 30);
        refreshBtn.Location = new Point(10, 10);
        refreshBtn.Width = 150;
        refreshBtn.Click += async (_, _) => await LoadExpiryAlertsAsync();

        var receiveBtn = XonitTheme.CreatePrimaryButton("+ Receive Batch", 30);
        receiveBtn.Location = new Point(168, 10);
        receiveBtn.Width = 130;
        receiveBtn.Click += async (_, _) => await OpenReceiveBatchDialogAsync();

        var blockBtn = XonitTheme.CreateSecondaryButton("Block Batch", 30);
        blockBtn.Location = new Point(306, 10);
        blockBtn.Width = 110;
        blockBtn.Click += async (_, _) => await BlockSelectedBatchAsync();

        toolbar.Controls.AddRange(new Control[] { refreshBtn, receiveBtn, blockBtn });

        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = XonitTheme.Surface,
            BorderStyle = BorderStyle.FixedSingle,
            AllowUserToAddRows = false,
            ReadOnly = true,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false
        };
        _grid.Columns.Add("Batch", "Batch #");
        _grid.Columns.Add("Product", "Product");
        _grid.Columns.Add("Remaining", "Remaining");
        _grid.Columns.Add("Cost", "Unit Cost");
        _grid.Columns.Add("Expiry", "Expiry Date");
        _grid.Columns.Add("ExpiryStatus", "Expiry Status");
        _grid.Columns.Add("Status", "Batch Status");

        Controls.Add(_grid);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        Controls.Add(toolbar);

        Load += async (_, _) => await LoadExpiryAlertsAsync();
    }

    private async Task LoadExpiryAlertsAsync()
    {
        _batches = await _services.InventoryService.GetExpiryAlertsAsync(60, DateTime.Today);
        _grid.Rows.Clear();
        foreach (var b in _batches)
        {
            _grid.Rows.Add(
                b.BatchNumber,
                b.ProductName ?? b.ProductId.ToString(),
                Quantity.Format(b.RemainingQuantityMilli),
                Money.Format(b.UnitCostMinor),
                b.ExpiryDate?.ToString("yyyy-MM-dd") ?? "None",
                b.GetExpiryStatus(DateTime.Today).ToString(),
                b.Status.ToString());
        }
    }

    private async Task BlockSelectedBatchAsync()
    {
        if (_grid.SelectedRows.Count == 0) return;
        var idx = _grid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _batches.Count) return;

        await _services.InventoryService.BlockBatchAsync(_batches[idx].BatchId);
        await LoadExpiryAlertsAsync();
    }

    private async Task OpenReceiveBatchDialogAsync()
    {
        var products = (await _services.ProductService.SearchAsync(new ProductSearchQuery { Page = 1, PageSize = 100 })).Items;
        if (products.Count == 0)
        {
            MessageBox.Show("Register a product first before receiving stock.", "Receive Batch", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dlg = new Form { Text = "Receive Stock Batch", Size = new Size(420, 310), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
        var prodCombo = new ComboBox { Location = new Point(150, 20), Width = 220, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = products.ToList(), DisplayMember = "ProductName", ValueMember = "ProductId" };
        var batchBox = new TextBox { Location = new Point(150, 56), Width = 220, Text = $"B-{DateTime.Now:yyyyMMddHHmm}" };
        var qtyBox = new TextBox { Location = new Point(150, 92), Width = 220, Text = "10" };
        var costBox = new TextBox { Location = new Point(150, 128), Width = 220, Text = "0.00" };
        var expiryPicker = new DateTimePicker { Location = new Point(150, 164), Width = 220, ShowCheckBox = true, Checked = true, Value = DateTime.Today.AddDays(30) };

        var saveBtn = XonitTheme.CreatePrimaryButton("Receive Batch");
        saveBtn.Location = new Point(150, 210);
        saveBtn.Width = 220;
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
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        dlg.Controls.AddRange(new Control[]
        {
            new Label { Text = "Product", Location = new Point(20, 24), AutoSize = true }, prodCombo,
            new Label { Text = "Batch Number", Location = new Point(20, 60), AutoSize = true }, batchBox,
            new Label { Text = "Quantity", Location = new Point(20, 96), AutoSize = true }, qtyBox,
            new Label { Text = "Unit Cost", Location = new Point(20, 132), AutoSize = true }, costBox,
            new Label { Text = "Expiry Date", Location = new Point(20, 168), AutoSize = true }, expiryPicker,
            saveBtn
        });

        if (dlg.ShowDialog(this) == DialogResult.OK)
            await LoadExpiryAlertsAsync();
    }
}

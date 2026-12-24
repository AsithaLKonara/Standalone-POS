using System.Drawing;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

public sealed class RestockingView : UserControl
{
    private readonly AppServices _services;
    private readonly User _user;
    private readonly DataGridView _supplierGrid;

    public RestockingView(AppServices services, User user)
    {
        _services = services;
        _user = user;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var toolbar = XonitTheme.CreateCard(new Padding(10));
        toolbar.Dock = DockStyle.Top;
        toolbar.Height = 54;

        var addSupplierBtn = XonitTheme.CreatePrimaryButton("+ New Supplier", 32);
        addSupplierBtn.Location = new Point(10, 10);
        addSupplierBtn.Width = 130;
        addSupplierBtn.Click += async (_, _) => await OpenAddSupplierAsync();

        var purchaseBtn = XonitTheme.CreateSecondaryButton("Record Purchase Order", 32);
        purchaseBtn.Location = new Point(148, 10);
        purchaseBtn.Width = 170;
        purchaseBtn.Click += async (_, _) => await OpenPurchaseDialogAsync();

        var supplierRetBtn = XonitTheme.CreateDangerButton("Supplier Return", 32);
        supplierRetBtn.Location = new Point(326, 10);
        supplierRetBtn.Width = 130;
        supplierRetBtn.Click += async (_, _) => await OpenSupplierReturnAsync();

        toolbar.Controls.AddRange(new Control[] { addSupplierBtn, purchaseBtn, supplierRetBtn });

        var card = XonitTheme.CreateCard(new Padding(1));
        card.Dock = DockStyle.Fill;
        _supplierGrid = XonitTheme.CreateStyledGrid();
        _supplierGrid.Columns.Add("Name", "SUPPLIER NAME");
        _supplierGrid.Columns.Add("Contact", "CONTACT");
        _supplierGrid.Columns.Add("Phone", "PHONE");
        _supplierGrid.Columns.Add("Email", "EMAIL");
        _supplierGrid.Columns.Add("Address", "ADDRESS");
        card.Controls.Add(_supplierGrid);

        Controls.Add(card);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        Controls.Add(toolbar);

        Load += async (_, _) => await LoadSuppliersAsync();
    }

    private async Task LoadSuppliersAsync()
    {
        var suppliers = await _services.Inventory.GetSuppliersAsync();
        _supplierGrid.Rows.Clear();
        foreach (var s in suppliers)
            _supplierGrid.Rows.Add(s.Name, s.ContactName ?? "-", s.Phone ?? "-", s.Email ?? "-", s.Address ?? "-");
    }

    private async Task OpenAddSupplierAsync()
    {
        using var dlg = XonitTheme.CreateModalDialog("New Supplier", 420, 320);
        var nameBox = new TextBox { Location = new Point(135, 22), Width = 255 };
        var contactBox = new TextBox { Location = new Point(135, 58), Width = 255 };
        var phoneBox = new TextBox { Location = new Point(135, 94), Width = 255 };
        var emailBox = new TextBox { Location = new Point(135, 130), Width = 255 };
        var addrBox = new TextBox { Location = new Point(135, 166), Width = 255 };
        var saveBtn = XonitTheme.CreatePrimaryButton("Save Supplier", 38);
        saveBtn.Location = new Point(135, 220);
        saveBtn.Width = 255;
        saveBtn.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(nameBox.Text)) return;
            await _services.Inventory.CreateSupplierAsync(new Supplier
            {
                Name = nameBox.Text.Trim(),
                ContactName = contactBox.Text.Trim(),
                Phone = phoneBox.Text.Trim(),
                Email = emailBox.Text.Trim(),
                Address = addrBox.Text.Trim()
            });
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Name", 20, 26), nameBox,
            XonitTheme.CreateFieldLabel("Contact Person", 20, 62), contactBox,
            XonitTheme.CreateFieldLabel("Phone", 20, 98), phoneBox,
            XonitTheme.CreateFieldLabel("Email", 20, 134), emailBox,
            XonitTheme.CreateFieldLabel("Address", 20, 170), addrBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadSuppliersAsync();
    }

    private async Task OpenPurchaseDialogAsync()
    {
        var suppliers = await _services.Inventory.GetSuppliersAsync();
        using var picker = new RetailPOS.Desktop.Forms.ProductPickerDialog(_services, "Select Product for Purchase Order");
        if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedProduct is null)
            return;

        var selectedProduct = picker.SelectedProduct;

        using var dlg = XonitTheme.CreateModalDialog($"Record Purchase Order — {selectedProduct.ProductName}", 440, 350);
        var refBox = new TextBox { Location = new Point(155, 22), Width = 250, Text = $"PO-{DateTime.Now:yyyyMMddHHmm}" };
        var supCombo = new ComboBox { Location = new Point(155, 58), Width = 250, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = suppliers.ToList(), DisplayMember = "Name", ValueMember = "SupplierId" };
        var prodLabel = new Label { Location = new Point(155, 96), Width = 250, AutoEllipsis = true, Font = XonitTheme.BodyBoldFont, Text = $"{selectedProduct.ProductName} ({selectedProduct.Sku})" };
        var qtyBox = new TextBox { Location = new Point(155, 130), Width = 250, Text = "20" };
        var costBox = new TextBox { Location = new Point(155, 166), Width = 250, Text = Money.FromMinorUnits(selectedProduct.CostPriceMinor).ToString("0.00") };
        var expiryPicker = new DateTimePicker { Location = new Point(155, 202), Width = 250, ShowCheckBox = true, Checked = true, Value = DateTime.Today.AddDays(90) };
        var saveBtn = XonitTheme.CreatePrimaryButton("Receive Purchase Stock", 38);
        saveBtn.Location = new Point(155, 254);
        saveBtn.Width = 250;
        saveBtn.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(refBox.Text))
            {
                MessageBox.Show("PO reference is required.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!decimal.TryParse(qtyBox.Text, out var qty) || qty <= 0)
            {
                MessageBox.Show("Enter a valid positive quantity.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!decimal.TryParse(costBox.Text, out var cost) || cost < 0)
            {
                MessageBox.Show("Enter a valid unit cost.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                var qtyMilli = Quantity.ToMilliUnits(qty);
                var costMinor = Money.ToMinorUnits(cost);
                var total = Quantity.MultiplyPriceByQuantity(costMinor, qtyMilli);

                await _services.Inventory.RecordPurchaseAsync(
                    new Purchase
                    {
                        ReferenceNumber = refBox.Text.Trim(),
                        SupplierId = supCombo.SelectedValue is long id ? id : null,
                        PurchaseDateUtc = DateTime.UtcNow,
                        TotalCostMinor = total
                    },
                    new[]
                    {
                        new PurchaseItem
                        {
                            ProductId = selectedProduct.ProductId,
                            QuantityMilli = qtyMilli,
                            UnitCostMinor = costMinor,
                            TotalCostMinor = total,
                            BatchNumber = $"{refBox.Text.Trim()}-B1",
                            ExpiryDate = expiryPicker.Checked ? expiryPicker.Value.Date : null
                        }
                    },
                    _user.UserId);
                MessageBox.Show("Purchase recorded and batch added to inventory.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Purchase Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("PO Reference", 24, 26), refBox,
            XonitTheme.CreateFieldLabel("Supplier", 24, 62), supCombo,
            XonitTheme.CreateFieldLabel("Product", 24, 98), prodLabel,
            XonitTheme.CreateFieldLabel("Quantity", 24, 134), qtyBox,
            XonitTheme.CreateFieldLabel("Unit Cost", 24, 170), costBox,
            XonitTheme.CreateFieldLabel("Expiry Date", 24, 206), expiryPicker,
            saveBtn
        });
        dlg.ShowDialog(this);
    }

    private async Task OpenSupplierReturnAsync()
    {
        var batches = await _services.InventoryService.SearchBatchesAsync(
            new BatchFilterQuery { Status = BatchStatus.Active, IncludeDepleted = false },
            DateTime.Today);
        if (batches.Count == 0) { MessageBox.Show("No active batches available to return.", "Supplier Return", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }

        using var dlg = XonitTheme.CreateModalDialog("Supplier Return", 420, 250);
        var batchCombo = new ComboBox { Location = new Point(20, 42), Width = 376, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var b in batches) batchCombo.Items.Add($"{b.BatchNumber} — {b.ProductName} (Rem: {Quantity.Format(b.RemainingQuantityMilli)})");
        batchCombo.SelectedIndex = 0;

        var qtyBox = new TextBox { Location = new Point(20, 96), Width = 376, Text = "1" };
        var reasonBox = new TextBox { Location = new Point(20, 148), Width = 376, Text = "Damaged / nearing expiry return to supplier" };
        var saveBtn = XonitTheme.CreateDangerButton("Process Supplier Return", 38);
        saveBtn.Location = new Point(20, 194);
        saveBtn.Width = 376;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                var b = batches[batchCombo.SelectedIndex];
                if (!decimal.TryParse(qtyBox.Text, out var qty) || qty <= 0)
                {
                    MessageBox.Show("Enter a valid positive return quantity.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                await _services.SalesReturnService.ProcessSupplierReturnAsync(
                    b, Quantity.ToMilliUnits(qty), reasonBox.Text.Trim(), _user.UserId, DateTime.Today);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Supplier Return Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Batch", 20, 22), batchCombo,
            XonitTheme.CreateFieldLabel("Return Quantity", 20, 76), qtyBox,
            XonitTheme.CreateFieldLabel("Reason", 20, 128), reasonBox,
            saveBtn
        });
        dlg.ShowDialog(this);
    }
}

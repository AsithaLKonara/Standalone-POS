using System.Drawing;
using System.Globalization;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Forms;

namespace RetailPOS.Desktop.Controls;

/// <summary>
/// V2 Module 05 — Purchasing Orders (Draft/Approve/Partial GRN), Supplier Invoices & Payments,
/// Automated Reorder Suggestions, and Suppliers.
/// </summary>
public sealed class RestockingView : UserControl
{
    private readonly AppServices _services;
    private readonly User _user;
    private readonly DataGridView _poGrid;
    private readonly DataGridView _invoiceGrid;
    private readonly DataGridView _reorderGrid;
    private readonly DataGridView _supplierGrid;

    private IReadOnlyList<PurchaseOrder> _orders = Array.Empty<PurchaseOrder>();
    private IReadOnlyList<SupplierInvoice> _invoices = Array.Empty<SupplierInvoice>();
    private IReadOnlyList<ReorderSuggestion> _reorders = Array.Empty<ReorderSuggestion>();

    public RestockingView(AppServices services, User user)
    {
        _services = services;
        _user = user;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = XonitTheme.BodyFont };

        // --- TAB 1: Purchase Orders ---
        var poTab = new TabPage("Purchase Orders (GRN)") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var poBar = XonitTheme.CreateCard(new Padding(10));
        poBar.Dock = DockStyle.Top;
        poBar.Height = 52;
        var newPoBtn = XonitTheme.CreatePrimaryButton("+ Create Draft PO", 30);
        newPoBtn.Location = new Point(10, 10);
        newPoBtn.Width = 140;
        newPoBtn.Click += async (_, _) => await OpenCreateDraftPoAsync();

        var approveBtn = XonitTheme.CreateSecondaryButton("Approve PO", 30);
        approveBtn.Location = new Point(158, 10);
        approveBtn.Width = 104;
        approveBtn.Click += async (_, _) => await ApproveSelectedPoAsync();

        var receiveGrnBtn = XonitTheme.CreatePrimaryButton("Receive Goods (GRN)", 30);
        receiveGrnBtn.Location = new Point(270, 10);
        receiveGrnBtn.Width = 156;
        receiveGrnBtn.Click += async (_, _) => await OpenReceiveGrnAsync();

        var cancelPoBtn = XonitTheme.CreateDangerButton("Cancel PO", 30);
        cancelPoBtn.Location = new Point(434, 10);
        cancelPoBtn.Width = 96;
        cancelPoBtn.Click += async (_, _) => await CancelSelectedPoAsync();

        var refreshPoBtn = XonitTheme.CreateSecondaryButton("Refresh", 30);
        refreshPoBtn.Location = new Point(538, 10);
        refreshPoBtn.Width = 82;
        refreshPoBtn.Click += async (_, _) => await LoadAllAsync();

        poBar.Controls.AddRange(new Control[] { newPoBtn, approveBtn, receiveGrnBtn, cancelPoBtn, refreshPoBtn });
        var poCard = XonitTheme.CreateCard(new Padding(1));
        poCard.Dock = DockStyle.Fill;
        _poGrid = XonitTheme.CreateStyledGrid();
        _poGrid.Columns.Add("Ref", "PO REFERENCE");
        _poGrid.Columns.Add("Supplier", "SUPPLIER");
        _poGrid.Columns.Add("Status", "STATUS");
        _poGrid.Columns.Add("Total", "TOTAL COST");
        _poGrid.Columns.Add("Invoice", "LAST INVOICE");
        _poGrid.Columns.Add("Date", "CREATED (UTC)");
        poCard.Controls.Add(_poGrid);
        poTab.Controls.Add(poCard);
        poTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        poTab.Controls.Add(poBar);

        // --- TAB 2: Supplier Invoices & Payments ---
        var invTab = new TabPage("Invoices & Payables") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var invBar = XonitTheme.CreateCard(new Padding(10));
        invBar.Dock = DockStyle.Top;
        invBar.Height = 52;
        var payBtn = XonitTheme.CreatePrimaryButton("Record Supplier Payment", 30);
        payBtn.Location = new Point(10, 10);
        payBtn.Width = 186;
        payBtn.Click += async (_, _) => await OpenSupplierPaymentAsync();
        invBar.Controls.Add(payBtn);

        var invCard = XonitTheme.CreateCard(new Padding(1));
        invCard.Dock = DockStyle.Fill;
        _invoiceGrid = XonitTheme.CreateStyledGrid();
        _invoiceGrid.Columns.Add("Invoice", "INVOICE #");
        _invoiceGrid.Columns.Add("Supplier", "SUPPLIER");
        _invoiceGrid.Columns.Add("Date", "DATE");
        _invoiceGrid.Columns.Add("Total", "TOTAL");
        _invoiceGrid.Columns.Add("Paid", "PAID");
        _invoiceGrid.Columns.Add("Due", "BALANCE DUE");
        _invoiceGrid.Columns.Add("Status", "STATUS");
        invCard.Controls.Add(_invoiceGrid);
        invTab.Controls.Add(invCard);
        invTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        invTab.Controls.Add(invBar);

        // --- TAB 3: Reorder Suggestions ---
        var reTab = new TabPage("Reorder Suggestions") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var reBar = XonitTheme.CreateCard(new Padding(10));
        reBar.Dock = DockStyle.Top;
        reBar.Height = 52;
        var createFromReorderBtn = XonitTheme.CreatePrimaryButton("Create Draft PO for Selected", 30);
        createFromReorderBtn.Location = new Point(10, 10);
        createFromReorderBtn.Width = 210;
        createFromReorderBtn.Click += async (_, _) => await CreatePoFromSelectedReorderAsync();
        reBar.Controls.Add(createFromReorderBtn);

        var reCard = XonitTheme.CreateCard(new Padding(1));
        reCard.Dock = DockStyle.Fill;
        _reorderGrid = XonitTheme.CreateStyledGrid();
        _reorderGrid.Columns.Add("SKU", "SKU");
        _reorderGrid.Columns.Add("Product", "PRODUCT");
        _reorderGrid.Columns.Add("Avail", "AVAILABLE");
        _reorderGrid.Columns.Add("Reorder", "REORDER LEVEL");
        _reorderGrid.Columns.Add("Suggested", "SUGGESTED ORDER");
        _reorderGrid.Columns.Add("Cost", "UNIT COST");
        reCard.Controls.Add(_reorderGrid);
        reTab.Controls.Add(reCard);
        reTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        reTab.Controls.Add(reBar);

        // --- TAB 4: Suppliers & Returns ---
        var supTab = new TabPage("Suppliers & Returns") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var supBar = XonitTheme.CreateCard(new Padding(10));
        supBar.Dock = DockStyle.Top;
        supBar.Height = 52;
        var addSupplierBtn = XonitTheme.CreatePrimaryButton("+ New Supplier", 30);
        addSupplierBtn.Location = new Point(10, 10);
        addSupplierBtn.Width = 130;
        addSupplierBtn.Click += async (_, _) => await OpenAddSupplierAsync();
        var supplierRetBtn = XonitTheme.CreateDangerButton("Supplier Return", 30);
        supplierRetBtn.Location = new Point(148, 10);
        supplierRetBtn.Width = 130;
        supplierRetBtn.Click += async (_, _) => await OpenSupplierReturnAsync();
        supBar.Controls.AddRange(new Control[] { addSupplierBtn, supplierRetBtn });

        var supCard = XonitTheme.CreateCard(new Padding(1));
        supCard.Dock = DockStyle.Fill;
        _supplierGrid = XonitTheme.CreateStyledGrid();
        _supplierGrid.Columns.Add("Name", "SUPPLIER NAME");
        _supplierGrid.Columns.Add("Contact", "CONTACT");
        _supplierGrid.Columns.Add("Phone", "PHONE");
        _supplierGrid.Columns.Add("Email", "EMAIL");
        _supplierGrid.Columns.Add("Address", "ADDRESS");
        supCard.Controls.Add(_supplierGrid);
        supTab.Controls.Add(supCard);
        supTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        supTab.Controls.Add(supBar);

        tabs.TabPages.AddRange(new[] { poTab, invTab, reTab, supTab });
        Controls.Add(tabs);

        Load += async (_, _) => await LoadAllAsync();
    }

    private async Task LoadAllAsync()
    {
        _orders = await _services.PurchasingService.GetOrdersAsync();
        _poGrid.SuspendLayout();
        _poGrid.Rows.Clear();
        foreach (var o in _orders)
        {
            _poGrid.Rows.Add(
                o.ReferenceNumber,
                o.SupplierName ?? "-",
                o.Status.ToString(),
                Money.Format(o.TotalCostMinor),
                o.SupplierInvoiceNumber ?? "-",
                o.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm"));
        }
        _poGrid.ResumeLayout();

        _invoices = await _services.PurchasingService.GetInvoicesAsync();
        _invoiceGrid.SuspendLayout();
        _invoiceGrid.Rows.Clear();
        foreach (var inv in _invoices)
        {
            _invoiceGrid.Rows.Add(
                inv.InvoiceNumber,
                inv.SupplierName ?? "-",
                inv.InvoiceDate,
                Money.Format(inv.TotalAmountMinor),
                Money.Format(inv.PaidAmountMinor),
                Money.Format(inv.BalanceDueMinor),
                inv.Status.ToString());
        }
        _invoiceGrid.ResumeLayout();

        _reorders = await _services.PurchasingService.GetReorderSuggestionsAsync(DateTime.Today);
        _reorderGrid.SuspendLayout();
        _reorderGrid.Rows.Clear();
        foreach (var r in _reorders)
        {
            _reorderGrid.Rows.Add(
                r.Sku,
                r.ProductName,
                $"{Quantity.Format(r.AvailableStockMilli)} {r.UnitCode}",
                $"{Quantity.Format(r.ReorderLevelMilli)} {r.UnitCode}",
                $"{Quantity.Format(r.SuggestedOrderMilli)} {r.UnitCode}",
                Money.Format(r.UnitCostMinor));
        }
        _reorderGrid.ResumeLayout();

        var suppliers = await _services.Inventory.GetSuppliersAsync();
        _supplierGrid.SuspendLayout();
        _supplierGrid.Rows.Clear();
        foreach (var s in suppliers)
            _supplierGrid.Rows.Add(s.Name, s.ContactName ?? "-", s.Phone ?? "-", s.Email ?? "-", s.Address ?? "-");
        _supplierGrid.ResumeLayout();
    }

    private PurchaseOrder? GetSelectedOrder()
    {
        if (_poGrid.SelectedRows.Count == 0) return null;
        var idx = _poGrid.SelectedRows[0].Index;
        return idx >= 0 && idx < _orders.Count ? _orders[idx] : null;
    }

    private async Task OpenCreateDraftPoAsync(Product? preselected = null, long? prefillQtyMilli = null)
    {
        var suppliers = await _services.Inventory.GetSuppliersAsync();
        Product? selectedProduct = preselected;
        if (selectedProduct is null)
        {
            using var picker = new ProductPickerDialog(_services, "Select Product for Draft PO");
            if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedProduct is null)
                return;
            selectedProduct = picker.SelectedProduct;
        }

        using var dlg = XonitTheme.CreateModalDialog($"Create Draft PO — {selectedProduct.ProductName}", 440, 320);
        var refBox = new TextBox { Location = new Point(155, 22), Width = 250, Text = $"PO-{DateTime.Now:yyyyMMddHHmmss}" };
        var supCombo = new ComboBox { Location = new Point(155, 58), Width = 250, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = suppliers.ToList(), DisplayMember = "Name", ValueMember = "SupplierId" };
        var prodLabel = new Label { Location = new Point(155, 96), Width = 250, AutoEllipsis = true, Font = XonitTheme.BodyBoldFont, Text = $"{selectedProduct.ProductName} ({selectedProduct.Sku})" };
        var qtyBox = new TextBox { Location = new Point(155, 130), Width = 250, Text = prefillQtyMilli.HasValue ? Quantity.FromMilliUnits(prefillQtyMilli.Value).ToString("0.###") : "20" };
        var costBox = new TextBox { Location = new Point(155, 166), Width = 250, Text = Money.FromMinorUnits(selectedProduct.CostPriceMinor).ToString("0.00") };
        var notesBox = new TextBox { Location = new Point(155, 202), Width = 250, PlaceholderText = "Optional notes..." };
        var saveBtn = XonitTheme.CreatePrimaryButton("Save Draft PO (No Stock Yet)", 38);
        saveBtn.Location = new Point(155, 248);
        saveBtn.Width = 250;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                if (!decimal.TryParse(qtyBox.Text, out var qty) || qty <= 0)
                    throw new InvalidOperationException("Enter a valid positive quantity.");
                if (!decimal.TryParse(costBox.Text, out var cost) || cost < 0)
                    throw new InvalidOperationException("Enter a valid unit cost.");

                await _services.PurchasingService.CreateDraftOrderAsync(
                    new PurchaseOrder
                    {
                        ReferenceNumber = refBox.Text.Trim(),
                        SupplierId = supCombo.SelectedValue is long id ? id : null,
                        Notes = notesBox.Text.Trim()
                    },
                    new[]
                    {
                        new PurchaseOrderItem
                        {
                            ProductId = selectedProduct.ProductId,
                            QuantityMilli = Quantity.ToMilliUnits(qty),
                            UnitCostMinor = Money.ToMinorUnits(cost)
                        }
                    },
                    _user.UserId);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "PO Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("PO Reference", 24, 26), refBox,
            XonitTheme.CreateFieldLabel("Supplier", 24, 62), supCombo,
            XonitTheme.CreateFieldLabel("Product", 24, 98), prodLabel,
            XonitTheme.CreateFieldLabel("Order Qty", 24, 134), qtyBox,
            XonitTheme.CreateFieldLabel("Unit Cost", 24, 170), costBox,
            XonitTheme.CreateFieldLabel("Notes", 24, 206), notesBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAllAsync();
    }

    private async Task ApproveSelectedPoAsync()
    {
        var order = GetSelectedOrder();
        if (order is null) return;
        try
        {
            await _services.PurchasingService.ApproveOrderAsync(order.PurchaseId, _user.UserId);
            await LoadAllAsync();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Approve Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private async Task CancelSelectedPoAsync()
    {
        var order = GetSelectedOrder();
        if (order is null) return;
        if (MessageBox.Show($"Cancel PO '{order.ReferenceNumber}'?", "Confirm Cancel", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        try
        {
            await _services.PurchasingService.CancelOrderAsync(order.PurchaseId);
            await LoadAllAsync();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Cancel Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private async Task OpenReceiveGrnAsync()
    {
        var selected = GetSelectedOrder();
        if (selected is null) return;
        var full = await _services.PurchasingService.GetOrderByIdAsync(selected.PurchaseId);
        if (full is null || full.Items.Count == 0) return;

        if (full.Status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.PartiallyReceived))
        {
            MessageBox.Show(
                "Goods can only be received for Approved or Partially Received purchase orders.",
                "GRN Not Allowed",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        var pending = full.Items.Where(i => i.RemainingQuantityMilli > 0).ToList();
        if (pending.Count == 0)
        {
            MessageBox.Show("All items on this PO have already been received.", "GRN Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dlg = XonitTheme.CreateModalDialog($"Receive Goods (GRN) — {full.ReferenceNumber}", 880, 520);

        var invBox = new TextBox { Location = new Point(112, 16), Width = 220, PlaceholderText = "Supplier invoice # (optional)" };
        var notesBox = new TextBox { Location = new Point(400, 16), Width = 464, PlaceholderText = "GRN notes (optional)" };

        var gridCard = XonitTheme.CreateCard(new Padding(1));
        gridCard.Location = new Point(16, 54);
        gridCard.Size = new Size(848, 396);

        var grnGrid = XonitTheme.CreateStyledGrid();
        grnGrid.ReadOnly = false;
        grnGrid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        grnGrid.EditMode = DataGridViewEditMode.EditOnEnter;

        grnGrid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            Name = "Receive",
            HeaderText = "RCV",
            FillWeight = 26,
            ReadOnly = false
        });
        grnGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Product", HeaderText = "PRODUCT", ReadOnly = true, FillWeight = 135 });
        grnGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Remaining", HeaderText = "REMAINING", ReadOnly = true, FillWeight = 58 });
        grnGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ReceiveQty", HeaderText = "RECEIVE QTY", ReadOnly = false, FillWeight = 62 });
        grnGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "UnitCost", HeaderText = "UNIT COST", ReadOnly = false, FillWeight = 62 });
        grnGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "BatchNo", HeaderText = "BATCH #", ReadOnly = false, FillWeight = 85 });
        grnGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Expiry", HeaderText = "EXPIRY (YYYY-MM-DD)", ReadOnly = false, FillWeight = 82 });
        XonitTheme.RightAlignColumns(grnGrid, "Remaining", "ReceiveQty", "UnitCost");

        grnGrid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grnGrid.IsCurrentCellDirty && grnGrid.CurrentCell is DataGridViewCheckBoxCell)
                grnGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };

        for (var idx = 0; idx < pending.Count; idx++)
        {
            var poItem = pending[idx];
            var productLabel = string.IsNullOrWhiteSpace(poItem.Sku)
                ? (poItem.ProductName ?? poItem.ProductId.ToString())
                : $"{poItem.ProductName} ({poItem.Sku})";
            var defaultBatch = string.IsNullOrWhiteSpace(poItem.BatchNumber)
                ? $"{full.ReferenceNumber}-B{idx + 1}"
                : poItem.BatchNumber;
            var defaultExpiry = poItem.ExpiryDate?.ToString("yyyy-MM-dd") ?? string.Empty;

            var rowIdx = grnGrid.Rows.Add(
                true,
                productLabel,
                Quantity.Format(poItem.RemainingQuantityMilli),
                Quantity.FromMilliUnits(poItem.RemainingQuantityMilli).ToString("0.###"),
                Money.FromMinorUnits(poItem.UnitCostMinor).ToString("0.00"),
                defaultBatch,
                defaultExpiry);
            grnGrid.Rows[rowIdx].Tag = poItem;
        }

        gridCard.Controls.Add(grnGrid);

        var hintLbl = new Label
        {
            Location = new Point(16, 470),
            Size = new Size(510, 24),
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont,
            Text = "Check lines to receive and edit Receive Qty, Unit Cost, Batch #, or optional Expiry (YYYY-MM-DD)."
        };

        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 38);
        cancelBtn.Location = new Point(536, 464);
        cancelBtn.Width = 100;
        cancelBtn.DialogResult = DialogResult.Cancel;

        var saveBtn = XonitTheme.CreatePrimaryButton("Confirm GRN & Add Stock", 38);
        saveBtn.Location = new Point(644, 464);
        saveBtn.Width = 220;
        saveBtn.Click += async (_, _) =>
        {
            grnGrid.EndEdit();
            try
            {
                var receiptItems = new List<GoodsReceiptItemInput>();
                foreach (DataGridViewRow row in grnGrid.Rows)
                {
                    if (row.Tag is not PurchaseOrderItem poItem) continue;
                    var isSelected = row.Cells["Receive"].Value is bool b && b;
                    if (!isSelected) continue;

                    var itemName = poItem.ProductName ?? poItem.ProductId.ToString();
                    var qtyText = Convert.ToString(row.Cells["ReceiveQty"].Value)?.Trim() ?? string.Empty;
                    if (!decimal.TryParse(qtyText, NumberStyles.Number, CultureInfo.CurrentCulture, out var qty))
                    {
                        MessageBox.Show($"Enter a valid numeric Receive Qty for '{itemName}'.", "GRN Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    if (qty < 0m)
                    {
                        MessageBox.Show($"Receive Qty cannot be negative for '{itemName}'.", "GRN Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    if (qty == 0m) continue;

                    var qtyMilli = Quantity.ToMilliUnits(qty);
                    if (qtyMilli <= 0)
                    {
                        MessageBox.Show($"Receive Qty must be greater than zero for '{itemName}'.", "GRN Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    if (qtyMilli > poItem.RemainingQuantityMilli)
                    {
                        MessageBox.Show(
                            $"Receive Qty ({Quantity.Format(qtyMilli)}) exceeds remaining PO quantity ({Quantity.Format(poItem.RemainingQuantityMilli)}) for '{itemName}'.",
                            "GRN Validation Error",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }

                    var costText = Convert.ToString(row.Cells["UnitCost"].Value)?.Trim() ?? string.Empty;
                    if (!decimal.TryParse(costText, NumberStyles.Number, CultureInfo.CurrentCulture, out var cost) || cost < 0m)
                    {
                        MessageBox.Show($"Enter a valid non-negative Unit Cost for '{itemName}'.", "GRN Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    var batchNo = Convert.ToString(row.Cells["BatchNo"].Value)?.Trim() ?? string.Empty;
                    var expText = Convert.ToString(row.Cells["Expiry"].Value)?.Trim() ?? string.Empty;
                    DateTime? expiryDate = null;
                    if (!string.IsNullOrEmpty(expText))
                    {
                        if (!DateTime.TryParseExact(expText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedExp)
                            && !DateTime.TryParse(expText, CultureInfo.CurrentCulture, DateTimeStyles.None, out parsedExp))
                        {
                            MessageBox.Show($"Enter a valid Expiry date (YYYY-MM-DD) or leave blank for '{itemName}'.", "GRN Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        expiryDate = parsedExp.Date;
                    }

                    receiptItems.Add(new GoodsReceiptItemInput(
                        poItem.PurchaseItemId,
                        poItem.ProductId,
                        qtyMilli,
                        Money.ToMinorUnits(cost),
                        batchNo,
                        expiryDate));
                }

                if (receiptItems.Count == 0)
                {
                    MessageBox.Show("Select at least one line with a positive Receive Qty.", "GRN Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                var notes = string.IsNullOrWhiteSpace(notesBox.Text) ? null : notesBox.Text.Trim();
                await _services.PurchasingService.ReceiveGoodsAsync(
                    full.PurchaseId,
                    invBox.Text.Trim(),
                    receiptItems,
                    _user.UserId,
                    notes);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "GRN Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Supplier Inv #", 16, 20), invBox,
            XonitTheme.CreateFieldLabel("Notes", 350, 20), notesBox,
            gridCard,
            hintLbl, cancelBtn, saveBtn
        });
        dlg.CancelButton = cancelBtn;
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAllAsync();
    }

    private async Task OpenSupplierPaymentAsync()
    {
        if (_invoiceGrid.SelectedRows.Count == 0) return;
        var idx = _invoiceGrid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _invoices.Count) return;
        var inv = _invoices[idx];
        if (inv.BalanceDueMinor <= 0)
        {
            MessageBox.Show("This invoice is already fully paid.", "Paid", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dlg = XonitTheme.CreateModalDialog($"Pay Supplier Invoice — {inv.InvoiceNumber}", 400, 260);
        var amtBox = new TextBox { Location = new Point(20, 44), Width = 356, Text = Money.FromMinorUnits(inv.BalanceDueMinor).ToString("0.00") };
        var methodCombo = new ComboBox { Location = new Point(20, 98), Width = 172, DropDownStyle = ComboBoxStyle.DropDownList };
        methodCombo.Items.AddRange(new object[] { "Bank Transfer", "Cash", "Card" });
        methodCombo.SelectedIndex = 0;
        var refBox = new TextBox { Location = new Point(204, 98), Width = 172, PlaceholderText = "Ref / cheque #" };
        var saveBtn = XonitTheme.CreatePrimaryButton("Record Payment", 38);
        saveBtn.Location = new Point(20, 178);
        saveBtn.Width = 356;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(amtBox.Text, out var amt);
                var method = methodCombo.SelectedIndex switch { 1 => PaymentMethod.Cash, 2 => PaymentMethod.Card, _ => PaymentMethod.BankTransfer };
                var openSession = await _services.CashSessionService.GetOpenSessionAsync(_services.ActiveTerminalId);
                await _services.PurchasingService.RecordSupplierPaymentAsync(
                    inv.InvoiceId, Money.ToMinorUnits(amt), method, refBox.Text.Trim(), $"Payment for {inv.InvoiceNumber}", _user.UserId, openSession?.CashSessionId);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Payment Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel($"AMOUNT (DUE: {Money.Format(inv.BalanceDueMinor)})", 20, 24), amtBox,
            XonitTheme.CreateFieldLabel("METHOD", 20, 78), methodCombo,
            XonitTheme.CreateFieldLabel("REFERENCE", 204, 78), refBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAllAsync();
    }

    private async Task CreatePoFromSelectedReorderAsync()
    {
        if (_reorderGrid.SelectedRows.Count == 0) return;
        var idx = _reorderGrid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _reorders.Count) return;
        var r = _reorders[idx];
        var product = await _services.Products.GetByIdAsync(r.ProductId);
        if (product is null) return;
        await OpenCreateDraftPoAsync(product, r.SuggestedOrderMilli);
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
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAllAsync();
    }

    private async Task OpenSupplierReturnAsync()
    {
        var allBatches = await _services.InventoryService.SearchBatchesAsync(
            new BatchFilterQuery { Status = null, IncludeDepleted = false },
            DateTime.Today);
        var batches = allBatches
            .Where(b => b.Status is BatchStatus.Active or BatchStatus.Blocked)
            .ToList();
        if (batches.Count == 0) { MessageBox.Show("No active or blocked batches available to return.", "Supplier Return", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }

        using var dlg = XonitTheme.CreateModalDialog("Supplier Return", 420, 250);
        var batchCombo = new ComboBox { Location = new Point(20, 42), Width = 376, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var b in batches)
        {
            var statusTag = b.Status == BatchStatus.Blocked ? " [BLOCKED]" : string.Empty;
            batchCombo.Items.Add($"{b.BatchNumber} — {b.ProductName} (Rem: {Quantity.Format(b.RemainingQuantityMilli)}){statusTag}");
        }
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
            catch (Exception ex) { MessageBox.Show(ex.Message, "Supplier Return Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Batch", 20, 22), batchCombo,
            XonitTheme.CreateFieldLabel("Return Quantity", 20, 76), qtyBox,
            XonitTheme.CreateFieldLabel("Reason", 20, 128), reasonBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAllAsync();
    }
}

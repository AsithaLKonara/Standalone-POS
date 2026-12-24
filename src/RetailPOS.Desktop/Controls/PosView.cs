using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Forms;

namespace RetailPOS.Desktop.Controls;

public sealed class PosView : UserControl
{
    private readonly AppServices _services;
    private readonly User _cashier;
    private readonly CartService _cart = new();
    private readonly string _recoveryFilePath;
    private readonly TextBox _scanBox;
    private readonly DataGridView _cartGrid;
    private readonly Label _itemCountLabel;
    private readonly Label _subtotalLabel;
    private readonly Label _discountLabel;
    private readonly Label _totalLabel;
    private readonly Label _statusLabel;
    private readonly Button _customerBtn;
    private readonly Button _shiftBtn;
    private Customer? _selectedCustomer;
    private CashSession? _openSession;

    public PosView(AppServices services, User cashier)
    {
        _services = services;
        _cashier = cashier;
        _recoveryFilePath = Path.Combine(services.Paths.ConfigDirectory, "active_cart.json");

        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Top barcode / search bar + Customer + Shift controls
        var topBar = XonitTheme.CreateCard(new Padding(10));
        topBar.Dock = DockStyle.Top;
        topBar.Height = 58;

        _scanBox = new TextBox
        {
            PlaceholderText = "Scan barcode or type product name / SKU and press Enter (F1)...",
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 11.5f),
            BorderStyle = BorderStyle.FixedSingle
        };
        _scanBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await HandleScanOrSearchAsync();
            }
        };

        var addBtn = XonitTheme.CreatePrimaryButton("Add Item", 34);
        addBtn.Dock = DockStyle.Right;
        addBtn.Width = 94;
        addBtn.Click += async (_, _) => await HandleScanOrSearchAsync();

        _customerBtn = XonitTheme.CreateSecondaryButton("Customer: Walk-In", 34);
        _customerBtn.Dock = DockStyle.Right;
        _customerBtn.Width = 152;
        _customerBtn.Click += (_, _) => OpenCustomerPicker();

        _shiftBtn = XonitTheme.CreateSecondaryButton("Shift: Closed", 34);
        _shiftBtn.Dock = DockStyle.Right;
        _shiftBtn.Width = 116;
        _shiftBtn.Click += async (_, _) => await OpenShiftDialogAsync();

        var reprintBtn = XonitTheme.CreateSecondaryButton("Reprint (F8)", 34);
        reprintBtn.Dock = DockStyle.Right;
        reprintBtn.Width = 102;
        reprintBtn.Click += (_, _) => OpenReprintDialog();

        topBar.Controls.Add(_scanBox);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        topBar.Controls.Add(addBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        topBar.Controls.Add(_customerBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        topBar.Controls.Add(_shiftBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        topBar.Controls.Add(reprintBtn);

        // Bottom shortcut strip
        var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 32, BackColor = XonitTheme.DarkNavy, Padding = new Padding(14, 7, 14, 0) };
        _statusLabel = new Label
        {
            Text = "F1 Scan  ·  F2 Qty  ·  F3 Discount  ·  F4 Hold  ·  F5 Resume  ·  F8 Reprint  ·  F12 Checkout  ·  Del Remove",
            ForeColor = Color.FromArgb(228, 228, 231),
            Font = XonitTheme.SmallFont,
            Dock = DockStyle.Fill
        };
        bottomBar.Controls.Add(_statusLabel);

        // Right summary & action card
        var rightPanel = XonitTheme.CreateCard(new Padding(16));
        rightPanel.Dock = DockStyle.Right;
        rightPanel.Width = 330;

        _itemCountLabel = new Label { Text = "0 line item(s)", Font = XonitTheme.SmallBoldFont, ForeColor = XonitTheme.TextSecondary, Location = new Point(16, 14), AutoSize = true };
        _subtotalLabel = new Label { Text = "Rs. 0.00", Font = XonitTheme.HeadingFont, ForeColor = XonitTheme.TextPrimary, Location = new Point(16, 54), AutoSize = true };
        _discountLabel = new Label { Text = "Rs. 0.00", Font = XonitTheme.HeadingFont, ForeColor = XonitTheme.Warning, Location = new Point(16, 108), AutoSize = true };

        var totalBanner = new Panel { Location = new Point(16, 146), Size = new Size(296, 82), BackColor = XonitTheme.PrimarySoft };
        totalBanner.Controls.Add(XonitTheme.CreateFieldLabel("TOTAL DUE", 14, 10));
        _totalLabel = new Label { Text = "Rs. 0.00", Font = XonitTheme.TotalDisplayFont, ForeColor = XonitTheme.Primary, Location = new Point(12, 28), AutoSize = true };
        totalBanner.Controls.Add(_totalLabel);

        var checkoutBtn = XonitTheme.CreatePrimaryButton("Pay & Complete Sale  (F12)", 44);
        checkoutBtn.Location = new Point(16, 244);
        checkoutBtn.Size = new Size(296, 44);
        checkoutBtn.Click += async (_, _) => await OpenPaymentCheckoutAsync();

        var qtyBtn = XonitTheme.CreateSecondaryButton("Edit Qty (F2)", 32);
        qtyBtn.Location = new Point(16, 300);
        qtyBtn.Size = new Size(143, 32);
        qtyBtn.Click += (_, _) => OpenQuantityDialog();

        var discBtn = XonitTheme.CreateSecondaryButton("Discount (F3)", 32);
        discBtn.Location = new Point(169, 300);
        discBtn.Size = new Size(143, 32);
        discBtn.Click += (_, _) => OpenDiscountDialog();

        var holdBtn = XonitTheme.CreateSecondaryButton("Hold Cart (F4)", 32);
        holdBtn.Location = new Point(16, 340);
        holdBtn.Size = new Size(143, 32);
        holdBtn.Click += async (_, _) => await HoldCartAsync();

        var resumeBtn = XonitTheme.CreateSecondaryButton("Held Bills (F5)", 32);
        resumeBtn.Location = new Point(169, 340);
        resumeBtn.Size = new Size(143, 32);
        resumeBtn.Click += async (_, _) => await OpenHeldCartsDialogAsync();

        var overrideBtn = XonitTheme.CreateSecondaryButton("Price Override", 32);
        overrideBtn.Location = new Point(16, 380);
        overrideBtn.Size = new Size(143, 32);
        overrideBtn.Click += async (_, _) => await OpenPriceOverrideDialogAsync();

        var voidBtn = XonitTheme.CreateDangerButton("Void Sale", 32);
        voidBtn.Location = new Point(169, 380);
        voidBtn.Size = new Size(143, 32);
        voidBtn.Click += async (_, _) => await OpenVoidSaleDialogAsync();

        var removeBtn = XonitTheme.CreateDangerButton("Remove Line (Del)", 32);
        removeBtn.Location = new Point(16, 422);
        removeBtn.Size = new Size(143, 32);
        removeBtn.Click += (_, _) => RemoveSelectedLine();

        var clearBtn = XonitTheme.CreateSecondaryButton("Clear Cart", 32);
        clearBtn.Location = new Point(169, 422);
        clearBtn.Size = new Size(143, 32);
        clearBtn.Click += (_, _) =>
        {
            if (_cart.Lines.Count == 0) return;
            if (MessageBox.Show("Clear all items in this cart?", "Clear Cart", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _cart.Clear();
                _selectedCustomer = null;
                UpdateCustomerButton();
                SaveRecoverySnapshot();
                RefreshCart();
            }
        };

        rightPanel.Controls.AddRange(new Control[]
        {
            _itemCountLabel,
            XonitTheme.CreateFieldLabel("SUBTOTAL", 16, 36), _subtotalLabel,
            XonitTheme.CreateFieldLabel("DISCOUNTS", 16, 90), _discountLabel,
            totalBanner,
            checkoutBtn, qtyBtn, discBtn, holdBtn, resumeBtn, overrideBtn, voidBtn, removeBtn, clearBtn
        });

        // Left cart card + styled DataGridView
        var cartCard = XonitTheme.CreateCard(new Padding(1));
        cartCard.Dock = DockStyle.Fill;
        _cartGrid = XonitTheme.CreateStyledGrid();
        _cartGrid.Columns.Add("Product", "PRODUCT");
        _cartGrid.Columns.Add("Qty", "QTY");
        _cartGrid.Columns.Add("Price", "UNIT PRICE");
        _cartGrid.Columns.Add("Discount", "DISCOUNT");
        _cartGrid.Columns.Add("Total", "LINE TOTAL");
        _cartGrid.Columns["Qty"]!.Width = 100;
        _cartGrid.Columns["Price"]!.Width = 115;
        _cartGrid.Columns["Discount"]!.Width = 105;
        _cartGrid.Columns["Total"]!.Width = 125;
        _cartGrid.CellDoubleClick += (_, _) => OpenQuantityDialog();
        _cartGrid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) { e.SuppressKeyPress = true; RemoveSelectedLine(); }
        };
        cartCard.Controls.Add(_cartGrid);

        Controls.Add(cartCard);
        Controls.Add(new Panel { Dock = DockStyle.Right, Width = 12 });
        Controls.Add(rightPanel);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        Controls.Add(topBar);
        Controls.Add(bottomBar);

        Load += async (_, _) =>
        {
            await RefreshShiftStatusAsync();
            TryRecoverUnfinishedCart();
        };
    }

    public async Task<bool> HandleShortcutKeyAsync(Keys keyCode)
    {
        switch (keyCode)
        {
            case Keys.F1: _scanBox.Focus(); return true;
            case Keys.F2: OpenQuantityDialog(); return true;
            case Keys.F3: OpenDiscountDialog(); return true;
            case Keys.F4: await HoldCartAsync(); return true;
            case Keys.F5: await OpenHeldCartsDialogAsync(); return true;
            case Keys.F6:
            case Keys.F12: await OpenPaymentCheckoutAsync(); return true;
            case Keys.F8: OpenReprintDialog(); return true;
            case Keys.Delete when !_scanBox.Focused: RemoveSelectedLine(); return true;
            default: return false;
        }
    }

    private CartLine? GetSelectedLine()
    {
        if (_cartGrid.SelectedRows.Count == 0) return null;
        var idx = _cartGrid.SelectedRows[0].Index;
        return idx >= 0 && idx < _cart.Lines.Count ? _cart.Lines[idx] : null;
    }

    private async Task RefreshShiftStatusAsync()
    {
        _openSession = await _services.CashSessionService.GetOpenSessionAsync(_services.ActiveTerminalId);
        if (_openSession is not null)
        {
            _shiftBtn.Text = $"Shift #{_openSession.CashSessionId}";
            _shiftBtn.ForeColor = XonitTheme.SuccessText;
        }
        else
        {
            _shiftBtn.Text = "Shift: Closed";
            _shiftBtn.ForeColor = XonitTheme.TextPrimary;
        }
    }

    private void UpdateCustomerButton()
    {
        _customerBtn.Text = _selectedCustomer is null ? "Customer: Walk-In" : _selectedCustomer.FullName;
        _customerBtn.ForeColor = _selectedCustomer is null ? XonitTheme.TextPrimary : XonitTheme.Primary;
    }

    private void OpenCustomerPicker()
    {
        using var picker = new CustomerPickerDialog(_services);
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        _selectedCustomer = picker.ClearedWalkIn ? null : picker.SelectedCustomer;
        _cart.SetCustomer(_selectedCustomer?.CustomerId, _selectedCustomer?.FullName);
        UpdateCustomerButton();
        SaveRecoverySnapshot();
    }

    private async Task OpenShiftDialogAsync()
    {
        await RefreshShiftStatusAsync();
        if (_openSession is null)
        {
            using var dlg = XonitTheme.CreateModalDialog("Open Cashier Shift", 360, 200);
            var floatBox = new TextBox { Location = new Point(20, 44), Width = 316, Text = "0.00", Font = new Font("Segoe UI", 12f) };
            var openBtn = XonitTheme.CreatePrimaryButton("Open Shift", 38);
            openBtn.Location = new Point(20, 108);
            openBtn.Width = 316;
            openBtn.Click += async (_, _) =>
            {
                try
                {
                    decimal.TryParse(floatBox.Text, out var amount);
                    await _services.CashSessionService.OpenShiftAsync(_services.ActiveTerminalId, _cashier.UserId, Money.ToMinorUnits(Math.Max(0m, amount)));
                    dlg.DialogResult = DialogResult.OK;
                    dlg.Close();
                }
                catch (Exception ex) { MessageBox.Show(ex.Message, "Shift Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            dlg.Controls.AddRange(new Control[] { XonitTheme.CreateFieldLabel("OPENING CASH FLOAT (Rs.)", 20, 24), floatBox, openBtn });
            dlg.AcceptButton = openBtn;
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                await RefreshShiftStatusAsync();
                _statusLabel.Text = $"Shift #{_openSession?.CashSessionId} opened.";
            }
            return;
        }

        var expected = await _services.CashSessionService.GetExpectedCashAsync(_openSession.CashSessionId);
        using var closeDlg = XonitTheme.CreateModalDialog($"Manage Shift #{_openSession.CashSessionId}", 400, 280);
        var expLabel = new Label
        {
            Text = $"Expected Cash in Drawer: {Money.Format(expected)}",
            Location = new Point(20, 18),
            AutoSize = true,
            Font = XonitTheme.HeadingFont,
            ForeColor = XonitTheme.Primary
        };
        var actualBox = new TextBox { Location = new Point(20, 74), Width = 356, Text = Money.FromMinorUnits(expected).ToString("0.00"), Font = new Font("Segoe UI", 12f) };
        var notesBox = new TextBox { Location = new Point(20, 128), Width = 356, PlaceholderText = "Optional shift close notes..." };
        var cashInBtn = XonitTheme.CreateSecondaryButton("Cash In / Out", 36);
        cashInBtn.Location = new Point(20, 182);
        cashInBtn.Width = 140;
        cashInBtn.Click += async (_, _) =>
        {
            using var adjDlg = XonitTheme.CreateModalDialog("Cash In / Out", 360, 240);
            var typeCombo = new ComboBox { Location = new Point(20, 42), Width = 316, DropDownStyle = ComboBoxStyle.DropDownList };
            typeCombo.Items.AddRange(new object[] { "Cash In (Add to Drawer)", "Cash Out (Remove from Drawer)" });
            typeCombo.SelectedIndex = 0;
            var amtBox = new TextBox { Location = new Point(20, 96), Width = 316, Text = "0.00" };
            var reasonBox = new TextBox { Location = new Point(20, 146), Width = 316, Text = "Petty cash / float adjustment" };
            var saveBtn = XonitTheme.CreatePrimaryButton("Record", 34);
            saveBtn.Location = new Point(20, 186);
            saveBtn.Width = 316;
            saveBtn.Click += async (_, _) =>
            {
                try
                {
                    decimal.TryParse(amtBox.Text, out var a);
                    await _services.CashSessionService.RecordCashInOutAsync(_openSession.CashSessionId, typeCombo.SelectedIndex == 0, Money.ToMinorUnits(a), reasonBox.Text.Trim(), _cashier.UserId);
                    adjDlg.DialogResult = DialogResult.OK;
                    adjDlg.Close();
                }
                catch (Exception ex) { MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            adjDlg.Controls.AddRange(new Control[] { XonitTheme.CreateFieldLabel("TYPE", 20, 22), typeCombo, XonitTheme.CreateFieldLabel("AMOUNT", 20, 76), amtBox, XonitTheme.CreateFieldLabel("REASON", 20, 126), reasonBox, saveBtn });
            if (adjDlg.ShowDialog(closeDlg) == DialogResult.OK)
            {
                expected = await _services.CashSessionService.GetExpectedCashAsync(_openSession.CashSessionId);
                expLabel.Text = $"Expected Cash in Drawer: {Money.Format(expected)}";
                actualBox.Text = Money.FromMinorUnits(expected).ToString("0.00");
            }
        };

        var closeBtn = XonitTheme.CreateDangerButton("Close Shift & Reconcile", 36);
        closeBtn.Location = new Point(172, 182);
        closeBtn.Width = 204;
        closeBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(actualBox.Text, out var counted);
                var closed = await _services.CashSessionService.CloseShiftAsync(_openSession.CashSessionId, Money.ToMinorUnits(Math.Max(0m, counted)), notesBox.Text.Trim());
                MessageBox.Show(
                    $"Shift #{closed.CashSessionId} closed.\nExpected: {Money.Format(closed.ExpectedCashMinor)}\nActual: {Money.Format(closed.ActualCashMinor ?? 0)}\nVariance: {Money.Format(closed.VarianceMinor ?? 0)}",
                    "Shift Closed",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                closeDlg.DialogResult = DialogResult.OK;
                closeDlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Close Shift Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        closeDlg.Controls.AddRange(new Control[] { expLabel, XonitTheme.CreateFieldLabel("COUNTED ACTUAL CASH (Rs.)", 20, 54), actualBox, XonitTheme.CreateFieldLabel("NOTES", 20, 108), notesBox, cashInBtn, closeBtn });
        if (closeDlg.ShowDialog(this) == DialogResult.OK)
            await RefreshShiftStatusAsync();
    }

    private async Task HandleScanOrSearchAsync()
    {
        var input = _scanBox.Text.Trim();
        if (string.IsNullOrEmpty(input)) return;

        var rules = await _services.BarcodeRules.GetAllAsync(activeOnly: true);
        var scan = BarcodeEngine.Parse(input, rules);
        if (!scan.IsValid)
        {
            _statusLabel.Text = $"Invalid barcode: {scan.Error}";
            return;
        }

        var product = await _services.ProductService.LookupByBarcodeAsync(scan.LookupCode);
        if (product is null)
        {
            var page = await _services.ProductService.SearchAsync(new ProductSearchQuery { SearchText = scan.LookupCode, PageSize = 5 });
            product = page.Items.FirstOrDefault();
        }

        if (product is null)
        {
            _statusLabel.Text = $"No product found for '{input}' ({scan.Format}).";
            return;
        }

        var qtyMilli = scan.EmbeddedQuantityMilli ?? Quantity.Scale;
        _cart.AddProduct(product, qtyMilli);
        if (scan.EmbeddedPriceMinor.HasValue && product.SellingPriceMinor > 0)
            _cart.OverrideUnitPrice(product.ProductId, scan.EmbeddedPriceMinor.Value);

        _scanBox.Clear();
        SaveRecoverySnapshot();
        RefreshCart();
        _statusLabel.Text = scan.MatchedRuleName is null
            ? $"Added '{product.ProductName}' — {Money.Format(product.SellingPriceMinor)}"
            : $"Added '{product.ProductName}' ({Quantity.Format(qtyMilli)} {product.UnitCode}) via {scan.MatchedRuleName}";
    }

    private void OpenQuantityDialog()
    {
        var line = GetSelectedLine();
        if (line is null) return;

        using var dlg = XonitTheme.CreateModalDialog($"Edit Quantity — {line.ProductName}", 340, 170);
        var qtyBox = new TextBox { Location = new Point(20, 44), Width = 296, Font = new Font("Segoe UI", 12f), Text = Quantity.FromMilliUnits(line.QuantityMilli).ToString("0.###") };
        var okBtn = XonitTheme.CreatePrimaryButton("Update", 36);
        okBtn.Location = new Point(20, 96);
        okBtn.Width = 190;
        okBtn.Click += (_, _) =>
        {
            if (decimal.TryParse(qtyBox.Text, out var q) && q >= 0)
            {
                _cart.UpdateQuantity(line.ProductId, Quantity.ToMilliUnits(q));
                SaveRecoverySnapshot();
                RefreshCart();
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
        };
        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 36);
        cancelBtn.Location = new Point(220, 96);
        cancelBtn.Width = 96;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { XonitTheme.CreateFieldLabel($"Quantity ({line.UnitCode})", 20, 22), qtyBox, okBtn, cancelBtn });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        qtyBox.SelectAll();
        dlg.ShowDialog(this);
    }

    private async Task OpenPriceOverrideDialogAsync()
    {
        if (!await EnsurePermissionAsync(RetailPOS.Application.Authorization.PermissionKeys.PosPriceOverride, "Price Override"))
            return;

        var line = GetSelectedLine();
        if (line is null) { _statusLabel.Text = "Select a cart line first to override its price."; return; }

        using var dlg = XonitTheme.CreateModalDialog($"Price Override — {line.ProductName}", 360, 180);
        var priceBox = new TextBox { Location = new Point(20, 44), Width = 316, Font = new Font("Segoe UI", 12f), Text = Money.FromMinorUnits(line.UnitPriceMinor).ToString("0.00") };
        var okBtn = XonitTheme.CreatePrimaryButton("Apply Override", 36);
        okBtn.Location = new Point(20, 102);
        okBtn.Width = 208;
        okBtn.Click += (_, _) =>
        {
            if (decimal.TryParse(priceBox.Text, out var newPrice) && newPrice >= 0)
            {
                var newMinor = Money.ToMinorUnits(newPrice);
                _cart.OverrideUnitPrice(line.ProductId, newMinor);
                _ = _services.LossPrevention.RecordEventAsync(new SecurityEvent
                {
                    EventType = "PriceOverride",
                    UserId = _cashier.UserId,
                    TerminalId = _services.ActiveTerminalId,
                    RelatedEntityType = "Product",
                    RelatedEntityId = line.ProductId.ToString(),
                    AmountMinor = newMinor,
                    Reason = $"Override price for {line.ProductName}",
                    Severity = SecurityEventSeverity.Medium
                });
                SaveRecoverySnapshot();
                RefreshCart();
                _statusLabel.Text = $"Overrode price for '{line.ProductName}' to {Money.Format(newMinor)}.";
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
        };
        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 36);
        cancelBtn.Location = new Point(238, 102);
        cancelBtn.Width = 98;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { XonitTheme.CreateFieldLabel("NEW UNIT PRICE (Rs.)", 20, 22), priceBox, okBtn, cancelBtn });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        priceBox.SelectAll();
        dlg.ShowDialog(this);
    }

    private void OpenDiscountDialog()
    {
        using var dlg = XonitTheme.CreateModalDialog("Apply Discount", 380, 240);
        var line = GetSelectedLine();
        var scopeCombo = new ComboBox { Location = new Point(20, 42), Width = 336, DropDownStyle = ComboBoxStyle.DropDownList };
        scopeCombo.Items.Add("Bill Discount (Entire Cart)");
        if (line is not null) scopeCombo.Items.Add($"Item Discount ({line.ProductName})");
        scopeCombo.SelectedIndex = line is not null ? 1 : 0;

        var typeCombo = new ComboBox { Location = new Point(20, 96), Width = 162, DropDownStyle = ComboBoxStyle.DropDownList };
        typeCombo.Items.AddRange(new object[] { "Percentage (%)", "Fixed Amount (Rs.)", "Remove Discount" });
        typeCombo.SelectedIndex = 0;

        var valBox = new TextBox { Location = new Point(194, 96), Width = 162, Text = "0" };

        var okBtn = XonitTheme.CreatePrimaryButton("Apply Discount", 38);
        okBtn.Location = new Point(20, 158);
        okBtn.Width = 228;
        okBtn.Click += (_, _) =>
        {
            decimal.TryParse(valBox.Text, out var val);
            var type = typeCombo.SelectedIndex switch
            {
                0 => DiscountType.Percentage,
                1 => DiscountType.FixedAmount,
                _ => DiscountType.None
            };
            if (scopeCombo.SelectedIndex == 0 || line is null)
                _cart.SetBillDiscount(type, Math.Max(0m, val));
            else
                _cart.SetItemDiscount(line.ProductId, type, Math.Max(0m, val));

            SaveRecoverySnapshot();
            RefreshCart();
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };

        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 38);
        cancelBtn.Location = new Point(260, 158);
        cancelBtn.Width = 96;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Apply To", 20, 22), scopeCombo,
            XonitTheme.CreateFieldLabel("Discount Type", 20, 76), typeCombo,
            XonitTheme.CreateFieldLabel("Value", 194, 76), valBox,
            okBtn, cancelBtn
        });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        dlg.ShowDialog(this);
    }

    private async Task OpenPaymentCheckoutAsync()
    {
        if (_cart.Lines.Count == 0)
        {
            _statusLabel.Text = "Cart is empty. Scan a product first.";
            return;
        }

        // Refresh customer balance prior to credit checkout
        if (_selectedCustomer is not null)
            _selectedCustomer = await _services.CustomerService.GetByIdAsync(_selectedCustomer.CustomerId);

        var totals = _cart.CalculateTotals();
        using var payDlg = new PaymentDialog(totals.TotalMinor, _selectedCustomer);
        if (payDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var result = await _services.CheckoutService.CompleteCheckoutAsync(
                _cart,
                payDlg.Payments,
                _cashier.UserId,
                _cashier.DisplayName,
                customerId: _selectedCustomer?.CustomerId,
                cashSessionId: _openSession?.CashSessionId);

            _cart.Clear();
            _selectedCustomer = null;
            UpdateCustomerButton();
            SaveRecoverySnapshot();
            RefreshCart();

            using var preview = new ReceiptPreviewDialog(result.Receipt, _services, result.PrintError);
            preview.ShowDialog(this);
            _scanBox.Focus();
            _statusLabel.Text = $"Completed {result.Sale.ReceiptNumber} — Change: {Money.Format(result.Sale.ChangeMinor)}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Checkout Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task OpenVoidSaleDialogAsync()
    {
        if (!await EnsurePermissionAsync(RetailPOS.Application.Authorization.PermissionKeys.PosVoidSale, "Void Sale"))
            return;

        using var dlg = XonitTheme.CreateModalDialog("Void Completed Sale", 430, 225);
        var recBox = new TextBox { Location = new Point(20, 44), Width = 386, PlaceholderText = "Enter receipt number to void..." };
        var reasonBox = new TextBox { Location = new Point(20, 100), Width = 386, PlaceholderText = "Reason for voiding (required)..." };
        var voidBtn = XonitTheme.CreateDangerButton("Confirm Void Sale", 38);
        voidBtn.Location = new Point(20, 154);
        voidBtn.Width = 266;
        voidBtn.Click += async (_, _) =>
        {
            try
            {
                var sale = await _services.Sales.GetByReceiptNumberAsync(recBox.Text.Trim());
                if (sale is null) { MessageBox.Show("Receipt not found.", "Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (MessageBox.Show($"Void sale {sale.ReceiptNumber} ({Money.Format(sale.TotalMinor)}) and restore stock?", "Confirm Void", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    return;

                await _services.Sales.VoidSaleAtomicAsync(sale.SaleId, reasonBox.Text.Trim(), _cashier.UserId, DateTime.Today, _openSession?.CashSessionId);
                await _services.LossPrevention.RecordEventAsync(new SecurityEvent
                {
                    EventType = "VoidSale",
                    UserId = _cashier.UserId,
                    TerminalId = _services.ActiveTerminalId,
                    RelatedEntityType = "Sale",
                    RelatedEntityId = sale.ReceiptNumber,
                    AmountMinor = sale.TotalMinor,
                    Reason = reasonBox.Text.Trim(),
                    Severity = SecurityEventSeverity.High
                });
                MessageBox.Show($"Sale {sale.ReceiptNumber} has been voided and stock restored.", "Sale Voided", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Void Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 38);
        cancelBtn.Location = new Point(298, 154);
        cancelBtn.Width = 108;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("RECEIPT NUMBER", 20, 22), recBox,
            XonitTheme.CreateFieldLabel("VOID REASON", 20, 78), reasonBox,
            voidBtn, cancelBtn
        });
        dlg.ShowDialog(this);
    }

    private async Task<bool> EnsurePermissionAsync(string permissionKey, string actionName)
    {
        if (await _services.PermissionService.HasPermissionAsync(_cashier.UserId, permissionKey))
            return true;

        MessageBox.Show(
            $"Your role ({_cashier.RoleName ?? "Unknown"}) does not have permission for '{actionName}' ({permissionKey}).",
            "Permission Denied",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
        return false;
    }

    private void OpenReprintDialog()
    {
        using var dlg = XonitTheme.CreateModalDialog("Reprint Receipt", 420, 175);
        var recBox = new TextBox { Location = new Point(20, 44), Width = 376, PlaceholderText = "Enter receipt number (e.g. TERM-01-20261224-00001)" };
        var okBtn = XonitTheme.CreatePrimaryButton("Find & Preview", 36);
        okBtn.Location = new Point(20, 98);
        okBtn.Width = 260;
        okBtn.Click += async (_, _) =>
        {
            var sale = await _services.Sales.GetByReceiptNumberAsync(recBox.Text.Trim());
            if (sale is null)
            {
                MessageBox.Show("Receipt not found.", "Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var originalCashier = await _services.Users.GetByIdAsync(sale.CashierUserId);
            var cashierName = originalCashier?.DisplayName ?? _cashier.DisplayName;
            var receipt = _services.CheckoutService.BuildReceipt(sale, cashierName, sale.CreatedAtUtc.ToLocalTime(), isReprint: true);
            dlg.Hide();
            using var preview = new ReceiptPreviewDialog(receipt, _services);
            preview.ShowDialog(this);
            dlg.Close();
        };
        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 36);
        cancelBtn.Location = new Point(292, 98);
        cancelBtn.Width = 104;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { XonitTheme.CreateFieldLabel("Receipt Number", 20, 22), recBox, okBtn, cancelBtn });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        dlg.ShowDialog(this);
    }

    private void RemoveSelectedLine()
    {
        var line = GetSelectedLine();
        if (line is null) return;
        _cart.RemoveProduct(line.ProductId);
        SaveRecoverySnapshot();
        RefreshCart();
    }

    private async Task HoldCartAsync()
    {
        if (_cart.Lines.Count == 0) return;
        var label = _selectedCustomer is null
            ? $"Cart {DateTime.Now:HH:mm:ss} ({_cart.Lines.Count} items)"
            : $"{_selectedCustomer.FullName} — {DateTime.Now:HH:mm} ({_cart.Lines.Count} items)";
        await _services.Sales.HoldCartAsync(new HeldCart
        {
            Label = label,
            CartJson = _cart.Serialize(),
            CashierUserId = _cashier.UserId
        });
        _cart.Clear();
        _selectedCustomer = null;
        UpdateCustomerButton();
        SaveRecoverySnapshot();
        RefreshCart();
        _statusLabel.Text = "Cart placed on hold.";
    }

    private async Task OpenHeldCartsDialogAsync()
    {
        var carts = await _services.Sales.GetHeldCartsAsync();
        if (carts.Count == 0)
        {
            _statusLabel.Text = "No held carts.";
            return;
        }

        using var dlg = XonitTheme.CreateModalDialog("Held Bills", 520, 340);
        var list = new ListBox { Location = new Point(16, 16), Size = new Size(484, 236), Font = XonitTheme.BodyFont };
        foreach (var c in carts) list.Items.Add($"{c.Label}   [{c.CreatedAtUtc.ToLocalTime():HH:mm}]");
        list.SelectedIndex = 0;

        var resumeBtn = XonitTheme.CreatePrimaryButton("Resume Selected", 38);
        resumeBtn.Location = new Point(16, 268);
        resumeBtn.Width = 220;
        resumeBtn.Click += async (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            var chosen = carts[list.SelectedIndex];
            _cart.LoadFromJson(chosen.CartJson);
            _selectedCustomer = _cart.CustomerId.HasValue ? await _services.CustomerService.GetByIdAsync(_cart.CustomerId.Value) : null;
            UpdateCustomerButton();
            await _services.Sales.DeleteHeldCartAsync(chosen.HeldCartId);
            SaveRecoverySnapshot();
            RefreshCart();
            _statusLabel.Text = $"Resumed '{chosen.Label}'.";
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };

        var delBtn = XonitTheme.CreateDangerButton("Discard Selected", 38);
        delBtn.Location = new Point(248, 268);
        delBtn.Width = 148;
        delBtn.Click += async (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            var chosen = carts[list.SelectedIndex];
            await _services.Sales.DeleteHeldCartAsync(chosen.HeldCartId);
            dlg.DialogResult = DialogResult.Cancel;
            dlg.Close();
        };

        var closeBtn = XonitTheme.CreateSecondaryButton("Close", 38);
        closeBtn.Location = new Point(406, 268);
        closeBtn.Width = 94;
        closeBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { list, resumeBtn, delBtn, closeBtn });
        dlg.ShowDialog(this);
    }

    private void RefreshCart()
    {
        _cartGrid.SuspendLayout();
        _cartGrid.Rows.Clear();
        foreach (var line in _cart.Lines)
        {
            _cartGrid.Rows.Add(
                line.ProductName,
                $"{Quantity.Format(line.QuantityMilli)} {line.UnitCode}",
                Money.Format(line.UnitPriceMinor),
                Money.Format(line.DiscountMinor),
                Money.Format(line.NetTotalMinor));
        }
        _cartGrid.ResumeLayout();

        var totals = _cart.CalculateTotals();
        _itemCountLabel.Text = $"{_cart.Lines.Count} line item(s)";
        _subtotalLabel.Text = Money.Format(totals.SubtotalMinor);
        _discountLabel.Text = Money.Format(totals.ItemDiscountTotalMinor + totals.BillDiscountMinor);
        _totalLabel.Text = Money.Format(totals.TotalMinor);
    }

    private void SaveRecoverySnapshot()
    {
        try
        {
            if (_cart.Lines.Count == 0)
            {
                if (File.Exists(_recoveryFilePath)) File.Delete(_recoveryFilePath);
            }
            else
            {
                File.WriteAllText(_recoveryFilePath, _cart.Serialize());
            }
        }
        catch { }
    }

    private void TryRecoverUnfinishedCart()
    {
        try
        {
            if (!File.Exists(_recoveryFilePath)) return;
            var json = File.ReadAllText(_recoveryFilePath);
            if (string.IsNullOrWhiteSpace(json)) return;
            if (MessageBox.Show("An unfinished cart was found from the last session. Recover it?", "Recover Cart", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _cart.LoadFromJson(json);
                RefreshCart();
            }
            else
            {
                File.Delete(_recoveryFilePath);
            }
        }
        catch { }
    }
}

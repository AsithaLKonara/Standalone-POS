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

    public PosView(AppServices services, User cashier)
    {
        _services = services;
        _cashier = cashier;
        _recoveryFilePath = Path.Combine(services.Paths.ConfigDirectory, "active_cart.json");

        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Top barcode / search bar
        var topBar = XonitTheme.CreateCard(new Padding(12));
        topBar.Dock = DockStyle.Top;
        topBar.Height = 60;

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
        addBtn.Width = 110;
        addBtn.Click += async (_, _) => await HandleScanOrSearchAsync();

        var reprintBtn = XonitTheme.CreateSecondaryButton("Reprint (F8)", 34);
        reprintBtn.Dock = DockStyle.Right;
        reprintBtn.Width = 110;
        reprintBtn.Click += (_, _) => OpenReprintDialog();

        topBar.Controls.Add(_scanBox);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        topBar.Controls.Add(addBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        topBar.Controls.Add(reprintBtn);

        // Bottom shortcut strip
        var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 34, BackColor = XonitTheme.DarkNavy, Padding = new Padding(14, 8, 14, 0) };
        _statusLabel = new Label
        {
            Text = "F1 Scan   ·   F2 Qty   ·   F3 Discount   ·   F4 Hold   ·   F5 Resume   ·   F8 Reprint   ·   F12 Checkout   ·   Del Remove Line",
            ForeColor = Color.FromArgb(220, 232, 248),
            Font = XonitTheme.SmallFont,
            Dock = DockStyle.Fill
        };
        bottomBar.Controls.Add(_statusLabel);

        // Right summary & action card
        var rightPanel = XonitTheme.CreateCard(new Padding(18));
        rightPanel.Dock = DockStyle.Right;
        rightPanel.Width = 330;

        _itemCountLabel = new Label { Text = "0 items", Font = XonitTheme.SmallBoldFont, ForeColor = XonitTheme.TextSecondary, Location = new Point(18, 18), AutoSize = true };
        _subtotalLabel = new Label { Text = "Rs. 0.00", Font = XonitTheme.HeadingFont, ForeColor = XonitTheme.TextPrimary, Location = new Point(18, 62), AutoSize = true };
        _discountLabel = new Label { Text = "Rs. 0.00", Font = XonitTheme.HeadingFont, ForeColor = XonitTheme.Warning, Location = new Point(18, 118), AutoSize = true };

        var totalBanner = new Panel { Location = new Point(18, 160), Size = new Size(292, 86), BackColor = XonitTheme.PrimarySoft };
        totalBanner.Controls.Add(XonitTheme.CreateFieldLabel("TOTAL DUE", 14, 12));
        _totalLabel = new Label { Text = "Rs. 0.00", Font = XonitTheme.TotalDisplayFont, ForeColor = XonitTheme.Primary, Location = new Point(12, 30), AutoSize = true };
        totalBanner.Controls.Add(_totalLabel);

        var checkoutBtn = XonitTheme.CreatePrimaryButton("Pay & Complete Sale  (F12)", 46);
        checkoutBtn.Location = new Point(18, 266);
        checkoutBtn.Size = new Size(292, 46);
        checkoutBtn.Click += async (_, _) => await OpenPaymentCheckoutAsync();

        var qtyBtn = XonitTheme.CreateSecondaryButton("Edit Qty (F2)", 34);
        qtyBtn.Location = new Point(18, 326);
        qtyBtn.Size = new Size(141, 34);
        qtyBtn.Click += (_, _) => OpenQuantityDialog();

        var discBtn = XonitTheme.CreateSecondaryButton("Discount (F3)", 34);
        discBtn.Location = new Point(169, 326);
        discBtn.Size = new Size(141, 34);
        discBtn.Click += (_, _) => OpenDiscountDialog();

        var holdBtn = XonitTheme.CreateSecondaryButton("Hold Cart (F4)", 34);
        holdBtn.Location = new Point(18, 370);
        holdBtn.Size = new Size(141, 34);
        holdBtn.Click += async (_, _) => await HoldCartAsync();

        var resumeBtn = XonitTheme.CreateSecondaryButton("Resume (F5)", 34);
        resumeBtn.Location = new Point(169, 370);
        resumeBtn.Size = new Size(141, 34);
        resumeBtn.Click += async (_, _) => await ResumeCartAsync();

        var removeBtn = XonitTheme.CreateDangerButton("Remove Line (Del)", 34);
        removeBtn.Location = new Point(18, 416);
        removeBtn.Size = new Size(141, 34);
        removeBtn.Click += (_, _) => RemoveSelectedLine();

        var clearBtn = XonitTheme.CreateSecondaryButton("Clear Cart", 34);
        clearBtn.Location = new Point(169, 416);
        clearBtn.Size = new Size(141, 34);
        clearBtn.Click += (_, _) =>
        {
            if (_cart.Lines.Count == 0) return;
            if (MessageBox.Show("Clear all items in this cart?", "Clear Cart", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _cart.Clear();
                SaveRecoverySnapshot();
                RefreshCart();
            }
        };

        rightPanel.Controls.AddRange(new Control[]
        {
            _itemCountLabel,
            XonitTheme.CreateFieldLabel("SUBTOTAL", 18, 42), _subtotalLabel,
            XonitTheme.CreateFieldLabel("DISCOUNTS", 18, 98), _discountLabel,
            totalBanner,
            checkoutBtn, qtyBtn, discBtn, holdBtn, resumeBtn, removeBtn, clearBtn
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
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        Controls.Add(topBar);
        Controls.Add(bottomBar);

        Load += (_, _) => TryRecoverUnfinishedCart();
    }

    public async Task<bool> HandleShortcutKeyAsync(Keys keyCode)
    {
        switch (keyCode)
        {
            case Keys.F1: _scanBox.Focus(); return true;
            case Keys.F2: OpenQuantityDialog(); return true;
            case Keys.F3: OpenDiscountDialog(); return true;
            case Keys.F4: await HoldCartAsync(); return true;
            case Keys.F5: await ResumeCartAsync(); return true;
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

    private async Task HandleScanOrSearchAsync()
    {
        var input = _scanBox.Text.Trim();
        if (string.IsNullOrEmpty(input)) return;

        var product = await _services.ProductService.LookupByBarcodeAsync(input);
        if (product is null)
        {
            var page = await _services.ProductService.SearchAsync(new ProductSearchQuery { SearchText = input, PageSize = 5 });
            product = page.Items.FirstOrDefault();
        }

        if (product is null)
        {
            _statusLabel.Text = $"No product found for '{input}'.";
            return;
        }

        _cart.AddProduct(product, Quantity.Scale);
        _scanBox.Clear();
        SaveRecoverySnapshot();
        RefreshCart();
        _statusLabel.Text = $"Added '{product.ProductName}' — {Money.Format(product.SellingPriceMinor)}";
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

        var totals = _cart.CalculateTotals();
        using var payDlg = new PaymentDialog(totals.TotalMinor);
        if (payDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var result = await _services.CheckoutService.CompleteCheckoutAsync(
                _cart,
                payDlg.Payments,
                _cashier.UserId,
                _cashier.DisplayName);

            _cart.Clear();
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

    private void OpenReprintDialog()
    {
        using var dlg = XonitTheme.CreateModalDialog("Reprint Receipt", 420, 175);
        var recBox = new TextBox { Location = new Point(20, 44), Width = 376, PlaceholderText = "Enter receipt number (e.g. TERM-01-20261223-00001)" };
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
        await _services.Sales.HoldCartAsync(new HeldCart
        {
            Label = $"Cart {DateTime.Now:HH:mm:ss} ({_cart.Lines.Count} items)",
            CartJson = _cart.Serialize(),
            CashierUserId = _cashier.UserId
        });
        _cart.Clear();
        SaveRecoverySnapshot();
        RefreshCart();
        _statusLabel.Text = "Cart placed on hold.";
    }

    private async Task ResumeCartAsync()
    {
        var carts = await _services.Sales.GetHeldCartsAsync();
        if (carts.Count == 0)
        {
            _statusLabel.Text = "No held carts.";
            return;
        }

        var latest = carts[0];
        _cart.LoadFromJson(latest.CartJson);
        await _services.Sales.DeleteHeldCartAsync(latest.HeldCartId);
        SaveRecoverySnapshot();
        RefreshCart();
        _statusLabel.Text = $"Resumed '{latest.Label}'.";
    }

    private void RefreshCart()
    {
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

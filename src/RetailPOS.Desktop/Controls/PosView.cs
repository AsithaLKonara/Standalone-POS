using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

public sealed class PosView : UserControl
{
    private readonly AppServices _services;
    private readonly User _cashier;
    private readonly CartService _cart = new();
    private readonly TextBox _scanBox;
    private readonly DataGridView _cartGrid;
    private readonly Label _subtotalLabel;
    private readonly Label _discountLabel;
    private readonly Label _totalLabel;
    private readonly TextBox _cashPaidBox;
    private readonly Label _changeLabel;
    private readonly Label _statusLabel;

    public PosView(AppServices services, User cashier)
    {
        _services = services;
        _cashier = cashier;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Top barcode / search bar
        var topBar = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = XonitTheme.Surface, Padding = new Padding(12) };
        _scanBox = new TextBox { PlaceholderText = "Scan barcode or search SKU / product name (F1)...", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11f) };
        _scanBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await HandleScanOrSearchAsync();
            }
        };
        var addBtn = XonitTheme.CreatePrimaryButton("Add / Search", 32);
        addBtn.Dock = DockStyle.Right;
        addBtn.Width = 120;
        addBtn.Click += async (_, _) => await HandleScanOrSearchAsync();
        topBar.Controls.Add(_scanBox);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        topBar.Controls.Add(addBtn);

        // Bottom keyboard shortcut hint bar
        var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 32, BackColor = XonitTheme.DarkNavy, Padding = new Padding(12, 6, 12, 0) };
        _statusLabel = new Label
        {
            Text = "F1 Search · F2 Qty · F3 Discount · F4 Hold · F5 Resume · F6 Cash · F8 Reprint · F12 Checkout",
            ForeColor = Color.White,
            Font = XonitTheme.SmallFont,
            Dock = DockStyle.Fill
        };
        bottomBar.Controls.Add(_statusLabel);

        // Right summary & payment panel
        var rightPanel = new Panel { Dock = DockStyle.Right, Width = 320, BackColor = XonitTheme.Surface, Padding = new Padding(16), BorderStyle = BorderStyle.FixedSingle };
        _subtotalLabel = new Label { Text = "Rs. 0.00", Font = XonitTheme.SubheadingFont, ForeColor = XonitTheme.TextPrimary, Location = new Point(16, 40), AutoSize = true };
        _discountLabel = new Label { Text = "Rs. 0.00", Font = XonitTheme.SubheadingFont, ForeColor = XonitTheme.Warning, Location = new Point(16, 92), AutoSize = true };
        _totalLabel = new Label { Text = "Rs. 0.00", Font = new Font("Segoe UI", 22f, FontStyle.Bold), ForeColor = XonitTheme.Primary, Location = new Point(16, 146), AutoSize = true };
        _cashPaidBox = new TextBox { Location = new Point(16, 224), Size = new Size(284, 28), Font = new Font("Segoe UI", 12f), Text = "0.00" };
        _cashPaidBox.TextChanged += (_, _) => UpdateChangePreview();
        _changeLabel = new Label { Text = "Rs. 0.00", Font = XonitTheme.SubheadingFont, ForeColor = XonitTheme.Success, Location = new Point(16, 282), AutoSize = true };

        var checkoutBtn = XonitTheme.CreatePrimaryButton("Complete Sale (F12)", 44);
        checkoutBtn.Location = new Point(16, 326);
        checkoutBtn.Size = new Size(284, 44);
        checkoutBtn.Click += async (_, _) => await CompleteCheckoutAsync();

        var holdBtn = XonitTheme.CreateSecondaryButton("Hold Cart (F4)", 34);
        holdBtn.Location = new Point(16, 382);
        holdBtn.Size = new Size(138, 34);
        holdBtn.Click += async (_, _) => await HoldCartAsync();

        var resumeBtn = XonitTheme.CreateSecondaryButton("Resume (F5)", 34);
        resumeBtn.Location = new Point(162, 382);
        resumeBtn.Size = new Size(138, 34);
        resumeBtn.Click += async (_, _) => await ResumeCartAsync();

        var clearBtn = XonitTheme.CreateSecondaryButton("Clear Cart", 34);
        clearBtn.Location = new Point(16, 424);
        clearBtn.Size = new Size(284, 34);
        clearBtn.Click += (_, _) => { _cart.Clear(); RefreshCart(); };

        rightPanel.Controls.AddRange(new Control[]
        {
            new Label { Text = "Subtotal", Location = new Point(16, 20), AutoSize = true, ForeColor = XonitTheme.TextSecondary, Font = XonitTheme.SmallFont },
            _subtotalLabel,
            new Label { Text = "Discounts", Location = new Point(16, 72), AutoSize = true, ForeColor = XonitTheme.TextSecondary, Font = XonitTheme.SmallFont },
            _discountLabel,
            new Label { Text = "TOTAL DUE", Location = new Point(16, 126), AutoSize = true, ForeColor = XonitTheme.TextSecondary, Font = XonitTheme.SmallFont },
            _totalLabel,
            new Label { Text = "Cash Tendered (F6)", Location = new Point(16, 202), AutoSize = true, ForeColor = XonitTheme.TextSecondary, Font = XonitTheme.SmallFont },
            _cashPaidBox,
            new Label { Text = "Change Due", Location = new Point(16, 262), AutoSize = true, ForeColor = XonitTheme.TextSecondary, Font = XonitTheme.SmallFont },
            _changeLabel,
            checkoutBtn, holdBtn, resumeBtn, clearBtn
        });

        // Left cart grid
        _cartGrid = new DataGridView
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
        _cartGrid.Columns.Add("Product", "Product");
        _cartGrid.Columns.Add("Qty", "Qty");
        _cartGrid.Columns.Add("Price", "Unit Price");
        _cartGrid.Columns.Add("Discount", "Discount");
        _cartGrid.Columns.Add("Total", "Line Total");

        Controls.Add(_cartGrid);
        Controls.Add(new Panel { Dock = DockStyle.Right, Width = 12 });
        Controls.Add(rightPanel);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        Controls.Add(topBar);
        Controls.Add(bottomBar);
    }

    public async Task<bool> HandleShortcutKeyAsync(Keys keyCode)
    {
        switch (keyCode)
        {
            case Keys.F1: _scanBox.Focus(); return true;
            case Keys.F4: await HoldCartAsync(); return true;
            case Keys.F5: await ResumeCartAsync(); return true;
            case Keys.F6: _cashPaidBox.Focus(); _cashPaidBox.SelectAll(); return true;
            case Keys.F12: await CompleteCheckoutAsync(); return true;
            default: return false;
        }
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
        RefreshCart();
        _statusLabel.Text = $"Added '{product.ProductName}'.";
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
        _subtotalLabel.Text = Money.Format(totals.SubtotalMinor);
        _discountLabel.Text = Money.Format(totals.ItemDiscountTotalMinor + totals.BillDiscountMinor);
        _totalLabel.Text = Money.Format(totals.TotalMinor);
        _cashPaidBox.Text = Money.FromMinorUnits(totals.TotalMinor).ToString("0.00");
        UpdateChangePreview();
    }

    private void UpdateChangePreview()
    {
        var total = _cart.CalculateTotals().TotalMinor;
        if (decimal.TryParse(_cashPaidBox.Text, out var paid))
        {
            var change = Math.Max(0L, Money.ToMinorUnits(paid) - total);
            _changeLabel.Text = Money.Format(change);
        }
        else
        {
            _changeLabel.Text = "Rs. 0.00";
        }
    }

    private async Task CompleteCheckoutAsync()
    {
        if (_cart.Lines.Count == 0)
        {
            MessageBox.Show("Cart is empty.", "Checkout", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!decimal.TryParse(_cashPaidBox.Text, out var paidDecimal))
        {
            MessageBox.Show("Enter a valid cash amount.", "Checkout", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            var result = await _services.CheckoutService.CompleteCheckoutAsync(
                _cart,
                new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(paidDecimal)) },
                _cashier.UserId,
                _cashier.DisplayName);

            var msg = $"Sale completed!\nReceipt: {result.Sale.ReceiptNumber}\nTotal: {Money.Format(result.Sale.TotalMinor)}\nChange: {Money.Format(result.Sale.ChangeMinor)}";
            if (!string.IsNullOrEmpty(result.PrintError))
                msg += $"\n\nPrinting warning: {result.PrintError}";

            MessageBox.Show(msg, "Sale Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _cart.Clear();
            RefreshCart();
            _scanBox.Focus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Checkout Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task HoldCartAsync()
    {
        if (_cart.Lines.Count == 0) return;
        await _services.Sales.HoldCartAsync(new HeldCart
        {
            Label = $"Cart {DateTime.Now:HH:mm:ss}",
            CartJson = _cart.Serialize(),
            CashierUserId = _cashier.UserId
        });
        _cart.Clear();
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
        RefreshCart();
        _statusLabel.Text = $"Resumed '{latest.Label}'.";
    }
}

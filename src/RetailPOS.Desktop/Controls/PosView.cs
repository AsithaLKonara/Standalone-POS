using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Forms;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Desktop.Controls;

public sealed class PosView : UserControl
{
    private readonly AppServices _services;
    private readonly User _cashier;
    private readonly CartService _cart = new();
    private readonly string _recoveryFilePath;
    private readonly TextBox _scanBox;
    private readonly NumericUpDown _scanQtyBox;
    private readonly Label _scanReadyBadge;
    private readonly Panel _searchDropdownPanel;
    private readonly ListBox _searchListBox;
    private readonly System.Windows.Forms.Timer _searchDebounceTimer;
    private IReadOnlyList<Product> _searchResults = Array.Empty<Product>();
    private int _searchRequestVersion;
    private bool _suppressSearchTextChanged;
    private readonly TextBox _couponBox;
    private readonly DataGridView _cartGrid;
    private readonly Label _itemCountLabel;
    private readonly Label _subtotalLabel;
    private readonly Label _discountLabel;
    private readonly Label _promoLabel;
    private readonly Label _totalLabel;
    private readonly Label _statusLabel;
    private readonly Button _customerBtn;
    private readonly Button _shiftBtn;
    private Customer? _selectedCustomer;
    private CashSession? _openSession;
    private readonly Dictionary<long, long?> _productCategories = new();
    private IReadOnlyList<AdvancedPromotion> _activePromotions = Array.Empty<AdvancedPromotion>();
    private IReadOnlyList<PromotionCoupon> _activeCoupons = Array.Empty<PromotionCoupon>();
    private PromotionEvaluationResult _lastPromoEval = new(0, 0, 0, Array.Empty<AppliedPromotionLine>());
    private CustomerDisplayForm? _customerDisplay;

    public PosView(AppServices services, User cashier)
    {
        _services = services;
        _cashier = cashier;
        _recoveryFilePath = Path.Combine(services.Paths.ConfigDirectory, "active_cart.json");

        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Top barcode / search bar + Scan Qty + Ready badge + Customer + Shift controls
        var topBar = XonitTheme.CreateCard(new Padding(10));
        topBar.Dock = DockStyle.Top;
        topBar.Height = 58;

        _scanReadyBadge = XonitTheme.CreateStatusBadge("● READY", XonitTheme.SuccessText, XonitTheme.SuccessSoft);
        _scanReadyBadge.Dock = DockStyle.Left;
        _scanReadyBadge.Width = 76;
        _scanReadyBadge.TextAlign = ContentAlignment.MiddleCenter;

        var scanQtyHost = new Panel { Dock = DockStyle.Left, Width = 74, Padding = new Padding(4, 0, 4, 0) };
        scanQtyHost.Controls.Add(new Label
        {
            Text = "QTY",
            Font = new Font("Segoe UI", 6.5f, FontStyle.Bold),
            ForeColor = XonitTheme.TextSecondary,
            Location = new Point(4, 0),
            AutoSize = true
        });
        _scanQtyBox = new NumericUpDown
        {
            Minimum = 0.001m,
            Maximum = 9999m,
            DecimalPlaces = 3,
            Increment = 1m,
            Value = 1m,
            Location = new Point(4, 12),
            Width = 64,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };
        _scanQtyBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                FocusScanBox();
            }
        };
        scanQtyHost.Controls.Add(_scanQtyBox);

        _scanBox = new TextBox
        {
            PlaceholderText = "Scan barcode or type to search product name / SKU (F1)...",
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 11.5f),
            BorderStyle = BorderStyle.FixedSingle
        };
        _scanBox.TextChanged += (_, _) => OnScanBoxTextChanged();
        _scanBox.KeyDown += async (_, e) => await HandleScanBoxKeyDownAsync(e);

        var addBtn = XonitTheme.CreatePrimaryButton("Add", 34);
        addBtn.Dock = DockStyle.Right;
        addBtn.Width = 68;
        addBtn.Click += async (_, _) =>
        {
            await HandleScanOrSearchAsync();
            FocusScanBox();
        };

        _customerBtn = XonitTheme.CreateSecondaryButton("Customer: Walk-In", 34);
        _customerBtn.Dock = DockStyle.Right;
        _customerBtn.Width = 148;
        _customerBtn.Click += (_, _) => { OpenCustomerPicker(); FocusScanBox(); };

        _shiftBtn = XonitTheme.CreateSecondaryButton("Shift: Closed", 34);
        _shiftBtn.Dock = DockStyle.Right;
        _shiftBtn.Width = 108;
        _shiftBtn.Click += async (_, _) => { await OpenShiftDialogAsync(); FocusScanBox(); };

        var reprintBtn = XonitTheme.CreateSecondaryButton("Reprint (F8)", 34);
        reprintBtn.Dock = DockStyle.Right;
        reprintBtn.Width = 96;
        reprintBtn.Click += (_, _) => { OpenReprintDialog(); FocusScanBox(); };

        topBar.Controls.Add(_scanBox);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 6 });
        topBar.Controls.Add(scanQtyHost);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 6 });
        topBar.Controls.Add(_scanReadyBadge);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        topBar.Controls.Add(addBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        topBar.Controls.Add(_customerBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        topBar.Controls.Add(_shiftBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        topBar.Controls.Add(reprintBtn);

        // Live type-to-search dropdown overlay
        _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 130 };
        _searchDebounceTimer.Tick += async (_, _) =>
        {
            _searchDebounceTimer.Stop();
            await ExecuteLiveSearchAsync();
        };

        _searchDropdownPanel = new Panel
        {
            Visible = false,
            BackColor = XonitTheme.Surface,
            BorderStyle = BorderStyle.FixedSingle,
            Size = new Size(560, 260)
        };
        _searchListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 9.5f),
            ItemHeight = 28,
            DrawMode = DrawMode.OwnerDrawFixed,
            IntegralHeight = false
        };
        _searchListBox.DrawItem += DrawSearchDropdownItem;
        _searchListBox.MouseDown += async (_, e) =>
        {
            var idx = _searchListBox.IndexFromPoint(e.Location);
            if (idx >= 0 && idx < _searchResults.Count)
            {
                await AddProductToCartAsync(_searchResults[idx]);
                HideSearchDropdown();
                FocusScanBox();
            }
        };
        _searchListBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && _searchListBox.SelectedIndex >= 0 && _searchListBox.SelectedIndex < _searchResults.Count)
            {
                e.SuppressKeyPress = true;
                await AddProductToCartAsync(_searchResults[_searchListBox.SelectedIndex]);
                HideSearchDropdown();
                FocusScanBox();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                HideSearchDropdown();
                FocusScanBox();
            }
        };
        _searchDropdownPanel.Controls.Add(_searchListBox);
        _scanBox.Leave += (_, _) =>
        {
            // Delay slightly so clicking a dropdown item isn't cancelled before MouseDown fires
            BeginInvoke(() =>
            {
                if (!_searchListBox.Focused && !_searchDropdownPanel.Bounds.Contains(PointToClient(Cursor.Position)))
                    HideSearchDropdown();
            });
        };

        // Bottom shortcut strip
        var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 32, BackColor = XonitTheme.DarkNavy, Padding = new Padding(14, 7, 14, 0) };
        _statusLabel = new Label
        {
            Text = "F1 Scan  ·  ↑/↓ Search  ·  +/− Qty  ·  F2 Edit Qty  ·  F3 Discount  ·  F4 Hold  ·  F5 Resume  ·  F8 Reprint  ·  F12 Checkout  ·  Del Remove",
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

        _promoLabel = new Label { Text = "No auto-promo applied", Font = XonitTheme.SmallFont, ForeColor = XonitTheme.SuccessText, Location = new Point(16, 134), Size = new Size(296, 16) };

        var totalBanner = new Panel { Location = new Point(16, 154), Size = new Size(296, 80), BackColor = XonitTheme.PrimarySoft };
        totalBanner.Controls.Add(XonitTheme.CreateFieldLabel("TOTAL DUE", 14, 10));
        _totalLabel = new Label { Text = "Rs. 0.00", Font = XonitTheme.TotalDisplayFont, ForeColor = XonitTheme.Primary, Location = new Point(12, 28), AutoSize = true };
        totalBanner.Controls.Add(_totalLabel);

        var checkoutBtn = XonitTheme.CreatePrimaryButton("Pay & Complete Sale  (F12)", 44);
        checkoutBtn.Location = new Point(16, 246);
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

        _couponBox = new TextBox { Location = new Point(16, 480), Width = 200, PlaceholderText = "Optional coupon code..." };
        _couponBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RefreshCart(); }
        };
        var applyCouponBtn = XonitTheme.CreateSecondaryButton("Apply", 26);
        applyCouponBtn.Location = new Point(222, 478);
        applyCouponBtn.Size = new Size(90, 26);
        applyCouponBtn.Click += (_, _) => RefreshCart();

        var displayBtn = XonitTheme.CreateSecondaryButton("Toggle Customer Display", 30);
        displayBtn.Location = new Point(16, 514);
        displayBtn.Size = new Size(296, 30);
        displayBtn.Click += (_, _) => ToggleCustomerDisplay();

        var clearBtn = XonitTheme.CreateSecondaryButton("Clear Cart", 32);
        clearBtn.Location = new Point(169, 422);
        clearBtn.Size = new Size(143, 32);
        clearBtn.Click += (_, _) =>
        {
            if (_cart.Lines.Count == 0) return;
            if (MessageBox.Show("Clear all items in this cart?", "Clear Cart", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _cart.Clear();
                _productCategories.Clear();
                _couponBox.Clear();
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
            _promoLabel,
            totalBanner,
            checkoutBtn, qtyBtn, discBtn, holdBtn, resumeBtn, overrideBtn, voidBtn, removeBtn, clearBtn,
            XonitTheme.CreateFieldLabel("COUPON CODE", 16, 462), _couponBox, applyCouponBtn,
            displayBtn
        });

        // Left cart card + styled DataGridView with inline Qty editing and - / + steppers
        var cartCard = XonitTheme.CreateCard(new Padding(1));
        cartCard.Dock = DockStyle.Fill;
        _cartGrid = XonitTheme.CreateStyledGrid();
        _cartGrid.ReadOnly = false;
        _cartGrid.EditMode = DataGridViewEditMode.EditOnEnter;

        var prodCol = new DataGridViewTextBoxColumn { Name = "Product", HeaderText = "PRODUCT", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 170 };
        var decCol = new DataGridViewButtonColumn { Name = "DecQty", HeaderText = "", Text = "−", UseColumnTextForButtonValue = true, Width = 36, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, FlatStyle = FlatStyle.Flat };
        var qtyCol = new DataGridViewTextBoxColumn { Name = "Qty", HeaderText = "QTY", ReadOnly = false, Width = 68, AutoSizeMode = DataGridViewAutoSizeColumnMode.None };
        qtyCol.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        qtyCol.DefaultCellStyle.Font = XonitTheme.BodyBoldFont;
        var incCol = new DataGridViewButtonColumn { Name = "IncQty", HeaderText = "", Text = "+", UseColumnTextForButtonValue = true, Width = 36, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, FlatStyle = FlatStyle.Flat };
        var unitCol = new DataGridViewTextBoxColumn { Name = "Unit", HeaderText = "UNIT", ReadOnly = true, Width = 54, AutoSizeMode = DataGridViewAutoSizeColumnMode.None };
        var priceCol = new DataGridViewTextBoxColumn { Name = "Price", HeaderText = "UNIT PRICE", ReadOnly = true, Width = 100, AutoSizeMode = DataGridViewAutoSizeColumnMode.None };
        var discCol = new DataGridViewTextBoxColumn { Name = "Discount", HeaderText = "DISCOUNT", ReadOnly = true, Width = 92, AutoSizeMode = DataGridViewAutoSizeColumnMode.None };
        var totalCol = new DataGridViewTextBoxColumn { Name = "Total", HeaderText = "LINE TOTAL", ReadOnly = true, Width = 112, AutoSizeMode = DataGridViewAutoSizeColumnMode.None };

        _cartGrid.Columns.AddRange(prodCol, decCol, qtyCol, incCol, unitCol, priceCol, discCol, totalCol);

        _cartGrid.CellContentClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _cart.Lines.Count) return;
            var colName = _cartGrid.Columns[e.ColumnIndex].Name;
            if (colName is "DecQty" or "IncQty")
            {
                var line = _cart.Lines[e.RowIndex];
                var delta = colName == "IncQty" ? Quantity.Scale : -Quantity.Scale;
                BeginInvoke(() =>
                {
                    AdjustLineQuantity(line.ProductId, delta, e.RowIndex);
                    FocusScanBox();
                });
            }
        };
        _cartGrid.CellEndEdit += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _cart.Lines.Count) return;
            if (_cartGrid.Columns[e.ColumnIndex].Name != "Qty") return;
            var raw = _cartGrid.Rows[e.RowIndex].Cells["Qty"].Value?.ToString()?.Trim();
            var line = _cart.Lines[e.RowIndex];
            BeginInvoke(() =>
            {
                if (decimal.TryParse(raw, out var parsed) && parsed >= 0m)
                {
                    var newMilli = Quantity.ToMilliUnits(parsed);
                    _cart.UpdateQuantity(line.ProductId, newMilli);
                    SaveRecoverySnapshot();
                    RefreshCart(lastItemText: $"{line.ProductName} × {Quantity.Format(newMilli)}");
                    _statusLabel.Text = newMilli > 0
                        ? $"Updated '{line.ProductName}' qty to {Quantity.Format(newMilli)} {line.UnitCode}."
                        : $"Removed '{line.ProductName}' from cart.";
                }
                else
                {
                    _statusLabel.Text = $"Invalid quantity '{raw}'. Enter a number (e.g. 1, 2, 0.5).";
                    RefreshCart();
                }
                FocusScanBox();
            });
        };
        _cartGrid.CellClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _cartGrid.Columns[e.ColumnIndex].Name is not ("Qty" or "DecQty" or "IncQty"))
                FocusScanBox();
        };
        _cartGrid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _cartGrid.Columns[e.ColumnIndex].Name != "Qty")
                OpenQuantityDialog();
        };
        _cartGrid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) { e.SuppressKeyPress = true; RemoveSelectedLine(); FocusScanBox(); }
        };
        cartCard.Controls.Add(_cartGrid);

        Controls.Add(cartCard);
        Controls.Add(new Panel { Dock = DockStyle.Right, Width = 12 });
        Controls.Add(rightPanel);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        Controls.Add(topBar);
        Controls.Add(bottomBar);
        Controls.Add(_searchDropdownPanel);
        _searchDropdownPanel.BringToFront();

        Click += (_, _) => FocusScanBox();
        topBar.Click += (_, _) => FocusScanBox();
        rightPanel.Click += (_, _) => FocusScanBox();
        Resize += (_, _) =>
        {
            if (_searchDropdownPanel.Visible) PositionSearchDropdown();
        };

        Load += async (_, _) =>
        {
            await RefreshShiftStatusAsync();
            await LoadActivePromotionsAsync();
            TryRecoverUnfinishedCart();
            FocusScanBox();
        };
        Disposed += (_, _) =>
        {
            _searchDebounceTimer.Dispose();
            if (_customerDisplay is not null && !_customerDisplay.IsDisposed)
                _customerDisplay.Close();
        };
    }

    public void FocusScanBox()
    {
        if (IsDisposed || !Visible) return;
        if (_scanBox.CanFocus)
            _scanBox.Focus();
    }

    public void ForwardScanChar(char ch)
    {
        if (IsDisposed || !Visible) return;
        if (!_scanBox.Focused)
        {
            _scanBox.Focus();
            _scanBox.SelectionStart = _scanBox.TextLength;
        }
        _scanBox.SelectedText = ch.ToString();
    }

    public async Task<bool> HandleShortcutKeyAsync(Keys keyCode)
    {
        switch (keyCode)
        {
            case Keys.F1: FocusScanBox(); return true;
            case Keys.F2: OpenQuantityDialog(); FocusScanBox(); return true;
            case Keys.F3: OpenDiscountDialog(); FocusScanBox(); return true;
            case Keys.F4: await HoldCartAsync(); FocusScanBox(); return true;
            case Keys.F5: await OpenHeldCartsDialogAsync(); FocusScanBox(); return true;
            case Keys.F6:
            case Keys.F12: await OpenPaymentCheckoutAsync(); FocusScanBox(); return true;
            case Keys.F8: OpenReprintDialog(); FocusScanBox(); return true;
            case Keys.Add when _scanBox.TextLength == 0:
            case Keys.Oemplus when _scanBox.TextLength == 0 && (ModifierKeys & Keys.Control) == 0:
                AdjustSelectedLineQuantity(Quantity.Scale);
                return true;
            case Keys.Subtract when _scanBox.TextLength == 0:
            case Keys.OemMinus when _scanBox.TextLength == 0 && (ModifierKeys & Keys.Control) == 0:
                AdjustSelectedLineQuantity(-Quantity.Scale);
                return true;
            case Keys.Delete when !_scanBox.Focused && !_cartGrid.IsCurrentCellInEditMode:
                RemoveSelectedLine();
                FocusScanBox();
                return true;
            default: return false;
        }
    }

    private void OnScanBoxTextChanged()
    {
        if (_suppressSearchTextChanged) return;
        var text = _scanBox.Text.Trim();
        if (text.Length == 0)
        {
            _searchDebounceTimer.Stop();
            HideSearchDropdown();
            return;
        }
        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private async Task HandleScanBoxKeyDownAsync(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Down && _searchDropdownPanel.Visible && _searchListBox.Items.Count > 0)
        {
            e.SuppressKeyPress = true;
            _searchListBox.SelectedIndex = Math.Min(_searchListBox.Items.Count - 1, _searchListBox.SelectedIndex + 1);
            return;
        }
        if (e.KeyCode == Keys.Up && _searchDropdownPanel.Visible && _searchListBox.Items.Count > 0)
        {
            e.SuppressKeyPress = true;
            _searchListBox.SelectedIndex = Math.Max(0, _searchListBox.SelectedIndex - 1);
            return;
        }
        if (e.KeyCode == Keys.Escape && _searchDropdownPanel.Visible)
        {
            e.SuppressKeyPress = true;
            HideSearchDropdown();
            return;
        }
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            _searchDebounceTimer.Stop();
            await HandleScanOrSearchAsync();
            FocusScanBox();
        }
    }

    private async Task ExecuteLiveSearchAsync()
    {
        var query = _scanBox.Text.Trim();
        if (query.Length == 0)
        {
            HideSearchDropdown();
            return;
        }

        var version = ++_searchRequestVersion;
        try
        {
            var page = await _services.ProductService.SearchAsync(new ProductSearchQuery
            {
                SearchText = query,
                Page = 1,
                PageSize = 12
            });
            if (version != _searchRequestVersion || IsDisposed) return;

            _searchResults = page.Items;
            _searchListBox.BeginUpdate();
            _searchListBox.Items.Clear();
            foreach (var p in _searchResults)
                _searchListBox.Items.Add(p);
            if (_searchListBox.Items.Count > 0)
                _searchListBox.SelectedIndex = 0;
            _searchListBox.EndUpdate();

            if (_searchResults.Count > 0)
            {
                PositionSearchDropdown();
                _searchDropdownPanel.Visible = true;
                _searchDropdownPanel.BringToFront();
            }
            else
            {
                HideSearchDropdown();
            }
        }
        catch (Exception ex)
        {
            _services.Logger.Warning(ex, "Live POS search failed for query '{Query}'.", query);
        }
    }

    private void PositionSearchDropdown()
    {
        var screenPos = _scanBox.PointToScreen(new Point(0, _scanBox.Height + 2));
        var clientPos = PointToClient(screenPos);
        var desiredWidth = Math.Max(_scanBox.Width, 520);
        var rowCount = Math.Clamp(_searchResults.Count, 1, 8);
        var desiredHeight = rowCount * _searchListBox.ItemHeight + 4;
        _searchDropdownPanel.SetBounds(clientPos.X, clientPos.Y, desiredWidth, desiredHeight);
    }

    private void HideSearchDropdown()
    {
        _searchDropdownPanel.Visible = false;
        _searchResults = Array.Empty<Product>();
    }

    private void DrawSearchDropdownItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _searchListBox.Items.Count) return;
        if (_searchListBox.Items[e.Index] is not Product p) return;

        var selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        var bg = selected ? XonitTheme.PrimarySoft : XonitTheme.Surface;
        using (var bgBrush = new SolidBrush(bg))
            e.Graphics.FillRectangle(bgBrush, e.Bounds);

        var priceText = Money.Format(p.SellingPriceMinor);
        var stockText = $"Stock: {Quantity.Format(p.AvailableStockMilli)} {p.UnitCode}";
        var metaText = $"{p.Sku}  ·  {p.PrimaryBarcode ?? "No barcode"}  ·  {stockText}";

        using var nameBrush = new SolidBrush(selected ? XonitTheme.Primary : XonitTheme.TextPrimary);
        using var metaBrush = new SolidBrush(p.AvailableStockMilli <= 0 ? XonitTheme.Danger : XonitTheme.TextSecondary);
        using var priceBrush = new SolidBrush(XonitTheme.DarkNavy);

        var priceWidth = e.Graphics.MeasureString(priceText, XonitTheme.BodyBoldFont).Width;
        var nameWidth = e.Graphics.MeasureString(p.ProductName, XonitTheme.BodyBoldFont).Width;
        var nameRect = new Rectangle(e.Bounds.X + 10, e.Bounds.Y + 2, (int)Math.Min(nameWidth + 8, Math.Max(80, e.Bounds.Width - priceWidth - 26)), e.Bounds.Height - 4);
        using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
        e.Graphics.DrawString(p.ProductName, selected ? XonitTheme.BodyBoldFont : XonitTheme.BodyFont, nameBrush, nameRect, fmt);

        var metaX = nameRect.Right + 6;
        var metaAvail = e.Bounds.Right - (int)priceWidth - 16 - metaX;
        if (metaAvail > 60)
        {
            var metaRect = new Rectangle(metaX, e.Bounds.Y + 2, metaAvail, e.Bounds.Height - 4);
            e.Graphics.DrawString($"({metaText})", XonitTheme.SmallFont, metaBrush, metaRect, fmt);
        }
        e.Graphics.DrawString(priceText, XonitTheme.BodyBoldFont, priceBrush, e.Bounds.Right - priceWidth - 10, e.Bounds.Y + 5);

        using var sepPen = new Pen(XonitTheme.Border);
        e.Graphics.DrawLine(sepPen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
    }

    private void AdjustSelectedLineQuantity(long deltaMilli)
    {
        var line = GetSelectedLine() ?? _cart.Lines.LastOrDefault();
        if (line is null) return;
        var rowIndex = _cart.Lines.ToList().FindIndex(l => l.ProductId == line.ProductId);
        AdjustLineQuantity(line.ProductId, deltaMilli, rowIndex);
        FocusScanBox();
    }

    private void AdjustLineQuantity(long productId, long deltaMilli, int preferredRowIndex = -1)
    {
        var line = _cart.Lines.FirstOrDefault(l => l.ProductId == productId);
        if (line is null) return;

        var newMilli = Math.Max(0L, line.QuantityMilli + deltaMilli);
        _cart.UpdateQuantity(productId, newMilli);
        SaveRecoverySnapshot();
        RefreshCart(lastItemText: newMilli > 0 ? $"{line.ProductName} × {Quantity.Format(newMilli)}" : $"Removed {line.ProductName}");

        if (preferredRowIndex >= 0 && _cartGrid.Rows.Count > 0)
        {
            var idx = Math.Clamp(preferredRowIndex, 0, _cartGrid.Rows.Count - 1);
            _cartGrid.ClearSelection();
            _cartGrid.Rows[idx].Selected = true;
        }
        _statusLabel.Text = newMilli > 0
            ? $"'{line.ProductName}' qty: {Quantity.Format(newMilli)} {line.UnitCode}"
            : $"Removed '{line.ProductName}' from cart.";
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

        // 1. Always prioritize exact barcode match (so hardware barcode scanners add immediately)
        var product = await _services.ProductService.LookupByBarcodeAsync(scan.LookupCode);
        if (product is not null)
        {
            await AddProductToCartAsync(product, scan);
            HideSearchDropdown();
            return;
        }

        // 2. If the cashier navigated the type-to-search dropdown, add the highlighted item
        if (_searchDropdownPanel.Visible && _searchListBox.SelectedIndex >= 0 && _searchListBox.SelectedIndex < _searchResults.Count)
        {
            await AddProductToCartAsync(_searchResults[_searchListBox.SelectedIndex], scan);
            HideSearchDropdown();
            return;
        }

        // 3. Fallback to first text/SKU match
        var page = await _services.ProductService.SearchAsync(new ProductSearchQuery { SearchText = scan.LookupCode, PageSize = 5 });
        product = page.Items.FirstOrDefault();
        if (product is null)
        {
            _statusLabel.Text = $"No product found for '{input}' ({scan.Format}).";
            _scanBox.SelectAll();
            return;
        }

        await AddProductToCartAsync(product, scan);
        HideSearchDropdown();
    }

    private Task AddProductToCartAsync(Product product, BarcodeScanResult? scan = null)
    {
        var multiplierMilli = Quantity.ToMilliUnits(Math.Max(0.001m, _scanQtyBox.Value));
        var qtyMilli = scan?.EmbeddedQuantityMilli ?? multiplierMilli;

        _productCategories[product.ProductId] = product.CategoryId;
        _cart.AddProduct(product, qtyMilli);
        if (scan?.EmbeddedPriceMinor.HasValue == true && product.SellingPriceMinor > 0)
            _cart.OverrideUnitPrice(product.ProductId, scan.EmbeddedPriceMinor.Value);

        _suppressSearchTextChanged = true;
        _scanBox.Clear();
        _suppressSearchTextChanged = false;
        _scanQtyBox.Value = 1m;

        SaveRecoverySnapshot();
        RefreshCart(lastItemText: $"{product.ProductName}  ({Quantity.Format(qtyMilli)} {product.UnitCode})");

        // Highlight the newly added/updated line so + / - keys work on it immediately
        var idx = _cart.Lines.ToList().FindIndex(l => l.ProductId == product.ProductId);
        if (idx >= 0 && idx < _cartGrid.Rows.Count)
        {
            _cartGrid.ClearSelection();
            _cartGrid.Rows[idx].Selected = true;
        }

        _statusLabel.Text = scan?.MatchedRuleName is null
            ? $"Added '{product.ProductName}' ({Quantity.Format(qtyMilli)} {product.UnitCode}) — {Money.Format(product.SellingPriceMinor)}"
            : $"Added '{product.ProductName}' ({Quantity.Format(qtyMilli)} {product.UnitCode}) via {scan.MatchedRuleName}";
        return Task.CompletedTask;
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
                _ = _services.ElectronicJournal.AppendAsync(
                    "PriceOverride",
                    _services.ActiveTerminalId,
                    _cashier.UserId,
                    line.Sku,
                    new { line.ProductId, line.ProductName, NewPriceMinor = newMinor });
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

        var appliedPromoLines = _lastPromoEval.AppliedPromotions;
        var autoPromoDiscount = _cart.BillDiscountType == DiscountType.None ? _lastPromoEval.TotalDiscountMinor : 0L;
        var totals = _cart.CalculateTotals();
        var payableTotal = Math.Max(0L, totals.TotalMinor - autoPromoDiscount);

        using var payDlg = new PaymentDialog(payableTotal, _selectedCustomer);
        if (payDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var appliedAutoPromoToCart = false;
            if (autoPromoDiscount > 0 && _cart.BillDiscountType == DiscountType.None)
            {
                _cart.SetBillDiscount(DiscountType.FixedAmount, Money.FromMinorUnits(autoPromoDiscount));
                appliedAutoPromoToCart = true;
            }

            CheckoutResult result;
            try
            {
                result = await _services.CheckoutService.CompleteCheckoutAsync(
                    _cart,
                    payDlg.Payments,
                    _cashier.UserId,
                    _cashier.DisplayName,
                    customerId: _selectedCustomer?.CustomerId,
                    cashSessionId: _openSession?.CashSessionId);
            }
            catch
            {
                if (appliedAutoPromoToCart)
                    _cart.SetBillDiscount(DiscountType.None, 0m);
                throw;
            }

            if (appliedAutoPromoToCart && appliedPromoLines.Count > 0)
            {
                try
                {
                    await _services.Promotions.RecordSaleApplicationsAsync(result.Sale.SaleId, appliedPromoLines);
                    await LoadActivePromotionsAsync();
                }
                catch (Exception ex)
                {
                    _services.Logger.Warning(ex, "Failed to persist promotion applications for sale {SaleId}.", result.Sale.SaleId);
                }
            }

            await _services.ElectronicJournal.AppendAsync(
                "Sale",
                _services.ActiveTerminalId,
                _cashier.UserId,
                result.Sale.ReceiptNumber,
                new
                {
                    result.Sale.SaleId,
                    result.Sale.TotalMinor,
                    PromoDiscountMinor = autoPromoDiscount,
                    ItemCount = result.Sale.Items.Count,
                    PaymentCount = result.Sale.Payments.Count
                });

            if (payDlg.Payments.Any(p => p.Method == PaymentMethod.Cash))
                await TryKickCashDrawerAsync();

            _cart.Clear();
            _productCategories.Clear();
            _couponBox.Clear();
            _selectedCustomer = null;
            UpdateCustomerButton();
            SaveRecoverySnapshot();
            RefreshCart(lastItemText: $"Thank you! Change: {Money.Format(result.Sale.ChangeMinor)}");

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
                await _services.ElectronicJournal.AppendAsync(
                    "VoidSale",
                    _services.ActiveTerminalId,
                    _cashier.UserId,
                    sale.ReceiptNumber,
                    new { sale.SaleId, sale.TotalMinor, Reason = reasonBox.Text.Trim() });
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

        var ask = MessageBox.Show(
            $"Your role ({_cashier.RoleName ?? "Unknown"}) does not have permission for '{actionName}' ({permissionKey}).\n\nWould you like a manager to authorize this action now?",
            "Manager Approval Required",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (ask != DialogResult.Yes) return false;

        using var dlg = new ManagerApprovalDialog(_services, permissionKey, actionName);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.ApprovedByUser is null)
            return false;

        await _services.ElectronicJournal.AppendAsync(
            "ManagerApproval",
            _services.ActiveTerminalId,
            dlg.ApprovedByUser.UserId,
            permissionKey,
            new { Action = actionName, RequestedByUserId = _cashier.UserId, ApprovedBy = dlg.ApprovedByUser.Username });
        return true;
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

    private void RefreshCart(string? lastItemText = null)
    {
        _cartGrid.SuspendLayout();
        _cartGrid.Rows.Clear();
        foreach (var line in _cart.Lines)
        {
            _cartGrid.Rows.Add(
                line.ProductName,
                "−",
                Quantity.Format(line.QuantityMilli),
                "+",
                line.UnitCode,
                Money.Format(line.UnitPriceMinor),
                Money.Format(line.DiscountMinor),
                Money.Format(line.NetTotalMinor));
        }
        _cartGrid.ResumeLayout();

        var promoInputs = _cart.Lines
            .Select(l => new PromoCartLineInput(
                l.ProductId,
                _productCategories.GetValueOrDefault(l.ProductId),
                l.ProductName,
                l.UnitPriceMinor,
                l.QuantityMilli))
            .ToList();

        _lastPromoEval = PromotionEngine.Evaluate(
            promoInputs,
            _activePromotions,
            DateTime.Now,
            customerGroupId: null,
            enteredCouponCode: _couponBox.Text.Trim(),
            coupons: _activeCoupons);

        var totals = _cart.CalculateTotals();
        var autoPromoDiscount = _cart.BillDiscountType == DiscountType.None ? _lastPromoEval.TotalDiscountMinor : 0L;
        var totalDiscount = totals.ItemDiscountTotalMinor + totals.BillDiscountMinor + autoPromoDiscount;
        var finalDue = Math.Max(0L, totals.TotalMinor - autoPromoDiscount);

        _itemCountLabel.Text = $"{_cart.Lines.Count} line item(s)";
        _subtotalLabel.Text = Money.Format(totals.SubtotalMinor);
        _discountLabel.Text = Money.Format(totalDiscount);
        _promoLabel.Text = autoPromoDiscount > 0
            ? $"Promo: {string.Join(", ", _lastPromoEval.AppliedPromotions.Select(p => p.PromotionName))} (-{Money.Format(autoPromoDiscount)})"
            : (!string.IsNullOrWhiteSpace(_couponBox.Text) ? "Coupon not applicable to current cart" : "No auto-promo applied");
        _totalLabel.Text = Money.Format(finalDue);

        if (_customerDisplay is not null && !_customerDisplay.IsDisposed)
        {
            var displayItem = lastItemText ?? (_cart.Lines.LastOrDefault()?.ProductName ?? "Welcome!");
            _customerDisplay.UpdateDisplay(displayItem, finalDue, totalDiscount);
        }
    }

    private async Task LoadActivePromotionsAsync()
    {
        try
        {
            _activePromotions = await _services.Promotions.GetAllAsync(activeOnly: true);
            _activeCoupons = await _services.Promotions.GetCouponsAsync();
        }
        catch (Exception ex)
        {
            _services.Logger.Warning(ex, "Unable to load active promotions in POS.");
        }
    }

    private async Task TryKickCashDrawerAsync()
    {
        try
        {
            var target = await _services.Settings.GetValueAsync("printer.target");
            if (string.IsNullOrWhiteSpace(target)) return;
            await new EscPosCashDrawer(target.Trim()).OpenDrawerAsync();
        }
        catch (Exception ex)
        {
            _services.Logger.Warning(ex, "Cash drawer kick failed.");
            try
            {
                await _services.HardwareDevices.LogEventAsync(null, "DrawerKick", "ERROR", ex.Message);
            }
            catch { }
        }
    }

    private void ToggleCustomerDisplay()
    {
        if (_customerDisplay is not null && !_customerDisplay.IsDisposed)
        {
            _customerDisplay.Close();
            _customerDisplay = null;
            _statusLabel.Text = "Customer display closed.";
            return;
        }
        _customerDisplay = new CustomerDisplayForm("XONIT Supermarket");
        _customerDisplay.MoveToSecondaryScreenIfAvailable();
        _customerDisplay.Show();
        RefreshCart();
        _statusLabel.Text = "Customer display opened.";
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

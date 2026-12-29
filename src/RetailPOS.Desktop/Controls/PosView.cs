using System.Drawing;
using System.Globalization;
using RetailPOS.Application.Authorization;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Forms;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Desktop.Controls;

/// <summary>
/// XONIT 5.0 Touch-First Enterprise POS Terminal (Touch UI/UX Plan §3).
/// Optimized for zero-mouse / zero-keyboard touchscreen checkout while keeping
/// hardware barcode scanners and keyboard shortcuts (F1–F12, +/-, Del) 100% live.
/// </summary>
public sealed class PosView : UserControl
{
    private readonly AppServices _services;
    private readonly User _cashier;
    private readonly CartService _cart = new();
    private readonly string _recoveryFilePath;

    // Top scan/search controls
    private readonly TextBox _scanBox;
    private readonly TouchButton _scanQtyBtn;
    private decimal _pendingScanQty = 1m;
    private readonly Panel _searchDropdownPanel;
    private readonly ListBox _searchListBox;
    private readonly System.Windows.Forms.Timer _searchDebounceTimer;
    private IReadOnlyList<Product> _searchResults = Array.Empty<Product>();
    private int _searchRequestVersion;
    private bool _suppressSearchTextChanged;

    // Product browser controls (left area)
    private readonly FlowLayoutPanel _categoryBar;
    private readonly FlowLayoutPanel _productGrid;
    private readonly Label _catalogPageLabel;
    private readonly TouchButton _prevPageBtn;
    private readonly TouchButton _nextPageBtn;
    private long? _activeCategoryId;
    private int _catalogPage = 1;
    private int _catalogTotalPages = 1;
    private const int CatalogPageSize = 30;

    // Right checkout panel controls
    private readonly FlowLayoutPanel _cartListPanel;
    private readonly Label _itemCountLabel;
    private readonly Label _subtotalLabel;
    private readonly Label _discountLabel;
    private readonly Label _promoLabel;
    private readonly Label _totalLabel;
    private readonly TouchButton _chargeBtn;
    private readonly TouchButton _customerBtn;
    private readonly TouchButton _shiftBtn;
    private readonly TouchButton _lowStockBtn;
    private readonly TouchButton _couponBtn;
    private readonly Label _statusLabel;

    // Session & runtime state
    private Customer? _selectedCustomer;
    private CashSession? _openSession;
    private long? _selectedProductId;
    private string _couponCode = string.Empty;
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
        XonitTheme.EnableDoubleBuffering(this);

        // ============================================================
        // BOTTOM STATUS BAR (spans full width with 12px gap above it)
        // ============================================================
        var bottomBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 32,
            BackColor = XonitTheme.DarkNavy,
            Padding = new Padding(14, 0, 14, 0)
        };
        _statusLabel = new Label
        {
            Text = "Ready to scan barcode or tap any product card  ·  F1 Scan  ·  F2 Qty  ·  F4 Hold  ·  F12 Charge",
            ForeColor = Color.FromArgb(228, 228, 231),
            Font = XonitTheme.SmallFont,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
        bottomBar.Controls.Add(_statusLabel);

        // ============================================================
        // RIGHT CHECKOUT & CART PANEL (generous section gaps)
        // ============================================================
        var rightPanel = XonitTheme.CreateCard(new Padding(14));
        rightPanel.Dock = DockStyle.Right;
        rightPanel.Width = 404;

        // Cart header with crisp vertically-centered rounded count pill
        var cartHeader = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = XonitTheme.Surface };
        var saleTitle = new Label
        {
            Text = "CURRENT SALE",
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            ForeColor = XonitTheme.DarkNavy,
            Dock = DockStyle.Left,
            Width = 160,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var countPillHost = new Panel { Dock = DockStyle.Right, Width = 92, BackColor = XonitTheme.Surface };
        _itemCountLabel = new Label
        {
            Text = string.Empty,
            Tag = "0 line(s)",
            Font = XonitTheme.SmallBoldFont,
            ForeColor = XonitTheme.Primary,
            BackColor = XonitTheme.Surface,
            Location = new Point(4, 4),
            Size = new Size(86, 28)
        };
        _itemCountLabel.Paint += (_, pe) =>
        {
            pe.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, _itemCountLabel.Width - 1, _itemCountLabel.Height - 1);
            using var path = TouchDrawing.CreateRoundedRect(r, 8);
            using (var b = new SolidBrush(XonitTheme.PrimarySoft)) pe.Graphics.FillPath(b, path);
            using (var p = new Pen(ColorTranslator.FromHtml("#BFDBFE"), 1f)) pe.Graphics.DrawPath(p, path);
            var labelText = _itemCountLabel.Tag as string ?? "0 line(s)";
            TextRenderer.DrawText(pe.Graphics, labelText, _itemCountLabel.Font, r, _itemCountLabel.ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        };
        countPillHost.Controls.Add(_itemCountLabel);
        cartHeader.Controls.Add(saleTitle);
        cartHeader.Controls.Add(countPillHost);

        // Customer + Coupon compact touch chips
        var metaRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 46, ColumnCount = 2, RowCount = 1, Padding = Padding.Empty };
        metaRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
        metaRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
        _customerBtn = TouchButton.Secondary("Walk-In Customer", 44);
        _customerBtn.MinimumSize = new Size(TouchMetrics.MinTarget, 44);
        _customerBtn.Dock = DockStyle.Fill;
        _customerBtn.Margin = new Padding(0, 0, 5, 0);
        _customerBtn.Font = XonitTheme.SmallBoldFont;
        _customerBtn.Click += (_, _) => { OpenCustomerPicker(); FocusScanBox(); };

        _couponBtn = TouchButton.Secondary("Coupon", 44);
        _couponBtn.MinimumSize = new Size(TouchMetrics.MinTarget, 44);
        _couponBtn.Dock = DockStyle.Fill;
        _couponBtn.Margin = new Padding(5, 0, 0, 0);
        _couponBtn.Font = XonitTheme.SmallBoldFont;
        _couponBtn.Click += (_, _) => { OpenCouponDialog(); FocusScanBox(); };
        metaRow.Controls.Add(_customerBtn, 0, 0);
        metaRow.Controls.Add(_couponBtn, 1, 0);

        // Bottom checkout block with clear 10px breathing gaps between every group
        var checkoutFooter = new Panel { Dock = DockStyle.Bottom, Height = 316, BackColor = XonitTheme.Surface };

        // Rounded, bordered totals card
        var totalsPanel = new Panel { Dock = DockStyle.Top, Height = 112, BackColor = XonitTheme.Surface, Padding = new Padding(14, 10, 14, 10) };
        totalsPanel.Paint += (_, pe) =>
        {
            pe.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new Rectangle(1, 1, totalsPanel.Width - 3, totalsPanel.Height - 3);
            using var path = TouchDrawing.CreateRoundedRect(r, 10);
            using (var b = new SolidBrush(XonitTheme.PrimarySoft)) pe.Graphics.FillPath(b, path);
            using (var p = new Pen(ColorTranslator.FromHtml("#BFDBFE"), 1f)) pe.Graphics.DrawPath(p, path);
            using var div = new Pen(ColorTranslator.FromHtml("#BFDBFE"), 1f);
            pe.Graphics.DrawLine(div, 14, totalsPanel.Height - 48, totalsPanel.Width - 14, totalsPanel.Height - 48);
        };
        var subRow = new Panel { Dock = DockStyle.Top, Height = 20, BackColor = Color.Transparent };
        subRow.Controls.Add(new Label { Text = "Subtotal", Dock = DockStyle.Left, Width = 90, Font = XonitTheme.SmallFont, ForeColor = XonitTheme.TextSecondary, BackColor = Color.Transparent });
        _subtotalLabel = new Label { Text = "Rs. 0.00", Dock = DockStyle.Right, Width = 140, Font = XonitTheme.SmallBoldFont, ForeColor = XonitTheme.TextPrimary, TextAlign = ContentAlignment.MiddleRight, BackColor = Color.Transparent };
        subRow.Controls.Add(_subtotalLabel);

        var discRow = new Panel { Dock = DockStyle.Top, Height = 20, BackColor = Color.Transparent };
        discRow.Controls.Add(new Label { Text = "Discounts", Dock = DockStyle.Left, Width = 90, Font = XonitTheme.SmallFont, ForeColor = XonitTheme.TextSecondary, BackColor = Color.Transparent });
        _discountLabel = new Label { Text = "Rs. 0.00", Dock = DockStyle.Right, Width = 140, Font = XonitTheme.SmallBoldFont, ForeColor = XonitTheme.Warning, TextAlign = ContentAlignment.MiddleRight, BackColor = Color.Transparent };
        discRow.Controls.Add(_discountLabel);

        _promoLabel = new Label { Text = string.Empty, Dock = DockStyle.Top, Height = 16, Font = new Font("Segoe UI", 8f, FontStyle.Bold), ForeColor = XonitTheme.SuccessText, AutoEllipsis = true, BackColor = Color.Transparent };

        var grandRow = new Panel { Dock = DockStyle.Bottom, Height = 36, BackColor = Color.Transparent };
        grandRow.Controls.Add(new Label { Text = "TOTAL", Dock = DockStyle.Left, Width = 78, Font = XonitTheme.SmallBoldFont, ForeColor = XonitTheme.TextSecondary, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent });
        _totalLabel = new Label { Text = "Rs. 0.00", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 21f, FontStyle.Bold), ForeColor = XonitTheme.Primary, TextAlign = ContentAlignment.MiddleRight, BackColor = Color.Transparent };
        grandRow.Controls.Add(_totalLabel);

        totalsPanel.Controls.Add(grandRow);
        totalsPanel.Controls.Add(_promoLabel);
        totalsPanel.Controls.Add(discRow);
        totalsPanel.Controls.Add(subRow);

        // Quick action row (Discount / Price / Held / Void)
        var toolsTable = new TableLayoutPanel { Dock = DockStyle.Top, Height = 48, ColumnCount = 4, RowCount = 1, Padding = Padding.Empty };
        for (var i = 0; i < 4; i++) toolsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));

        var discBtn = TouchButton.Secondary("Discount", 44);
        discBtn.MinimumSize = new Size(44, 44);
        discBtn.Font = XonitTheme.SmallBoldFont;
        discBtn.Dock = DockStyle.Fill;
        discBtn.Margin = new Padding(0, 0, 4, 0);
        discBtn.Click += async (_, _) => { await OpenDiscountDialogAsync(); FocusScanBox(); };

        var overrideBtn = TouchButton.Secondary("Price", 44);
        overrideBtn.MinimumSize = new Size(44, 44);
        overrideBtn.Font = XonitTheme.SmallBoldFont;
        overrideBtn.Dock = DockStyle.Fill;
        overrideBtn.Margin = new Padding(3, 0, 4, 0);
        overrideBtn.Click += async (_, _) => { await OpenPriceOverrideDialogAsync(); FocusScanBox(); };

        var heldBtn = TouchButton.Secondary("Held", 44);
        heldBtn.MinimumSize = new Size(44, 44);
        heldBtn.Font = XonitTheme.SmallBoldFont;
        heldBtn.Dock = DockStyle.Fill;
        heldBtn.Margin = new Padding(3, 0, 4, 0);
        heldBtn.Click += async (_, _) => { await OpenHeldCartsDialogAsync(); FocusScanBox(); };

        var voidBtn = TouchButton.Danger("Void", 44);
        voidBtn.MinimumSize = new Size(44, 44);
        voidBtn.Font = XonitTheme.SmallBoldFont;
        voidBtn.Dock = DockStyle.Fill;
        voidBtn.Margin = new Padding(3, 0, 0, 0);
        voidBtn.Click += async (_, _) => { await OpenVoidSaleDialogAsync(); FocusScanBox(); };

        toolsTable.Controls.Add(discBtn, 0, 0);
        toolsTable.Controls.Add(overrideBtn, 1, 0);
        toolsTable.Controls.Add(heldBtn, 2, 0);
        toolsTable.Controls.Add(voidBtn, 3, 0);

        // Primary CHARGE button (68px tall, high-contrast emerald green)
        var chargeHost = new Panel { Dock = DockStyle.Top, Height = 68, BackColor = XonitTheme.Surface };
        _chargeBtn = TouchButton.Success("CHARGE  Rs. 0.00", 68);
        _chargeBtn.Dock = DockStyle.Fill;
        _chargeBtn.Font = new Font("Segoe UI", 14.5f, FontStyle.Bold);
        _chargeBtn.Click += async (_, _) => { await OpenPaymentCheckoutAsync(); FocusScanBox(); };
        chargeHost.Controls.Add(_chargeBtn);

        // Hold / Clear side-by-side (50px tall)
        var bottomActions = new TableLayoutPanel { Dock = DockStyle.Top, Height = 50, ColumnCount = 2, RowCount = 1, Padding = Padding.Empty };
        bottomActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        bottomActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        var holdBtn = TouchButton.Warning("HOLD SALE", 50);
        holdBtn.Dock = DockStyle.Fill;
        holdBtn.Margin = new Padding(0, 0, 5, 0);
        holdBtn.Click += async (_, _) => { await HoldCartAsync(); FocusScanBox(); };

        var clearBtn = TouchButton.Danger("CLEAR", 50);
        clearBtn.Dock = DockStyle.Fill;
        clearBtn.Margin = new Padding(5, 0, 0, 0);
        clearBtn.Click += (_, _) => ClearCartWithConfirm();

        bottomActions.Controls.Add(holdBtn, 0, 0);
        bottomActions.Controls.Add(clearBtn, 1, 0);

        checkoutFooter.Controls.Add(bottomActions);
        checkoutFooter.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        checkoutFooter.Controls.Add(chargeHost);
        checkoutFooter.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        checkoutFooter.Controls.Add(toolsTable);
        checkoutFooter.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        checkoutFooter.Controls.Add(totalsPanel);

        // Scrollable touch cart line list inside a subtle bordered frame
        var cartFrame = new Panel { Dock = DockStyle.Fill, BackColor = XonitTheme.Background, Padding = new Padding(1) };
        cartFrame.Paint += (_, pe) =>
        {
            using var pen = new Pen(XonitTheme.Border, 1f);
            pe.Graphics.DrawRectangle(pen, 0, 0, cartFrame.Width - 1, cartFrame.Height - 1);
        };
        _cartListPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = XonitTheme.Background,
            Padding = new Padding(6)
        };
        XonitTheme.EnableDoubleBuffering(_cartListPanel);
        _cartListPanel.Resize += (_, _) => ResizeCartItems();
        cartFrame.Controls.Add(_cartListPanel);

        rightPanel.Controls.Add(cartFrame);
        rightPanel.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 12 });
        rightPanel.Controls.Add(checkoutFooter);
        rightPanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        rightPanel.Controls.Add(metaRow);
        rightPanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        rightPanel.Controls.Add(cartHeader);

        // ============================================================
        // LEFT / MAIN PRODUCT BROWSING & SCAN AREA
        // ============================================================
        var leftPanel = new Panel { Dock = DockStyle.Fill, BackColor = XonitTheme.Background };

        // Top search & barcode scan bar (68px tall, balanced rounded badges)
        var topBar = XonitTheme.CreateCard(new Padding(10));
        topBar.Dock = DockStyle.Top;
        topBar.Height = 68;

        var readyHost = new Panel { Dock = DockStyle.Left, Width = 86, BackColor = XonitTheme.Surface };
        var readyBadge = new Panel { Location = new Point(0, 6), Size = new Size(82, 36), BackColor = XonitTheme.Surface };
        readyBadge.Paint += (_, pe) =>
        {
            pe.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, readyBadge.Width - 1, readyBadge.Height - 1);
            using var path = TouchDrawing.CreateRoundedRect(r, 8);
            using (var b = new SolidBrush(XonitTheme.SuccessSoft)) pe.Graphics.FillPath(b, path);
            using (var p = new Pen(ColorTranslator.FromHtml("#86EFAC"), 1f)) pe.Graphics.DrawPath(p, path);
            using (var dot = new SolidBrush(XonitTheme.Success)) pe.Graphics.FillEllipse(dot, 12, 13, 9, 9);
            TextRenderer.DrawText(pe.Graphics, "READY", new Font("Segoe UI", 8.25f, FontStyle.Bold),
                new Rectangle(22, 0, readyBadge.Width - 26, readyBadge.Height), XonitTheme.SuccessText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        };
        readyHost.Controls.Add(readyBadge);

        _scanQtyBtn = TouchButton.Secondary("×1", 48);
        _scanQtyBtn.Dock = DockStyle.Left;
        _scanQtyBtn.Width = 58;
        _scanQtyBtn.FillColor = XonitTheme.PrimarySoft;
        _scanQtyBtn.TextColor = XonitTheme.Primary;
        _scanQtyBtn.BorderColor = XonitTheme.Primary;
        _scanQtyBtn.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        _scanQtyBtn.Click += (_, _) => { OpenScanQtyPad(); FocusScanBox(); };

        // Scan box + embedded crisp KB button
        var scanHost = new Panel { Dock = DockStyle.Fill, BackColor = XonitTheme.Surface, Padding = new Padding(12, 0, 2, 0) };
        scanHost.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var isFocused = _scanBox?.Focused == true;
            using var path = TouchDrawing.CreateRoundedRect(new Rectangle(0, 0, scanHost.Width - 1, scanHost.Height - 1), 8);
            using var pen = new Pen(isFocused ? XonitTheme.Primary : XonitTheme.BorderStrong, isFocused ? 2f : 1f);
            e.Graphics.DrawPath(pen, path);
        };
        _scanBox = new TextBox
        {
            PlaceholderText = "Scan barcode or tap to search products...",
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 12f),
            Dock = DockStyle.Fill,
            BackColor = XonitTheme.Surface,
            ForeColor = XonitTheme.TextPrimary
        };
        _scanBox.GotFocus += (_, _) => scanHost.Invalidate();
        _scanBox.LostFocus += (_, _) => scanHost.Invalidate();
        var scanTextWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 12, 6, 0), BackColor = XonitTheme.Surface };
        scanTextWrap.Controls.Add(_scanBox);

        var kbBtn = TouchButton.Secondary("KB", 42);
        kbBtn.MinimumSize = new Size(TouchMetrics.MinTarget, 40);
        kbBtn.Dock = DockStyle.Right;
        kbBtn.Width = 54;
        kbBtn.Margin = new Padding(2);
        kbBtn.FillColor = XonitTheme.SurfaceMuted;
        kbBtn.BorderColor = Color.Transparent;
        kbBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        kbBtn.Click += async (_, _) =>
        {
            using var kb = new TouchKeyboardDialog("Search Product Name / SKU", _scanBox.Text);
            if (kb.ShowDialog(this) == DialogResult.OK)
            {
                _scanBox.Text = kb.ValueText;
                _scanBox.SelectionStart = _scanBox.TextLength;
                await ExecuteLiveSearchAsync();
            }
            FocusScanBox();
        };
        scanHost.Controls.Add(scanTextWrap);
        scanHost.Controls.Add(kbBtn);

        var addBtn = TouchButton.Primary("Add", 48);
        addBtn.Dock = DockStyle.Right;
        addBtn.Width = 72;
        addBtn.Click += async (_, _) => { await HandleScanOrSearchAsync(); FocusScanBox(); };

        _shiftBtn = TouchButton.Secondary("Shift", 48);
        _shiftBtn.Dock = DockStyle.Right;
        _shiftBtn.Width = 88;
        _shiftBtn.Font = XonitTheme.SmallBoldFont;
        _shiftBtn.Click += async (_, _) => { await OpenShiftDialogAsync(); FocusScanBox(); };

        var reprintBtn = TouchButton.Secondary("Reprint", 48);
        reprintBtn.Dock = DockStyle.Right;
        reprintBtn.Width = 82;
        reprintBtn.Font = XonitTheme.SmallBoldFont;
        reprintBtn.Click += (_, _) => { OpenReprintDialog(); FocusScanBox(); };

        _lowStockBtn = TouchButton.Secondary("Stock OK", 48);
        _lowStockBtn.Dock = DockStyle.Right;
        _lowStockBtn.Width = 104;
        _lowStockBtn.Font = XonitTheme.SmallBoldFont;
        _lowStockBtn.Click += async (_, _) => { await OpenLowStockPopupAsync(); FocusScanBox(); };
        new ToolTip().SetToolTip(_lowStockBtn, "View Low Stock & Out of Stock Alerts");

        var dispBtn = TouchButton.Secondary("Display", 48);
        dispBtn.Dock = DockStyle.Right;
        dispBtn.Width = 76;
        dispBtn.Font = XonitTheme.SmallBoldFont;
        dispBtn.Click += async (_, _) => { await ToggleCustomerDisplayAsync(); FocusScanBox(); };

        topBar.Controls.Add(scanHost);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 8 });
        topBar.Controls.Add(_scanQtyBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 8 });
        topBar.Controls.Add(readyHost);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        topBar.Controls.Add(addBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        topBar.Controls.Add(_shiftBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        topBar.Controls.Add(reprintBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        topBar.Controls.Add(dispBtn);
        topBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        topBar.Controls.Add(_lowStockBtn);

        // Live type-to-search dropdown
        _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 130 };
        _searchDebounceTimer.Tick += async (_, _) => { _searchDebounceTimer.Stop(); await ExecuteLiveSearchAsync(); };
        _searchDropdownPanel = new Panel { Visible = false, BackColor = XonitTheme.Surface, BorderStyle = BorderStyle.FixedSingle, Size = new Size(560, 260) };
        _searchListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 10f),
            ItemHeight = 40,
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
        _searchDropdownPanel.Controls.Add(_searchListBox);

        _scanBox.TextChanged += (_, _) => OnScanBoxTextChanged();
        _scanBox.KeyDown += async (_, e) => await HandleScanBoxKeyDownAsync(e);
        _scanBox.Leave += (_, _) =>
        {
            BeginInvoke(() =>
            {
                if (!_searchListBox.Focused && !_searchDropdownPanel.Bounds.Contains(PointToClient(Cursor.Position)))
                    HideSearchDropdown();
            });
        };

        // Category pills strip (WRAPS cleanly — ZERO horizontal clipping or overflow!)
        _categoryBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 52,
            WrapContents = true,
            AutoScroll = false,
            BackColor = XonitTheme.Background,
            Padding = new Padding(0)
        };
        XonitTheme.EnableDoubleBuffering(_categoryBar);
        _categoryBar.Resize += (_, _) => UpdateCategoryBarHeight();

        // Product cards grid
        _productGrid = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            WrapContents = true,
            BackColor = XonitTheme.Background,
            Padding = new Padding(0, 2, 0, 2)
        };
        XonitTheme.EnableDoubleBuffering(_productGrid);
        _productGrid.Click += (_, _) => FocusScanBox();

        // Pagination footer inside a crisp bordered card
        var pager = XonitTheme.CreateCard(new Padding(10, 6, 10, 6));
        pager.Dock = DockStyle.Bottom;
        pager.Height = 60;
        _prevPageBtn = TouchButton.Secondary("‹ Previous", 46);
        _prevPageBtn.Dock = DockStyle.Left;
        _prevPageBtn.Width = 140;
        _prevPageBtn.Click += async (_, _) => { if (_catalogPage > 1) { _catalogPage--; await LoadCatalogProductsAsync(); } FocusScanBox(); };

        _nextPageBtn = TouchButton.Secondary("Next ›", 46);
        _nextPageBtn.Dock = DockStyle.Right;
        _nextPageBtn.Width = 140;
        _nextPageBtn.Click += async (_, _) => { if (_catalogPage < _catalogTotalPages) { _catalogPage++; await LoadCatalogProductsAsync(); } FocusScanBox(); };

        _catalogPageLabel = new Label
        {
            Text = "Page 1 of 1",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = XonitTheme.BodyBoldFont,
            ForeColor = XonitTheme.TextSecondary
        };
        pager.Controls.Add(_catalogPageLabel);
        pager.Controls.Add(_prevPageBtn);
        pager.Controls.Add(_nextPageBtn);

        leftPanel.Controls.Add(_productGrid);
        leftPanel.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 10, BackColor = XonitTheme.Background });
        leftPanel.Controls.Add(pager);
        leftPanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6, BackColor = XonitTheme.Background });
        leftPanel.Controls.Add(_categoryBar);
        leftPanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12, BackColor = XonitTheme.Background });
        leftPanel.Controls.Add(topBar);

        // Assemble root POS layout (bottomBar spans FULL width with 12px gap above it!)
        Controls.Add(leftPanel);
        Controls.Add(new Panel { Dock = DockStyle.Right, Width = 14, BackColor = XonitTheme.Background });
        Controls.Add(rightPanel);
        Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 12, BackColor = XonitTheme.Background });
        Controls.Add(bottomBar);
        Controls.Add(_searchDropdownPanel);
        _searchDropdownPanel.BringToFront();

        Click += (_, _) => FocusScanBox();
        Resize += (_, _) => { if (_searchDropdownPanel.Visible) PositionSearchDropdown(); ResizeCartItems(); };

        Load += async (_, _) =>
        {
            await RefreshShiftStatusAsync();
            await LoadActivePromotionsAsync();
            await LoadCategoriesAsync();
            await LoadCatalogProductsAsync();
            await RefreshLowStockBadgeAsync();
            await RefreshLowStockBadgeAsync();
            await TryRecoverUnfinishedCartAsync();
            RefreshCart();
            if (string.Equals(await _services.Settings.GetValueAsync("display.auto_open"), "true", StringComparison.OrdinalIgnoreCase))
                await ToggleCustomerDisplayAsync(openOnly: true);
            FocusScanBox();
        };
        Disposed += (_, _) =>
        {
            _searchDebounceTimer.Dispose();
            if (_customerDisplay is not null && !_customerDisplay.IsDisposed)
                _customerDisplay.Close();
        };
    }

    // ============================================================
    // PUBLIC SCANNER & SHORTCUT HOOKS (called by MainForm)
    // ============================================================
    public void FocusScanBox()
    {
        if (IsDisposed || !Visible) return;
        if (_scanBox.CanFocus) _scanBox.Focus();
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
            case Keys.F3: await OpenDiscountDialogAsync(); FocusScanBox(); return true;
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
            case Keys.Delete when !_scanBox.Focused:
                RemoveSelectedLine();
                FocusScanBox();
                return true;
            default: return false;
        }
    }

    // ============================================================
    // PRODUCT CATALOG & CATEGORY BROWSING
    // ============================================================
    private async Task LoadCategoriesAsync()
    {
        try
        {
            var categories = await _services.ProductService.GetCategoriesAsync();
            _categoryBar.SuspendLayout();
            _categoryBar.Controls.Clear();

            var allTile = new TouchCategoryTile("All Items", null, 114) { IsSelected = !_activeCategoryId.HasValue };
            allTile.Click += async (_, _) => await SelectCategoryAsync(null);
            _categoryBar.Controls.Add(allTile);

            using var catFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            foreach (var c in categories)
            {
                var measured = TextRenderer.MeasureText(c.Name, catFont, Size.Empty, TextFormatFlags.NoPrefix);
                var pillW = Math.Clamp(measured.Width + 32, 96, 220);
                var tile = new TouchCategoryTile(c.Name, c.CategoryId, pillW)
                {
                    IsSelected = _activeCategoryId == c.CategoryId
                };
                var catId = c.CategoryId;
                tile.Click += async (_, _) => await SelectCategoryAsync(catId);
                _categoryBar.Controls.Add(tile);
            }
            _categoryBar.ResumeLayout();
            UpdateCategoryBarHeight();
        }
        catch (Exception ex)
        {
            _services.Logger.Warning(ex, "Unable to load POS categories.");
        }
    }

    private void UpdateCategoryBarHeight()
    {
        if (_categoryBar.Controls.Count == 0) return;
        var availW = Math.Max(200, _categoryBar.ClientSize.Width);
        int x = 0, rows = 1;
        foreach (Control c in _categoryBar.Controls)
        {
            var needed = c.Width + c.Margin.Horizontal;
            if (x > 0 && x + needed > availW)
            {
                rows++;
                x = needed;
            }
            else
            {
                x += needed;
            }
        }
        var targetH = Math.Min(164, rows * 52 + 2);
        _categoryBar.AutoScroll = rows * 52 > 164;
        if (_categoryBar.Height != targetH)
            _categoryBar.Height = targetH;
    }

    private async Task SelectCategoryAsync(long? categoryId)
    {
        _activeCategoryId = categoryId;
        _catalogPage = 1;
        foreach (Control c in _categoryBar.Controls)
            if (c is TouchCategoryTile t) t.IsSelected = t.CategoryId == categoryId;
        await LoadCatalogProductsAsync();
        FocusScanBox();
    }

    private async Task LoadCatalogProductsAsync()
    {
        try
        {
            var page = await _services.ProductService.SearchAsync(new ProductSearchQuery
            {
                CategoryId = _activeCategoryId,
                Page = _catalogPage,
                PageSize = CatalogPageSize
            });
            _catalogTotalPages = Math.Max(1, page.TotalPages);
            _catalogPageLabel.Text = $"Page {page.Page} of {_catalogTotalPages} ({page.TotalCount} products)";
            _prevPageBtn.Enabled = _catalogPage > 1;
            _nextPageBtn.Enabled = _catalogPage < _catalogTotalPages;

            _productGrid.SuspendLayout();
            _productGrid.Controls.Clear();
            foreach (var p in page.Items)
            {
                var card = new TouchProductCard(p);
                var captured = p;
                card.Click += async (_, _) =>
                {
                    await AddProductToCartAsync(captured);
                    FocusScanBox();
                };
                _productGrid.Controls.Add(card);
            }
            _productGrid.ResumeLayout();
        }
        catch (Exception ex)
        {
            _services.Logger.Warning(ex, "Unable to load POS product tiles.");
        }
    }

    // ============================================================
    // LIVE TYPE-TO-SEARCH DROPDOWN
    // ============================================================
    private void OnScanBoxTextChanged()
    {
        if (_suppressSearchTextChanged) return;
        if (_scanBox.Text.Trim().Length == 0)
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
        if (query.Length == 0) { HideSearchDropdown(); return; }

        var effectiveQuery = query;
        var analysis = BarcodeIntelligenceEngine.Analyze(query);
        if (!string.IsNullOrEmpty(analysis.LookupBarcode) && analysis.Format is BarcodeFormat.Gs1128 or BarcodeFormat.Gtin14)
            effectiveQuery = analysis.LookupBarcode;

        var version = ++_searchRequestVersion;
        try
        {
            var page = await _services.ProductService.SearchAsync(new ProductSearchQuery { SearchText = effectiveQuery, Page = 1, PageSize = 10 });
            if (version != _searchRequestVersion || IsDisposed) return;

            _searchResults = page.Items;
            _searchListBox.BeginUpdate();
            _searchListBox.Items.Clear();
            foreach (var p in _searchResults) _searchListBox.Items.Add(p);
            if (_searchListBox.Items.Count > 0) _searchListBox.SelectedIndex = 0;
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
            _services.Logger.Warning(ex, "Live POS search failed.");
        }
    }

    private void PositionSearchDropdown()
    {
        var screenPos = _scanBox.PointToScreen(new Point(-10, _scanBox.Height + 14));
        var clientPos = PointToClient(screenPos);
        var width = Math.Max(_scanBox.Width + 64, 480);
        var height = Math.Clamp(_searchResults.Count, 1, 6) * _searchListBox.ItemHeight + 4;
        _searchDropdownPanel.SetBounds(clientPos.X, clientPos.Y, width, height);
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
        using (var bgBrush = new SolidBrush(selected ? XonitTheme.PrimarySoft : XonitTheme.Surface))
            e.Graphics.FillRectangle(bgBrush, e.Bounds);

        var priceText = Money.Format(p.SellingPriceMinor);
        var metaText = $"{p.Sku} · {p.PrimaryBarcode ?? "No barcode"} · Stock {Quantity.Format(p.AvailableStockMilli)} {p.UnitCode}";
        using var nameBrush = new SolidBrush(selected ? XonitTheme.Primary : XonitTheme.TextPrimary);
        using var metaBrush = new SolidBrush(p.AvailableStockMilli <= 0 ? XonitTheme.Danger : XonitTheme.TextSecondary);
        using var priceBrush = new SolidBrush(XonitTheme.DarkNavy);
        using var sepPen = new Pen(XonitTheme.Border);
        using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };

        var priceWidth = e.Graphics.MeasureString(priceText, XonitTheme.BodyBoldFont).Width;
        var textWidth = Math.Max(80, e.Bounds.Width - (int)priceWidth - 26);
        e.Graphics.DrawString(p.ProductName, XonitTheme.BodyBoldFont, nameBrush, new Rectangle(e.Bounds.X + 10, e.Bounds.Y + 2, textWidth, 20), fmt);
        e.Graphics.DrawString(metaText, XonitTheme.SmallFont, metaBrush, new Rectangle(e.Bounds.X + 10, e.Bounds.Y + 20, textWidth, 16), fmt);
        e.Graphics.DrawString(priceText, XonitTheme.BodyBoldFont, priceBrush, e.Bounds.Right - priceWidth - 10, e.Bounds.Y + 10);
        e.Graphics.DrawLine(sepPen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
    }

    // ============================================================
    // CART OPERATIONS & TOUCH DIALOGS
    // ============================================================
    private async Task HandleScanOrSearchAsync()
    {
        var input = _scanBox.Text.Trim();
        if (string.IsNullOrEmpty(input)) return;

        var rules = await _services.BarcodeRules.GetAllAsync(activeOnly: true);
        var scan = BarcodeEngine.Parse(input, rules);
        if (!scan.IsValid) { _statusLabel.Text = $"Invalid barcode: {scan.Error}"; return; }

        // 1. Exact barcode match ALWAYS wins (hardware scanner reliability)
        var product = await _services.ProductService.LookupByBarcodeAsync(scan.LookupCode);
        if (product is not null)
        {
            await AddProductToCartAsync(product, scan);
            HideSearchDropdown();
            return;
        }

        // 2. Highlighted dropdown selection
        if (_searchDropdownPanel.Visible && _searchListBox.SelectedIndex >= 0 && _searchListBox.SelectedIndex < _searchResults.Count)
        {
            await AddProductToCartAsync(_searchResults[_searchListBox.SelectedIndex], scan);
            HideSearchDropdown();
            return;
        }

        // 3. First search result fallback
        var page = await _services.ProductService.SearchAsync(new ProductSearchQuery { SearchText = scan.LookupCode, PageSize = 5 });
        product = page.Items.FirstOrDefault();
        if (product is null)
        {
            _statusLabel.Text = $"No product found for '{input}'.";
            _scanBox.SelectAll();
            return;
        }

        await AddProductToCartAsync(product, scan);
        HideSearchDropdown();
    }

    private async Task AddProductToCartAsync(Product product, BarcodeScanResult? scan = null)
    {
        // Always check live sellable stock so 0-stock (or all-expired) items can never be added to cart
        var availableMilli = await _services.Inventory.GetSellableStockMilliAsync(product.ProductId, DateTime.Today);
        product.AvailableStockMilli = availableMilli;

        if (availableMilli <= 0)
        {
            _suppressSearchTextChanged = true;
            _scanBox.Clear();
            _suppressSearchTextChanged = false;
            _pendingScanQty = 1m;
            _scanQtyBtn.Text = "×1";
            HideSearchDropdown();
            _statusLabel.Text = $"Cannot add '{product.ProductName}' — Out of stock (0 {product.UnitCode}).";
            ShowZeroStockDialog(product);
            FocusScanBox();
            return;
        }

        var qtyMilli = scan?.EmbeddedQuantityMilli ?? Quantity.ToMilliUnits(Math.Max(0.001m, _pendingScanQty));
        var existingQty = _cart.Lines.FirstOrDefault(l => l.ProductId == product.ProductId)?.QuantityMilli ?? 0L;
        if (existingQty + qtyMilli > availableMilli)
        {
            _suppressSearchTextChanged = true;
            _scanBox.Clear();
            _suppressSearchTextChanged = false;
            _pendingScanQty = 1m;
            _scanQtyBtn.Text = "×1";
            HideSearchDropdown();
            _statusLabel.Text = $"Only {Quantity.Format(availableMilli)} {product.UnitCode} available for '{product.ProductName}'.";
            ShowInsufficientStockDialog(product.ProductName, product.Sku, product.UnitCode ?? "PCS", availableMilli, existingQty + qtyMilli);
            FocusScanBox();
            return;
        }

        _productCategories[product.ProductId] = product.CategoryId;
        _cart.AddProduct(product, qtyMilli);
        if (scan?.EmbeddedPriceMinor.HasValue == true && product.SellingPriceMinor > 0)
            _cart.OverrideUnitPrice(product.ProductId, scan.EmbeddedPriceMinor.Value);

        _selectedProductId = product.ProductId;
        _suppressSearchTextChanged = true;
        _scanBox.Clear();
        _suppressSearchTextChanged = false;
        _pendingScanQty = 1m;
        _scanQtyBtn.Text = "×1";

        SaveRecoverySnapshot();
        RefreshCart(lastItemText: $"{product.ProductName} ({Quantity.Format(qtyMilli)} {product.UnitCode})");
        _statusLabel.Text = $"Added '{product.ProductName}' × {Quantity.Format(qtyMilli)} — {Money.Format(product.SellingPriceMinor)}";
    }

    private void ShowInsufficientStockDialog(string productName, string sku, string unitCode, long availableMilli, long requestedMilli)
    {
        using var dlg = TouchDialog.Create("Insufficient Stock", 440, 270);
        var banner = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = XonitTheme.Warning };
        banner.Controls.Add(new Label
        {
            Text = "INSUFFICIENT STOCK",
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter
        });

        var nameLbl = new Label { Text = productName, Location = new Point(24, 72), Size = new Size(392, 30), Font = new Font("Segoe UI", 12f, FontStyle.Bold), ForeColor = XonitTheme.DarkNavy, AutoEllipsis = true };
        var detailLbl = new Label
        {
            Text = $"SKU: {sku}\nAvailable: {Quantity.Format(availableMilli)} {unitCode}   ·   Requested: {Quantity.Format(requestedMilli)} {unitCode}",
            Location = new Point(24, 108),
            Size = new Size(392, 48),
            Font = XonitTheme.BodyBoldFont,
            ForeColor = XonitTheme.Warning
        };

        var okBtn = TouchButton.Warning("OK", TouchMetrics.DialogButtonHeight);
        okBtn.Location = new Point(24, 190);
        okBtn.Size = new Size(392, TouchMetrics.DialogButtonHeight);
        okBtn.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
        okBtn.DialogResult = DialogResult.OK;

        dlg.Controls.AddRange(new Control[] { nameLbl, detailLbl, okBtn, banner });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = okBtn;
        dlg.ShowDialog(this);
    }

    private void ShowZeroStockDialog(Product product)
    {
        using var dlg = TouchDialog.Create("Out of Stock (0 Stock)", 440, 290);
        var banner = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = XonitTheme.Danger };
        banner.Controls.Add(new Label
        {
            Text = "OUT OF STOCK — CANNOT ADD",
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter
        });

        var nameLbl = new Label
        {
            Text = product.ProductName,
            Location = new Point(24, 76),
            Size = new Size(392, 34),
            Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
            ForeColor = XonitTheme.DarkNavy,
            AutoEllipsis = true
        };
        var detailLbl = new Label
        {
            Text = $"SKU: {product.Sku}   ·   Barcode: {product.PrimaryBarcode ?? "-"}\nAvailable Stock: 0 {product.UnitCode}",
            Location = new Point(24, 114),
            Size = new Size(392, 46),
            Font = XonitTheme.BodyBoldFont,
            ForeColor = XonitTheme.Danger
        };
        var hintLbl = new Label
        {
            Text = "Receive stock in Inventory or add stock via Products before selling.",
            Location = new Point(24, 164),
            Size = new Size(392, 32),
            Font = XonitTheme.SmallFont,
            ForeColor = XonitTheme.TextSecondary
        };

        var okBtn = TouchButton.Danger("OK", TouchMetrics.DialogButtonHeight);
        okBtn.Location = new Point(24, 210);
        okBtn.Size = new Size(392, TouchMetrics.DialogButtonHeight);
        okBtn.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
        okBtn.DialogResult = DialogResult.OK;

        dlg.Controls.AddRange(new Control[] { nameLbl, detailLbl, hintLbl, okBtn, banner });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = okBtn;
        dlg.ShowDialog(this);
    }

    private CartLine? GetSelectedLine()
    {
        if (_selectedProductId.HasValue)
        {
            var found = _cart.Lines.FirstOrDefault(l => l.ProductId == _selectedProductId.Value);
            if (found is not null) return found;
        }
        return _cart.Lines.LastOrDefault();
    }

    private void AdjustSelectedLineQuantity(long deltaMilli)
    {
        var line = GetSelectedLine();
        if (line is null) return;
        AdjustLineQuantity(line.ProductId, deltaMilli);
        FocusScanBox();
    }

    private async void AdjustLineQuantity(long productId, long deltaMilli)
    {
        var line = _cart.Lines.FirstOrDefault(l => l.ProductId == productId);
        if (line is null) return;
        var next = Math.Max(0L, line.QuantityMilli + deltaMilli);
        if (deltaMilli > 0)
        {
            var available = await _services.Inventory.GetSellableStockMilliAsync(productId, DateTime.Today);
            if (next > available)
            {
                ShowInsufficientStockDialog(line.ProductName, line.Sku, line.UnitCode, available, next);
                return;
            }
        }
        _cart.UpdateQuantity(productId, next);
        if (next == 0 && _selectedProductId == productId) _selectedProductId = null;
        SaveRecoverySnapshot();
        RefreshCart(lastItemText: next > 0 ? $"{line.ProductName} × {Quantity.Format(next)}" : $"Removed {line.ProductName}");
        _statusLabel.Text = next > 0 ? $"'{line.ProductName}' qty: {Quantity.Format(next)} {line.UnitCode}" : $"Removed '{line.ProductName}'";
    }

    private void OpenScanQtyPad()
    {
        using var pad = new TouchNumericDialog("Next Scan / Tap Quantity", _pendingScanQty.ToString("0.###"), allowDecimal: true);
        if (pad.ShowDialog(this) != DialogResult.OK) return;
        if (decimal.TryParse(pad.ValueText, out var q) && q > 0)
        {
            _pendingScanQty = q;
            _scanQtyBtn.Text = $"×{q:0.##}";
        }
    }

    private async void OpenQuantityDialog(long? specificProductId = null)
    {
        var line = specificProductId.HasValue
            ? _cart.Lines.FirstOrDefault(l => l.ProductId == specificProductId.Value)
            : GetSelectedLine();
        if (line is null) return;

        using var pad = new TouchNumericDialog($"Qty — {line.ProductName} ({line.UnitCode})", Quantity.FromMilliUnits(line.QuantityMilli).ToString("0.###"), allowDecimal: true);
        if (pad.ShowDialog(this) != DialogResult.OK) return;
        if (decimal.TryParse(pad.ValueText, out var q) && q >= 0)
        {
            var newMilli = Quantity.ToMilliUnits(q);
            if (newMilli > line.QuantityMilli)
            {
                var available = await _services.Inventory.GetSellableStockMilliAsync(line.ProductId, DateTime.Today);
                if (newMilli > available)
                {
                    ShowInsufficientStockDialog(line.ProductName, line.Sku, line.UnitCode, available, newMilli);
                    return;
                }
            }
            _cart.UpdateQuantity(line.ProductId, newMilli);
            SaveRecoverySnapshot();
            RefreshCart(lastItemText: $"{line.ProductName} × {q:0.###}");
        }
    }

    private void OpenCouponDialog()
    {
        using var kb = new TouchKeyboardDialog("Enter Coupon Code", _couponCode);
        if (kb.ShowDialog(this) != DialogResult.OK) return;
        _couponCode = kb.ValueText.Trim();
        _couponBtn.Text = string.IsNullOrEmpty(_couponCode) ? "Coupon" : _couponCode;
        RefreshCart();
    }

    private void RemoveSelectedLine()
    {
        var line = GetSelectedLine();
        if (line is null) return;
        _cart.RemoveProduct(line.ProductId);
        if (_selectedProductId == line.ProductId) _selectedProductId = null;
        SaveRecoverySnapshot();
        RefreshCart();
    }

    private void ClearCartWithConfirm()
    {
        if (_cart.Lines.Count == 0) { FocusScanBox(); return; }
        if (MessageBox.Show("Clear all items in this sale?", "Clear Cart", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
        {
            _cart.Clear();
            _productCategories.Clear();
            _couponCode = string.Empty;
            _couponBtn.Text = "Coupon";
            _selectedCustomer = null;
            _selectedProductId = null;
            UpdateCustomerButton();
            SaveRecoverySnapshot();
            RefreshCart();
        }
        FocusScanBox();
    }

    private void ResizeCartItems()
    {
        var targetW = Math.Max(220, _cartListPanel.ClientSize.Width - 10);
        foreach (Control c in _cartListPanel.Controls)
            c.Width = targetW;
    }

    private void RefreshCart(string? lastItemText = null)
    {
        _cartListPanel.SuspendLayout();
        _cartListPanel.Controls.Clear();
        var itemW = Math.Max(220, _cartListPanel.ClientSize.Width - 10);

        if (_cart.Lines.Count == 0)
        {
            _cartListPanel.Controls.Add(new Label
            {
                Text = "\n\nClick a product card\nor scan a barcode\nto begin a sale",
                Width = itemW,
                Height = 160,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 11f, FontStyle.Regular),
                ForeColor = XonitTheme.TextSecondary
            });
        }
        else
        {
            foreach (var line in _cart.Lines)
            {
                var pid = line.ProductId;
                var item = new TouchCartItem(
                    pid,
                    line.ProductName,
                    Quantity.Format(line.QuantityMilli),
                    line.UnitCode,
                    line.UnitPriceMinor,
                    line.DiscountMinor,
                    line.NetTotalMinor,
                    _selectedProductId == pid)
                { Width = itemW };

                item.LineSelected += () => { _selectedProductId = pid; RefreshCart(); FocusScanBox(); };
                item.Decremented += () => { AdjustLineQuantity(pid, -Quantity.Scale); FocusScanBox(); };
                item.Incremented += () => { AdjustLineQuantity(pid, Quantity.Scale); FocusScanBox(); };
                item.QuantityTapped += () => { OpenQuantityDialog(pid); FocusScanBox(); };
                item.RemoveClicked += () => { _cart.RemoveProduct(pid); if (_selectedProductId == pid) _selectedProductId = null; SaveRecoverySnapshot(); RefreshCart(); FocusScanBox(); };
                _cartListPanel.Controls.Add(item);
            }
        }
        _cartListPanel.ResumeLayout();

        // Evaluate live promotions
        var promoInputs = _cart.Lines
            .Select(l => new PromoCartLineInput(l.ProductId, _productCategories.GetValueOrDefault(l.ProductId), l.ProductName, l.UnitPriceMinor, l.QuantityMilli))
            .ToList();
        _lastPromoEval = PromotionEngine.Evaluate(promoInputs, _activePromotions, DateTime.Now, _selectedCustomer?.CustomerGroupId, _couponCode, _activeCoupons);

        var totals = _cart.CalculateTotals();
        var autoPromoDiscount = _cart.BillDiscountType == DiscountType.None ? _lastPromoEval.TotalDiscountMinor : 0L;
        var totalDiscount = totals.ItemDiscountTotalMinor + totals.BillDiscountMinor + autoPromoDiscount;
        var finalDue = Math.Max(0L, totals.TotalMinor - autoPromoDiscount);

        _itemCountLabel.Tag = $"{_cart.Lines.Count} line(s)";
        _itemCountLabel.Invalidate();
        _subtotalLabel.Text = Money.Format(totals.SubtotalMinor);
        _discountLabel.Text = Money.Format(totalDiscount);
        _promoLabel.Text = autoPromoDiscount > 0
            ? $"Promo: {string.Join(", ", _lastPromoEval.AppliedPromotions.Select(p => p.PromotionName))} (−{Money.Format(autoPromoDiscount)})"
            : (!string.IsNullOrEmpty(_couponCode) ? "Coupon not applicable" : string.Empty);
        _totalLabel.Text = Money.Format(finalDue);
        _chargeBtn.Text = $"CHARGE   {Money.Format(finalDue)}";

        if (_customerDisplay is not null && !_customerDisplay.IsDisposed)
        {
            var displayItem = lastItemText ?? (_cart.Lines.LastOrDefault()?.ProductName ?? "Welcome!");
            _customerDisplay.UpdateDisplay(displayItem, finalDue, totalDiscount);
        }

        // Optional RS-232 2x20 VFD pole display update (fire-and-forget, never blocks checkout)
        var poleItem = lastItemText ?? (_cart.Lines.LastOrDefault()?.ProductName ?? "Welcome!");
        _ = Task.Run(async () =>
        {
            try
            {
                var pole = await _services.CreatePoleDisplayAsync().ConfigureAwait(false);
                if (pole is null) return;
                if (finalDue > 0)
                    await pole.ShowItemAsync(poleItem, Money.FromMinorUnits(finalDue)).ConfigureAwait(false);
                else
                    await pole.ClearAsync().ConfigureAwait(false);
            }
            catch { }
        });
    }

    // ============================================================
    // SHIFT, CUSTOMER, DISCOUNT, OVERRIDE, VOID, HOLD, CHECKOUT
    // ============================================================
    private async Task RefreshLowStockBadgeAsync()
    {
        try
        {
            var low = await _services.ProductService.SearchAsync(new ProductSearchQuery { StockFilter = StockStatusFilter.LowStock, Page = 1, PageSize = 1 });
            var outOf = await _services.ProductService.SearchAsync(new ProductSearchQuery { StockFilter = StockStatusFilter.OutOfStock, Page = 1, PageSize = 1 });
            var totalAlerts = low.TotalCount + outOf.TotalCount;
            if (totalAlerts > 0)
            {
                _lowStockBtn.Text = $"⚠ {totalAlerts} Low";
                _lowStockBtn.FillColor = outOf.TotalCount > 0 ? XonitTheme.DangerSoft : XonitTheme.WarningSoft;
                _lowStockBtn.TextColor = outOf.TotalCount > 0 ? XonitTheme.Danger : XonitTheme.Warning;
                _lowStockBtn.BorderColor = outOf.TotalCount > 0 ? XonitTheme.Danger : ColorTranslator.FromHtml("#F59E0B");
            }
            else
            {
                _lowStockBtn.Text = "Stock OK";
                _lowStockBtn.FillColor = XonitTheme.SuccessSoft;
                _lowStockBtn.TextColor = XonitTheme.SuccessText;
                _lowStockBtn.BorderColor = XonitTheme.Success;
            }
            _lowStockBtn.Invalidate();
        }
        catch { }
    }

    private async Task OpenLowStockPopupAsync()
    {
        var lowPage = await _services.ProductService.SearchAsync(new ProductSearchQuery { StockFilter = StockStatusFilter.LowStock, Page = 1, PageSize = 100 });
        var outPage = await _services.ProductService.SearchAsync(new ProductSearchQuery { StockFilter = StockStatusFilter.OutOfStock, Page = 1, PageSize = 100 });
        var items = outPage.Items.Concat(lowPage.Items).ToList();

        using var dlg = XonitTheme.CreateModalDialog($"Low Stock & Out of Stock Alerts ({items.Count})", 680, 420);
        var grid = XonitTheme.CreateStyledGrid();
        grid.Columns.Add("Status", "STATUS");
        grid.Columns.Add("Sku", "SKU");
        grid.Columns.Add("Name", "PRODUCT");
        grid.Columns.Add("Stock", "CURRENT STOCK");
        grid.Columns.Add("Reorder", "REORDER LEVEL");
        foreach (var p in items)
        {
            var status = p.AvailableStockMilli <= 0 ? "OUT OF STOCK" : "LOW STOCK";
            grid.Rows.Add(status, p.Sku, p.ProductName, $"{Quantity.Format(p.AvailableStockMilli)} {p.UnitCode}", $"{Quantity.Format(p.ReorderLevelMilli)} {p.UnitCode}");
        }
        dlg.Controls.Add(grid);
        if (items.Count == 0)
        {
            dlg.Controls.Add(new Label
            {
                Text = "All products are above their reorder levels.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = XonitTheme.HeadingFont,
                ForeColor = XonitTheme.SuccessText
            });
            grid.Visible = false;
        }
        dlg.ShowDialog(this);
        await RefreshLowStockBadgeAsync();
    }

    private async Task RefreshShiftStatusAsync()
    {
        _openSession = await _services.CashSessionService.GetOpenSessionAsync(_services.ActiveTerminalId);
        if (_openSession is not null)
        {
            _shiftBtn.Text = $"Shift #{_openSession.CashSessionId}";
            _shiftBtn.TextColor = XonitTheme.SuccessText;
            _shiftBtn.FillColor = XonitTheme.SuccessSoft;
            _shiftBtn.BorderColor = XonitTheme.Success;
        }
        else
        {
            _shiftBtn.Text = "Shift: Off";
            _shiftBtn.TextColor = XonitTheme.TextPrimary;
            _shiftBtn.FillColor = XonitTheme.Surface;
            _shiftBtn.BorderColor = XonitTheme.BorderStrong;
        }
        _shiftBtn.Invalidate();
    }

    private void UpdateCustomerButton()
    {
        _customerBtn.Text = _selectedCustomer is null ? "Walk-In Customer" : _selectedCustomer.FullName;
        _customerBtn.TextColor = _selectedCustomer is null ? XonitTheme.TextPrimary : XonitTheme.Primary;
        _customerBtn.Invalidate();
    }

    private void OpenCustomerPicker()
    {
        using var picker = new CustomerPickerDialog(_services);
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        _selectedCustomer = picker.ClearedWalkIn ? null : picker.SelectedCustomer;
        _cart.SetCustomer(_selectedCustomer?.CustomerId, _selectedCustomer?.FullName);
        UpdateCustomerButton();
        SaveRecoverySnapshot();
        RefreshCart();
    }

    private async Task OpenShiftDialogAsync()
    {
        await RefreshShiftStatusAsync();
        if (_openSession is null)
        {
            using var openDlg = new ShiftOpenDialog(_services, _cashier);
            if (openDlg.ShowDialog(this) == DialogResult.OK)
            {
                await RefreshShiftStatusAsync();
                _statusLabel.Text = $"Shift #{_openSession?.CashSessionId} opened.";
            }
            return;
        }

        var isBlindCount = await _services.IsBlindCashCountEnabledAsync();
        var expected = await _services.CashSessionService.GetExpectedCashAsync(_openSession.CashSessionId);
        using var closeDlg = new ShiftCloseDialog(_services, _cashier, _openSession, isBlindCount, expected);
        if (closeDlg.ShowDialog(this) == DialogResult.OK && closeDlg.ShiftClosed)
            await RefreshShiftStatusAsync();
    }

    private async Task OpenDiscountDialogAsync()
    {
        var authorizingUser = await EnsurePermissionAsync(PermissionKeys.PosDiscount, "Apply Discount");
        if (authorizingUser is null) return;

        var line = GetSelectedLine();
        using var dlg = TouchDialog.Create("Apply Discount", 440, 326);
        var scopeTiles = new TouchTabs(line is null ? new[] { "Entire Bill" } : new[] { "Selected Item", "Entire Bill" }) { Location = new Point(18, 12), Width = 404 };
        var selectedScope = 0;
        scopeTiles.SelectedIndexChanged += i => selectedScope = i;

        var typeTiles = new TouchTabs("Percent %", "Fixed Rs.", "Remove") { Location = new Point(18, 76), Width = 404 };
        var selectedType = 0;
        typeTiles.SelectedIndexChanged += i => selectedType = i;

        var valBox = new TouchTextBox("Discount value", showKeyboardButton: true, isNumericKeyboard: true)
        {
            Location = new Point(22, 162),
            Width = 396,
            Text = "0"
        };

        var applyBtn = TouchButton.Primary("Apply Discount", TouchMetrics.DialogButtonHeight);
        applyBtn.Location = new Point(22, 240);
        applyBtn.Width = 266;
        applyBtn.Click += async (_, _) =>
        {
            var type = selectedType switch { 0 => DiscountType.Percentage, 1 => DiscountType.FixedAmount, _ => DiscountType.None };
            decimal val = 0m;
            if (type != DiscountType.None)
            {
                var rawText = valBox.Text.Trim();
                if (!decimal.TryParse(rawText, NumberStyles.Any, CultureInfo.CurrentCulture, out val) &&
                    !decimal.TryParse(rawText, NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                {
                    MessageBox.Show("Enter a valid numeric discount value.", "Invalid Discount", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (val < 0m)
                {
                    MessageBox.Show("Discount value cannot be negative.", "Invalid Discount", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            var isBillDiscount = line is null || selectedScope == 1;
            decimal effectivePercent = 0m;
            if (type == DiscountType.Percentage)
            {
                effectivePercent = val;
            }
            else if (type == DiscountType.FixedAmount)
            {
                var grossMinor = isBillDiscount ? _cart.CalculateTotals().SubtotalMinor : line!.GrossTotalMinor;
                var fixedMinor = Money.ToMinorUnits(val);
                if (grossMinor <= 0)
                {
                    if (fixedMinor > 0)
                    {
                        MessageBox.Show("Cannot apply a fixed discount to a zero-amount item or bill.", "Discount Limit Exceeded", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    effectivePercent = 0m;
                }
                else
                {
                    effectivePercent = (decimal)fixedMinor / grossMinor * 100m;
                }
            }

            if (type != DiscountType.None && effectivePercent > authorizingUser.MaxDiscountPercent)
            {
                MessageBox.Show(
                    $"Discount ({effectivePercent:0.##}%) exceeds maximum allowed discount ({authorizingUser.MaxDiscountPercent:0.##}%) for {authorizingUser.DisplayName}.",
                    "Discount Limit Exceeded",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            long appliedMinor;
            if (isBillDiscount)
            {
                _cart.SetBillDiscount(type, type == DiscountType.None ? 0m : val);
                appliedMinor = _cart.CalculateTotals().BillDiscountMinor;
            }
            else
            {
                _cart.SetItemDiscount(line!.ProductId, type, type == DiscountType.None ? 0m : val);
                appliedMinor = line.DiscountMinor;
            }

            var scopeName = isBillDiscount ? "Bill" : "Item";
            var refId = isBillDiscount ? "BILL" : line!.Sku;
            var entityType = isBillDiscount ? "Cart" : "Product";
            var entityId = isBillDiscount ? "BILL" : line!.ProductId.ToString();
            var reason = type == DiscountType.None
                ? $"Removed {scopeName.ToLowerInvariant()} discount"
                : $"Applied {scopeName.ToLowerInvariant()} discount ({type}: {val:0.##}, {effectivePercent:0.##}%)" +
                  (authorizingUser.UserId != _cashier.UserId ? $" [Approved by {authorizingUser.Username}]" : string.Empty);

            await _services.ElectronicJournal.AppendAsync(
                "Discount",
                _services.ActiveTerminalId,
                _cashier.UserId,
                refId,
                new
                {
                    Scope = scopeName,
                    DiscountType = type.ToString(),
                    DiscountValue = type == DiscountType.None ? 0m : val,
                    DiscountMinor = appliedMinor,
                    EffectivePercent = Math.Round(effectivePercent, 2),
                    ProductId = isBillDiscount ? (long?)null : line!.ProductId,
                    AuthorizedByUserId = authorizingUser.UserId,
                    AuthorizedByUsername = authorizingUser.Username
                });

            await _services.LossPrevention.RecordEventAsync(new SecurityEvent
            {
                EventType = "Discount",
                UserId = _cashier.UserId,
                TerminalId = _services.ActiveTerminalId,
                RelatedEntityType = entityType,
                RelatedEntityId = entityId,
                AmountMinor = appliedMinor,
                Reason = reason,
                Severity = SecurityEventSeverity.Low
            });

            SaveRecoverySnapshot();
            RefreshCart();
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };
        var cancelBtn = TouchButton.Secondary("Cancel", TouchMetrics.DialogButtonHeight);
        cancelBtn.Location = new Point(298, 240);
        cancelBtn.Width = 120;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { scopeTiles, typeTiles, XonitTheme.CreateFieldLabel("VALUE", 22, 140), valBox, applyBtn, cancelBtn });
        dlg.ShowDialog(this);
    }

    private async Task OpenPriceOverrideDialogAsync()
    {
        if (await EnsurePermissionAsync(PermissionKeys.PosPriceOverride, "Price Override") is null) return;
        var line = GetSelectedLine();
        if (line is null) { _statusLabel.Text = "Select a cart line first."; return; }

        using var pad = new TouchNumericDialog($"New Price — {line.ProductName}", Money.FromMinorUnits(line.UnitPriceMinor).ToString("0.00"), allowDecimal: true);
        if (pad.ShowDialog(this) != DialogResult.OK) return;
        if (!decimal.TryParse(pad.ValueText, out var newPrice) || newPrice < 0) return;

        var newMinor = Money.ToMinorUnits(newPrice);
        _cart.OverrideUnitPrice(line.ProductId, newMinor);
        _ = _services.LossPrevention.RecordEventAsync(new SecurityEvent
        {
            EventType = "PriceOverride", UserId = _cashier.UserId, TerminalId = _services.ActiveTerminalId,
            RelatedEntityType = "Product", RelatedEntityId = line.ProductId.ToString(), AmountMinor = newMinor,
            Reason = $"Override price for {line.ProductName}", Severity = SecurityEventSeverity.Medium
        });
        _ = _services.ElectronicJournal.AppendAsync("PriceOverride", _services.ActiveTerminalId, _cashier.UserId, line.Sku,
            new { line.ProductId, line.ProductName, NewPriceMinor = newMinor });
        SaveRecoverySnapshot();
        RefreshCart();
        _statusLabel.Text = $"Overrode price for '{line.ProductName}' to {Money.Format(newMinor)}.";
    }

    private async Task OpenPaymentCheckoutAsync()
    {
        if (_cart.Lines.Count == 0) { _statusLabel.Text = "Cart is empty. Click a product or scan a barcode."; return; }

        if (_openSession is null && await _services.IsOpenShiftRequiredForSaleAsync())
        {
            var openNow = MessageBox.Show(
                "No active shift is open for this terminal.\n\nOpen a shift with your starting cash float before completing this sale?",
                "Shift Required",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (openNow != DialogResult.Yes)
                return;

            await OpenShiftDialogAsync();
            if (_openSession is null)
                return;
        }

        if (_selectedCustomer is not null)
            _selectedCustomer = await _services.CustomerService.GetByIdAsync(_selectedCustomer.CustomerId);

        var appliedPromoLines = _lastPromoEval.AppliedPromotions;
        var autoPromoDiscount = _cart.BillDiscountType == DiscountType.None ? _lastPromoEval.TotalDiscountMinor : 0L;
        var payableTotal = Math.Max(0L, _cart.CalculateTotals().TotalMinor - autoPromoDiscount);

        var cardFeePct = await _services.GetCardSurchargePercentAsync();
        using var payDlg = new PaymentDialog(payableTotal, _selectedCustomer, cardFeePct);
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
                    _cart, payDlg.Payments, _cashier.UserId, _cashier.DisplayName,
                    customerId: _selectedCustomer?.CustomerId, cashSessionId: _openSession?.CashSessionId,
                    printReceipt: payDlg.PrintReceipt,
                    cardSurchargeMinor: payDlg.CardSurchargeMinor);
            }
            catch
            {
                if (appliedAutoPromoToCart) _cart.SetBillDiscount(DiscountType.None, 0m);
                throw;
            }

            if (_selectedCustomer is not null)
            {
                result.Receipt.CustomerName = _selectedCustomer.FullName;
                result.Receipt.CustomerPhone = _selectedCustomer.Phone;
                result.Receipt.CustomerTin = _selectedCustomer.TinNumber;
            }

            // Auto-allocate monthly IRD Tax Invoice serial when Store TIN is configured
            var storeTin = await _services.GetStoreTinAsync();
            if (!string.IsNullOrWhiteSpace(storeTin))
            {
                try
                {
                    var storeCode = await _services.GetStoreCodeAsync();
                    var serial = await _services.ZReports.AllocateMonthlyTaxInvoiceSerialAsync(DateTime.Now, storeCode);
                    result.Receipt.IsTaxInvoice = true;
                    result.Receipt.TaxInvoiceSerial = serial;

                    var fiscalPayload = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        TaxInvoiceSerial = serial,
                        ReceiptNumber = result.Sale.ReceiptNumber,
                        SupplierTin = storeTin,
                        BuyerTin = _selectedCustomer?.TinNumber,
                        BuyerName = _selectedCustomer?.FullName,
                        SaleDate = result.Sale.SaleDateLocal,
                        TotalMinor = result.Sale.TotalMinor,
                        SubtotalMinor = result.Sale.SubtotalMinor,
                        DiscountMinor = result.Sale.ItemDiscountTotalMinor + result.Sale.BillDiscountMinor,
                        Currency = "LKR"
                    });
                    await _services.FiscalQueue.EnqueueAsync("TAX_INVOICE", serial, fiscalPayload);
                }
                catch (Exception ex) { _services.Logger.Warning(ex, "Failed to allocate or queue Tax Invoice serial."); }
            }

            if (appliedAutoPromoToCart && appliedPromoLines.Count > 0)
            {
                try { await _services.Promotions.RecordSaleApplicationsAsync(result.Sale.SaleId, appliedPromoLines); await LoadActivePromotionsAsync(); }
                catch (Exception ex) { _services.Logger.Warning(ex, "Failed to persist promo applications."); }
            }

            await _services.ElectronicJournal.AppendAsync("Sale", _services.ActiveTerminalId, _cashier.UserId, result.Sale.ReceiptNumber,
                new { result.Sale.SaleId, result.Sale.TotalMinor, PromoDiscountMinor = autoPromoDiscount, ItemCount = result.Sale.Items.Count, PaymentCount = result.Sale.Payments.Count });

            if (payDlg.Payments.Any(p => p.Method == PaymentMethod.Cash))
                await TryKickCashDrawerAsync();

            _cart.Clear();
            _productCategories.Clear();
            _couponCode = string.Empty;
            _couponBtn.Text = "Coupon";
            _selectedCustomer = null;
            _selectedProductId = null;
            UpdateCustomerButton();
            SaveRecoverySnapshot();
            RefreshCart(lastItemText: $"Thank you! Change: {Money.Format(result.Sale.ChangeMinor)}");
            await LoadCatalogProductsAsync();
            await RefreshLowStockBadgeAsync();

            using var preview = new ReceiptPreviewDialog(result.Receipt, _services, result.PrintError);
            preview.ShowDialog(this);
            _statusLabel.Text = $"Completed {result.Sale.ReceiptNumber} — Change: {Money.Format(result.Sale.ChangeMinor)}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Checkout Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task OpenVoidSaleDialogAsync()
    {
        if (await EnsurePermissionAsync(PermissionKeys.PosVoidSale, "Void Sale") is null) return;

        using var dlg = TouchDialog.Create("Void Completed Sale", 460, 290);
        var recBox = new TouchTextBox("Receipt number", showKeyboardButton: true) { Location = new Point(24, 44), Width = 292 };
        var pickBtn = TouchButton.Secondary("Recent", TouchMetrics.InputHeight);
        pickBtn.Location = new Point(324, 44);
        pickBtn.Width = 112;
        pickBtn.Click += (_, _) =>
        {
            using var recent = new RecentBillsDialog(_services, "Select Bill to Void");
            if (recent.ShowDialog(dlg) == DialogResult.OK && recent.SelectedSale is not null)
                recBox.Text = recent.SelectedSale.ReceiptNumber;
        };
        var reasonBox = new TouchTextBox("Reason for voiding (required)", showKeyboardButton: true) { Location = new Point(24, 126), Width = 412 };
        var voidBtn = TouchButton.Danger("Confirm Void Sale", TouchMetrics.DialogButtonHeight);
        voidBtn.Location = new Point(24, 206);
        voidBtn.Width = 280;
        voidBtn.Click += async (_, _) =>
        {
            try
            {
                var sale = await _services.Sales.GetByReceiptNumberAsync(recBox.Text.Trim());
                if (sale is null) { MessageBox.Show("Receipt not found.", "Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (MessageBox.Show($"Void {sale.ReceiptNumber} ({Money.Format(sale.TotalMinor)}) and restore stock?", "Confirm Void", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

                await _services.Sales.VoidSaleAtomicAsync(sale.SaleId, reasonBox.Text.Trim(), _cashier.UserId, DateTime.Today, _openSession?.CashSessionId);
                await _services.LossPrevention.RecordEventAsync(new SecurityEvent
                {
                    EventType = "VoidSale", UserId = _cashier.UserId, TerminalId = _services.ActiveTerminalId,
                    RelatedEntityType = "Sale", RelatedEntityId = sale.ReceiptNumber, AmountMinor = sale.TotalMinor,
                    Reason = reasonBox.Text.Trim(), Severity = SecurityEventSeverity.High
                });
                await _services.ElectronicJournal.AppendAsync("VoidSale", _services.ActiveTerminalId, _cashier.UserId, sale.ReceiptNumber,
                    new { sale.SaleId, sale.TotalMinor, Reason = reasonBox.Text.Trim() });
                MessageBox.Show($"Sale {sale.ReceiptNumber} voided.", "Sale Voided", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Void Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        var cancelBtn = TouchButton.Secondary("Cancel", TouchMetrics.DialogButtonHeight);
        cancelBtn.Location = new Point(314, 206);
        cancelBtn.Width = 122;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("RECEIPT NUMBER", 24, 22), recBox, pickBtn,
            XonitTheme.CreateFieldLabel("VOID REASON", 24, 104), reasonBox,
            voidBtn, cancelBtn
        });
        dlg.ShowDialog(this);
    }

    private async Task<User?> EnsurePermissionAsync(string permissionKey, string actionName)
    {
        if (await _services.PermissionService.HasPermissionAsync(_cashier.UserId, permissionKey)) return _cashier;

        var ask = MessageBox.Show(
            $"Your role ({_cashier.RoleName ?? "Unknown"}) needs approval for '{actionName}'.\n\nAuthorize with manager login now?",
            "Manager Approval Required", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ask != DialogResult.Yes) return null;

        using var dlg = new ManagerApprovalDialog(_services, permissionKey, actionName);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.ApprovedByUser is null) return null;

        await _services.ElectronicJournal.AppendAsync("ManagerApproval", _services.ActiveTerminalId, dlg.ApprovedByUser.UserId, permissionKey,
            new { Action = actionName, RequestedByUserId = _cashier.UserId, ApprovedBy = dlg.ApprovedByUser.Username });
        return dlg.ApprovedByUser;
    }

    private async void OpenReprintDialog()
    {
        using var recent = new RecentBillsDialog(_services, "Recent Bills — Tap to Reprint");
        if (recent.ShowDialog(this) != DialogResult.OK || recent.SelectedSale is null) return;

        var fullSale = await _services.Sales.GetByReceiptNumberAsync(recent.SelectedSale.ReceiptNumber);
        if (fullSale is null) { MessageBox.Show("Receipt not found.", "Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

        var originalCashier = await _services.Users.GetByIdAsync(fullSale.CashierUserId);
        var receipt = _services.CheckoutService.BuildReceipt(fullSale, originalCashier?.DisplayName ?? _cashier.DisplayName, fullSale.CreatedAtUtc.ToLocalTime(), isReprint: true);
        using var preview = new ReceiptPreviewDialog(receipt, _services);
        preview.ShowDialog(this);
    }

    private async Task HoldCartAsync()
    {
        if (_cart.Lines.Count == 0) return;
        var label = _selectedCustomer is null
            ? $"Cart {DateTime.Now:HH:mm:ss} ({_cart.Lines.Count} items)"
            : $"{_selectedCustomer.FullName} — {DateTime.Now:HH:mm} ({_cart.Lines.Count} items)";
        await _services.Sales.HoldCartAsync(new HeldCart { Label = label, CartJson = _cart.Serialize(), CashierUserId = _cashier.UserId });
        _cart.Clear();
        _productCategories.Clear();
        _couponCode = string.Empty;
        _couponBtn.Text = "Coupon";
        _selectedCustomer = null;
        _selectedProductId = null;
        UpdateCustomerButton();
        SaveRecoverySnapshot();
        RefreshCart();
        _statusLabel.Text = "Sale placed on hold.";
    }

    private async Task OpenHeldCartsDialogAsync()
    {
        var carts = await _services.Sales.GetHeldCartsAsync();
        if (carts.Count == 0) { _statusLabel.Text = "No held bills."; return; }

        using var dlg = TouchDialog.Create("Held Bills", 560, 400);
        var list = new ListBox { Location = new Point(20, 20), Size = new Size(520, 280), Font = new Font("Segoe UI", 11.5f), ItemHeight = 42 };
        foreach (var c in carts) list.Items.Add($"{c.Label}   [{c.CreatedAtUtc.ToLocalTime():HH:mm}]");
        list.SelectedIndex = 0;

        var resumeBtn = TouchButton.Success("Resume Bill", TouchMetrics.DialogButtonHeight);
        resumeBtn.Location = new Point(20, 320);
        resumeBtn.Width = 232;
        resumeBtn.Click += async (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            var chosen = carts[list.SelectedIndex];
            _cart.LoadFromJson(chosen.CartJson);
            _couponCode = string.Empty;
            _couponBtn.Text = "Coupon";
            _selectedProductId = null;
            _selectedCustomer = _cart.CustomerId.HasValue ? await _services.CustomerService.GetByIdAsync(_cart.CustomerId.Value) : null;
            UpdateCustomerButton();
            await PopulateCartProductCategoriesAsync();
            await _services.Sales.DeleteHeldCartAsync(chosen.HeldCartId);
            SaveRecoverySnapshot();
            RefreshCart();
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };

        var delBtn = TouchButton.Danger("Discard", TouchMetrics.DialogButtonHeight);
        delBtn.Location = new Point(264, 320);
        delBtn.Width = 148;
        delBtn.Click += async (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            await _services.Sales.DeleteHeldCartAsync(carts[list.SelectedIndex].HeldCartId);
            dlg.DialogResult = DialogResult.Cancel;
            dlg.Close();
        };

        var closeBtn = TouchButton.Secondary("Close", TouchMetrics.DialogButtonHeight);
        closeBtn.Location = new Point(424, 320);
        closeBtn.Width = 116;
        closeBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { list, resumeBtn, delBtn, closeBtn });
        dlg.ShowDialog(this);
    }

    private async Task LoadActivePromotionsAsync()
    {
        try
        {
            _activePromotions = await _services.Promotions.GetAllAsync(activeOnly: true);
            _activeCoupons = await _services.Promotions.GetCouponsAsync();
        }
        catch (Exception ex) { _services.Logger.Warning(ex, "Unable to load active promotions."); }
    }

    private async Task TryKickCashDrawerAsync()
    {
        try
        {
            var target = await _services.Settings.GetValueAsync("drawer.target");
            if (string.IsNullOrWhiteSpace(target))
                target = await _services.Settings.GetValueAsync("printer.target");
            if (string.IsNullOrWhiteSpace(target)) return;
            await new EscPosCashDrawer(target.Trim()).OpenDrawerAsync();
        }
        catch (Exception ex)
        {
            _services.Logger.Warning(ex, "Cash drawer kick failed.");
            try { await _services.HardwareDevices.LogEventAsync(null, "DrawerKick", "ERROR", ex.Message); } catch { }
        }
    }

    private async Task ToggleCustomerDisplayAsync(bool openOnly = false)
    {
        if (_customerDisplay is not null && !_customerDisplay.IsDisposed)
        {
            if (openOnly) return;
            _customerDisplay.Close();
            _customerDisplay = null;
            _statusLabel.Text = "Customer display closed.";
            return;
        }
        var storeName = await _services.Settings.GetValueAsync("store.name") ?? "XONIT Supermarket";
        _customerDisplay = new CustomerDisplayForm(storeName);
        _customerDisplay.MoveToSecondaryScreenIfAvailable();
        _customerDisplay.Show();
        RefreshCart();
        _statusLabel.Text = "Customer display opened.";
    }

    private async Task PopulateCartProductCategoriesAsync()
    {
        _productCategories.Clear();
        foreach (var productId in _cart.Lines.Select(l => l.ProductId).Distinct())
        {
            try
            {
                var product = await _services.Products.GetByIdAsync(productId);
                if (product is not null)
                    _productCategories[productId] = product.CategoryId;
            }
            catch (Exception ex)
            {
                _services.Logger.Warning(ex, "Unable to resolve category for product {ProductId}.", productId);
            }
        }
    }

    private void SaveRecoverySnapshot()
    {
        try
        {
            if (_cart.Lines.Count == 0) { if (File.Exists(_recoveryFilePath)) File.Delete(_recoveryFilePath); }
            else File.WriteAllText(_recoveryFilePath, _cart.Serialize());
        }
        catch (Exception ex) { _services.Logger.Warning(ex, "Failed to save cart recovery snapshot."); }
    }

    private async Task TryRecoverUnfinishedCartAsync()
    {
        try
        {
            if (!File.Exists(_recoveryFilePath)) return;
            var json = File.ReadAllText(_recoveryFilePath);
            if (string.IsNullOrWhiteSpace(json)) return;
            if (MessageBox.Show("An unfinished cart was found. Recover it?", "Recover Cart", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _cart.LoadFromJson(json);
                try
                {
                    _selectedCustomer = _cart.CustomerId.HasValue
                        ? await _services.CustomerService.GetByIdAsync(_cart.CustomerId.Value)
                        : null;
                }
                catch (Exception ex)
                {
                    _services.Logger.Warning(ex, "Unable to restore customer {CustomerId} on cart recovery.", _cart.CustomerId);
                    _selectedCustomer = null;
                }
                UpdateCustomerButton();
                await PopulateCartProductCategoriesAsync();
                RefreshCart();
            }
            else
            {
                File.Delete(_recoveryFilePath);
            }
        }
        catch (Exception ex) { _services.Logger.Warning(ex, "Failed to recover unfinished cart."); }
    }
}

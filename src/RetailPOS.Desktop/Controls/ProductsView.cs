using System.Diagnostics;
using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Desktop.Controls;

public sealed class ProductsView : UserControl
{
    private readonly AppServices _services;
    private readonly Action? _onAlertsChanged;
    private readonly long? _currentUserId;

    private readonly Label _totalCountLabel = new();
    private readonly Label _lowStockCountLabel = new();
    private readonly Label _outOfStockCountLabel = new();

    private readonly TextBox _searchBox;
    private readonly ComboBox _categoryFilterCombo;
    private readonly ComboBox _stockFilterCombo;
    private readonly CheckBox _includeInactiveCheck;
    private readonly DataGridView _grid;
    private readonly Label _pageInfoLabel;
    private readonly Button _prevBtn;
    private readonly Button _nextBtn;
    private IReadOnlyList<Product> _items = Array.Empty<Product>();
    private int _currentPage = 1;
    private int _totalPages = 1;
    private bool _initializing = true;
    private const int PageSize = 50;
    private sealed record LastSavedProductTemplate(string ProductName, long CostPriceMinor, long SellingPriceMinor, long ReorderLevelMilli, long CategoryId, long UnitId);
    private LastSavedProductTemplate? _lastSavedProduct;

    public ProductsView(AppServices services, Action? onAlertsChanged = null, long? currentUserId = null)
    {
        _services = services;
        _onAlertsChanged = onAlertsChanged;
        _currentUserId = currentUserId;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Compact clickable stock summary KPI strip
        var kpiStrip = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 84,
            BackColor = XonitTheme.Background,
            WrapContents = true
        };
        kpiStrip.Controls.Add(MakeClickableKpi("Active Products", _totalCountLabel, XonitTheme.Primary, XonitTheme.PrimarySoft, 175, async () =>
        {
            SelectStockFilter(StockStatusFilter.All);
            _currentPage = 1;
            await LoadProductsAsync();
        }));
        kpiStrip.Controls.Add(MakeClickableKpi("Low Stock Alert", _lowStockCountLabel, XonitTheme.Warning, XonitTheme.WarningSoft, 175, async () =>
        {
            SelectStockFilter(StockStatusFilter.LowStock);
            _currentPage = 1;
            await LoadProductsAsync();
        }));
        kpiStrip.Controls.Add(MakeClickableKpi("Out of Stock", _outOfStockCountLabel, XonitTheme.Danger, XonitTheme.DangerSoft, 175, async () =>
        {
            SelectStockFilter(StockStatusFilter.OutOfStock);
            _currentPage = 1;
            await LoadProductsAsync();
        }));

        // Top toolbar card (wrapped rows so nothing clips at 1060px)
        var toolbar = XonitTheme.CreateCard(new Padding(10, 8, 10, 8));
        toolbar.Dock = DockStyle.Top;
        toolbar.AutoSize = true;
        toolbar.AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var filterFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            BackColor = XonitTheme.Surface,
            Margin = Padding.Empty
        };

        _searchBox = new TextBox
        {
            PlaceholderText = "Search name, SKU, or barcode...",
            Width = 230,
            Margin = new Padding(0, 5, 8, 6)
        };
        _searchBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _currentPage = 1;
                await LoadProductsAsync();
                _searchBox.SelectAll();
            }
        };

        _categoryFilterCombo = new ComboBox
        {
            Width = 175,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Margin = new Padding(0, 5, 8, 6),
            DisplayMember = "Text",
            ValueMember = "Value"
        };
        _categoryFilterCombo.SelectedIndexChanged += async (_, _) =>
        {
            if (!_initializing) { _currentPage = 1; await LoadProductsAsync(); }
        };

        _stockFilterCombo = new ComboBox
        {
            Width = 175,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Margin = new Padding(0, 5, 8, 6),
            DisplayMember = "Text",
            ValueMember = "Value"
        };
        _stockFilterCombo.Items.AddRange(new object[]
        {
            new FilterItem<StockStatusFilter>("All Stock Levels", StockStatusFilter.All),
            new FilterItem<StockStatusFilter>("Needs Attention (Low/Out)", StockStatusFilter.NeedsAttention),
            new FilterItem<StockStatusFilter>("Out of Stock Only", StockStatusFilter.OutOfStock),
            new FilterItem<StockStatusFilter>("Low Stock Only", StockStatusFilter.LowStock),
            new FilterItem<StockStatusFilter>("In Stock Only", StockStatusFilter.InStock)
        });
        _stockFilterCombo.SelectedIndex = 0;
        _stockFilterCombo.SelectedIndexChanged += async (_, _) =>
        {
            if (!_initializing) { _currentPage = 1; await LoadProductsAsync(); }
        };

        _includeInactiveCheck = new CheckBox
        {
            Text = "Include inactive",
            AutoSize = true,
            Margin = new Padding(4, 7, 10, 6),
            ForeColor = XonitTheme.TextSecondary
        };
        _includeInactiveCheck.CheckedChanged += async (_, _) =>
        {
            if (!_initializing) { _currentPage = 1; await LoadProductsAsync(); }
        };

        var searchBtn = XonitTheme.CreateSecondaryButton("Search", 42);
        searchBtn.Width = 88;
        searchBtn.Margin = new Padding(0, 0, 6, 4);
        searchBtn.Click += async (_, _) => { _currentPage = 1; await LoadProductsAsync(); };

        var clearBtn = XonitTheme.CreateSecondaryButton("Clear", 42);
        clearBtn.Width = 76;
        clearBtn.Margin = new Padding(0, 0, 0, 4);
        clearBtn.Click += async (_, _) =>
        {
            _initializing = true;
            _searchBox.Clear();
            if (_categoryFilterCombo.Items.Count > 0) _categoryFilterCombo.SelectedIndex = 0;
            _stockFilterCombo.SelectedIndex = 0;
            _includeInactiveCheck.Checked = false;
            _initializing = false;
            _currentPage = 1;
            await LoadProductsAsync();
        };

        var searchKbBtn = XonitTheme.CreateSecondaryButton("⌨", 30);
        searchKbBtn.Width = 38;
        searchKbBtn.Margin = new Padding(0, 4, 8, 6);
        searchKbBtn.Click += (_, _) =>
        {
            using var kb = new TouchKeyboardDialog("Search Product / SKU / Barcode", _searchBox.Text);
            if (kb.ShowDialog(this) == DialogResult.OK)
            {
                _searchBox.Text = kb.ValueText;
                _currentPage = 1;
                _ = LoadProductsAsync();
            }
        };

        filterFlow.Controls.AddRange(new Control[]
        {
            _searchBox, searchKbBtn, _categoryFilterCombo, _stockFilterCombo, _includeInactiveCheck, searchBtn, clearBtn
        });

        var actionFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            BackColor = XonitTheme.Surface,
            Padding = new Padding(0, 4, 0, 0),
            Margin = Padding.Empty
        };

        var addBtn = XonitTheme.CreatePrimaryButton("+ New Product", 44);
        addBtn.Width = 142;
        addBtn.Margin = new Padding(0, 0, 8, 2);
        addBtn.Click += async (_, _) => await OpenProductDialogAsync(null);

        var editBtn = XonitTheme.CreateSecondaryButton("Edit", 44);
        editBtn.Width = 86;
        editBtn.Margin = new Padding(0, 0, 8, 2);
        editBtn.Click += async (_, _) => { var p = GetSelected(); if (p is not null) await OpenProductDialogAsync(p); };

        var barcodeBtn = XonitTheme.CreateSecondaryButton("Barcodes", 44);
        barcodeBtn.Width = 104;
        barcodeBtn.Margin = new Padding(0, 0, 8, 2);
        barcodeBtn.Click += async (_, _) => { var p = GetSelected(); if (p is not null) await OpenBarcodesDialogAsync(p); };

        var catBtn = XonitTheme.CreateSecondaryButton("Categories", 44);
        catBtn.Width = 112;
        catBtn.Margin = new Padding(0, 0, 8, 2);
        catBtn.Click += async (_, _) => await OpenCategoriesDialogAsync();

        var unitsBtn = XonitTheme.CreateSecondaryButton("Units & Bundles", 44);
        unitsBtn.Width = 132;
        unitsBtn.Margin = new Padding(0, 0, 8, 2);
        unitsBtn.Click += async (_, _) => { var p = GetSelected(); if (p is not null) await OpenUnitsAndBundlesDialogAsync(p); else MessageBox.Show("Select a product first.", "Units & Bundles", MessageBoxButtons.OK, MessageBoxIcon.Information); };

        var printLabelBtn = XonitTheme.CreateSecondaryButton("Print Label", 44);
        printLabelBtn.Width = 108;
        printLabelBtn.Margin = new Padding(0, 0, 8, 2);
        printLabelBtn.Click += async (_, _) => { var p = GetSelected(); if (p is not null) await OpenPrintLabelDialogAsync(p); else MessageBox.Show("Select a product first.", "Print Label", MessageBoxButtons.OK, MessageBoxIcon.Information); };

        var batchLabelBtn = XonitTheme.CreateSecondaryButton("Batch Labels", 44);
        batchLabelBtn.Width = 116;
        batchLabelBtn.Margin = new Padding(0, 0, 8, 2);
        batchLabelBtn.Click += async (_, _) => await OpenBatchLabelsDialogAsync();

        var sampleCsvBtn = XonitTheme.CreateSecondaryButton("Sample CSV", 44);
        sampleCsvBtn.Width = 112;
        sampleCsvBtn.Margin = new Padding(0, 0, 8, 2);
        sampleCsvBtn.Click += (_, _) => DownloadSampleCsvTemplate();

        var csvImportBtn = XonitTheme.CreateSecondaryButton("CSV Import", 44);
        csvImportBtn.Width = 110;
        csvImportBtn.Margin = new Padding(0, 0, 8, 2);
        csvImportBtn.Click += async (_, _) => await OpenCsvImportPreviewAsync();

        var deleteBtn = XonitTheme.CreateDangerButton("Deactivate", 44);
        deleteBtn.Width = 108;
        deleteBtn.Margin = new Padding(0, 0, 8, 2);
        deleteBtn.Click += async (_, _) => await DeactivateSelectedAsync();

        actionFlow.Controls.AddRange(new Control[] { addBtn, editBtn, barcodeBtn, unitsBtn, printLabelBtn, batchLabelBtn, catBtn, sampleCsvBtn, csvImportBtn, deleteBtn });

        toolbar.Controls.Add(actionFlow);
        toolbar.Controls.Add(filterFlow);

        // Touch pagination footer
        var footer = XonitTheme.CreateCard(new Padding(12, 6, 12, 6));
        footer.Dock = DockStyle.Bottom;
        footer.Height = 56;
        _prevBtn = XonitTheme.CreateSecondaryButton("‹ Previous", 42);
        _prevBtn.Location = new Point(12, 7);
        _prevBtn.Width = 124;
        _prevBtn.Click += async (_, _) => { if (_currentPage > 1) { _currentPage--; await LoadProductsAsync(); } };

        _pageInfoLabel = new Label { Text = "Page 1 of 1", Location = new Point(150, 18), AutoSize = true, ForeColor = XonitTheme.TextSecondary, Font = XonitTheme.BodyBoldFont };

        _nextBtn = XonitTheme.CreateSecondaryButton("Next ›", 42);
        _nextBtn.Location = new Point(386, 7);
        _nextBtn.Width = 116;
        _nextBtn.Click += async (_, _) => { if (_currentPage < _totalPages) { _currentPage++; await LoadProductsAsync(); } };

        footer.Controls.AddRange(new Control[] { _prevBtn, _pageInfoLabel, _nextBtn });

        var gridCard = XonitTheme.CreateCard(new Padding(1));
        gridCard.Dock = DockStyle.Fill;
        _grid = XonitTheme.CreateStyledGrid();
        _grid.Columns.Add("SKU", "SKU");
        _grid.Columns.Add("Name", "PRODUCT NAME");
        _grid.Columns.Add("Barcode", "PRIMARY BARCODE");
        _grid.Columns.Add("Category", "CATEGORY");
        _grid.Columns.Add("Cost", "COST");
        _grid.Columns.Add("Price", "SELLING PRICE");
        _grid.Columns.Add("Reorder", "REORDER");
        _grid.Columns.Add("Stock", "AVAILABLE STOCK");
        _grid.Columns.Add("StockStatus", "STOCK ALERT");
        _grid.CellDoubleClick += async (_, _) => { var p = GetSelected(); if (p is not null) await OpenProductDialogAsync(p); };
        XonitTheme.RightAlignColumns(_grid, "Cost", "Price", "Reorder", "Stock");

        var ctx = new ContextMenuStrip();
        ctx.Items.Add("Edit Product", null, async (_, _) => { var p = GetSelected(); if (p is not null) await OpenProductDialogAsync(p); });
        ctx.Items.Add("Manage Barcodes", null, async (_, _) => { var p = GetSelected(); if (p is not null) await OpenBarcodesDialogAsync(p); });
        ctx.Items.Add("Generate / Print Label", null, async (_, _) => { var p = GetSelected(); if (p is not null) await OpenPrintLabelDialogAsync(p); });
        ctx.Items.Add("Units & Bundles", null, async (_, _) => { var p = GetSelected(); if (p is not null) await OpenUnitsAndBundlesDialogAsync(p); });
        ctx.Items.Add(new ToolStripSeparator());
        ctx.Items.Add("Deactivate Product", null, async (_, _) => await DeactivateSelectedAsync());
        _grid.ContextMenuStrip = ctx;

        gridCard.Controls.Add(_grid);
        XonitTheme.AttachEmptyState(_grid, "No products found. Clear your filters or click + New Product.");

        Controls.Add(gridCard);
        Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 8 });
        Controls.Add(footer);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        Controls.Add(toolbar);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6 });
        Controls.Add(kpiStrip);

        Load += async (_, _) =>
        {
            await LoadCategoryDropdownAsync();
            _initializing = false;
            await LoadProductsAsync();
        };
    }

    private static Panel MakeClickableKpi(string title, Label valueLabel, Color accent, Color softBg, int width, Func<Task> onClick)
    {
        var card = XonitTheme.CreateKpiCard(title, valueLabel, accent, softBg, width, 74);
        card.Cursor = Cursors.Hand;
        foreach (Control child in card.Controls)
            child.Cursor = Cursors.Hand;

        async void Handler(object? s, EventArgs e) => await onClick();
        card.Click += Handler;
        foreach (Control child in card.Controls)
            child.Click += Handler;
        return card;
    }

    private async Task LoadCategoryDropdownAsync()
    {
        var selected = _categoryFilterCombo.SelectedItem is FilterItem<long?> cur ? cur.Value : null;
        var categories = await _services.ProductService.GetCategoriesAsync();
        _categoryFilterCombo.Items.Clear();
        _categoryFilterCombo.Items.Add(new FilterItem<long?>("All Categories", null));
        foreach (var c in categories)
            _categoryFilterCombo.Items.Add(new FilterItem<long?>(c.Name, c.CategoryId));

        _categoryFilterCombo.SelectedIndex = 0;
        if (selected.HasValue)
        {
            for (var i = 0; i < _categoryFilterCombo.Items.Count; i++)
            {
                if (_categoryFilterCombo.Items[i] is FilterItem<long?> item && item.Value == selected)
                {
                    _categoryFilterCombo.SelectedIndex = i;
                    break;
                }
            }
        }
    }

    private void SelectStockFilter(StockStatusFilter filter)
    {
        for (var i = 0; i < _stockFilterCombo.Items.Count; i++)
        {
            if (_stockFilterCombo.Items[i] is FilterItem<StockStatusFilter> item && item.Value == filter)
            {
                _stockFilterCombo.SelectedIndex = i;
                return;
            }
        }
    }

    private Product? GetSelected()
    {
        if (_grid.SelectedRows.Count == 0) return null;
        var idx = _grid.SelectedRows[0].Index;
        return idx >= 0 && idx < _items.Count ? _items[idx] : null;
    }

    /// <summary>
    /// Focuses the Products search box (used by Ctrl+F shortcut).
    /// </summary>
    public void FocusSearchBox()
    {
        _searchBox.Focus();
        _searchBox.SelectAll();
    }

    /// <summary>
    /// Allows USB barcode scanners to scan directly into the Products search box even if focus is elsewhere.
    /// </summary>
    public void ForwardScanChar(char ch)
    {
        _searchBox.Focus();
        _searchBox.AppendText(ch.ToString());
        _searchBox.SelectionStart = _searchBox.TextLength;
    }

    private async Task LoadProductsAsync()
    {
        var totalActive = (await _services.ProductService.SearchAsync(new ProductSearchQuery { Page = 1, PageSize = 1 })).TotalCount;
        var lowCount = (await _services.ProductService.SearchAsync(new ProductSearchQuery { StockFilter = StockStatusFilter.LowStock, Page = 1, PageSize = 1 })).TotalCount;
        var outCount = (await _services.ProductService.SearchAsync(new ProductSearchQuery { StockFilter = StockStatusFilter.OutOfStock, Page = 1, PageSize = 1 })).TotalCount;
        _totalCountLabel.Text = totalActive.ToString();
        _lowStockCountLabel.Text = lowCount.ToString();
        _outOfStockCountLabel.Text = outCount.ToString();

        var catId = _categoryFilterCombo.SelectedItem is FilterItem<long?> c ? c.Value : null;
        var stockFilter = _stockFilterCombo.SelectedItem is FilterItem<StockStatusFilter> sf ? sf.Value : StockStatusFilter.All;

        var rawSearch = _searchBox.Text.Trim();
        var effectiveSearch = rawSearch;
        if (!string.IsNullOrEmpty(rawSearch))
        {
            var analysis = BarcodeIntelligenceEngine.Analyze(rawSearch);
            if (!string.IsNullOrEmpty(analysis.LookupBarcode) && analysis.Format is Core.Enums.BarcodeFormat.Gs1128 or Core.Enums.BarcodeFormat.Gtin14)
                effectiveSearch = analysis.LookupBarcode;
        }

        var page = await _services.ProductService.SearchAsync(new ProductSearchQuery
        {
            SearchText = effectiveSearch,
            CategoryId = catId,
            StockFilter = stockFilter,
            IncludeInactive = _includeInactiveCheck.Checked,
            Page = _currentPage,
            PageSize = PageSize
        });
        _items = page.Items;
        _totalPages = Math.Max(1, page.TotalPages);
        _pageInfoLabel.Text = $"Page {page.Page} of {_totalPages} ({page.TotalCount} products)";
        _prevBtn.Enabled = _currentPage > 1;
        _nextBtn.Enabled = _currentPage < _totalPages;

        _grid.Rows.Clear();
        foreach (var p in _items)
        {
            string badge;
            Color fg;
            Color bg;
            if (!p.IsActive)
            {
                badge = "INACTIVE";
                fg = XonitTheme.TextSecondary;
                bg = XonitTheme.SurfaceMuted;
            }
            else if (p.AvailableStockMilli <= 0)
            {
                badge = "OUT OF STOCK";
                fg = XonitTheme.Danger;
                bg = XonitTheme.DangerSoft;
            }
            else if (p.ReorderLevelMilli > 0 && p.AvailableStockMilli <= p.ReorderLevelMilli)
            {
                badge = "LOW STOCK";
                fg = XonitTheme.Warning;
                bg = XonitTheme.WarningSoft;
            }
            else
            {
                badge = "IN STOCK";
                fg = XonitTheme.Success;
                bg = XonitTheme.SuccessSoft;
            }

            var rowIdx = _grid.Rows.Add(
                p.Sku, p.ProductName, p.PrimaryBarcode ?? "-", p.CategoryName ?? "-",
                Money.Format(p.CostPriceMinor), Money.Format(p.SellingPriceMinor),
                Quantity.Format(p.ReorderLevelMilli),
                $"{Quantity.Format(p.AvailableStockMilli)} {p.UnitCode}",
                badge);

            var cell = _grid.Rows[rowIdx].Cells["StockStatus"];
            cell.Style.ForeColor = fg;
            cell.Style.BackColor = bg;
            if (p.IsActive && (p.AvailableStockMilli <= 0 || (p.ReorderLevelMilli > 0 && p.AvailableStockMilli <= p.ReorderLevelMilli)))
                cell.Style.Font = XonitTheme.SmallBoldFont;
        }

        _onAlertsChanged?.Invoke();
    }

    private async Task DeactivateSelectedAsync()
    {
        var p = GetSelected();
        if (p is null) return;
        if (MessageBox.Show($"Deactivate '{p.ProductName}'?", "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        await _services.ProductService.SoftDeleteAsync(p.ProductId);
        await LoadProductsAsync();
    }

    private async Task OpenProductDialogAsync(Product? existing)
    {
        var categories = await _services.ProductService.GetCategoriesAsync();
        var units = await _services.ProductService.GetUnitsAsync();
        if (categories.Count == 0 || units.Count == 0) return;

        using var dlg = XonitTheme.CreateModalDialog(existing is null ? "New Product — Rapid Scan & Auto-Fill" : $"Edit Product — {existing.Sku}", 568, 586);
        var barcodeBox = new TextBox { Location = new Point(155, 22), Width = 178, Text = existing?.PrimaryBarcode ?? "", PlaceholderText = "Scan or Generate EAN-13" };
        var genBarcodeBtn = XonitTheme.CreateSecondaryButton("Gen", 30);
        genBarcodeBtn.Location = new Point(338, 19);
        genBarcodeBtn.Width = 48;
        new ToolTip().SetToolTip(genBarcodeBtn, "Generate internal store EAN-13 barcode");
        var lookupBtn = XonitTheme.CreateSecondaryButton("Smart Lookup", 30);
        lookupBtn.Location = new Point(392, 19);
        lookupBtn.Width = 104;
        var retryBtn = XonitTheme.CreateSecondaryButton("↻", 30);
        retryBtn.Location = new Point(500, 19);
        retryBtn.Width = 36;
        new ToolTip().SetToolTip(retryBtn, "Force online refresh (bypass local cache)");

        var lookupStatusLabel = new Label
        {
            Text = existing is null ? "Scan barcode → auto-fills via GTIN/Open Facts → enter Cost & Price → Enter to save & scan next." : "",
            Location = new Point(24, 54),
            Size = new Size(512, 20),
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont
        };

        var nameBox = new TextBox { Location = new Point(155, 82), Width = 381, Text = existing?.ProductName ?? "" };
        var skuBox = new TextBox { Location = new Point(155, 118), Width = 381, Text = existing?.Sku ?? "" };
        var costBox = new TextBox { Location = new Point(155, 154), Width = 175, Text = existing is null ? "0.00" : Money.FromMinorUnits(existing.CostPriceMinor).ToString("0.00") };
        var priceBox = new TextBox { Location = new Point(155, 190), Width = 175, Text = existing is null ? "0.00" : Money.FromMinorUnits(existing.SellingPriceMinor).ToString("0.00") };
        var marginLabel = new Label
        {
            Text = "Margin: —",
            Location = new Point(342, 158),
            Size = new Size(194, 20),
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallBoldFont
        };
        var reorderBox = new TextBox { Location = new Point(155, 226), Width = 175, Text = existing is null ? "5" : Quantity.FromMilliUnits(existing.ReorderLevelMilli).ToString("0.###") };
        var qtyLabel = XonitTheme.CreateFieldLabel(existing is null ? "OPENING STOCK" : "ADD STOCK QTY", 342, 206);
        var qtyBox = new TextBox { Location = new Point(342, 226), Width = 194, Text = "0", PlaceholderText = "e.g. 25 or 12.5" };
        var sessionCountLabel = new Label
        {
            Text = existing is null ? "Added this session: 0" : $"Current stock: {Quantity.Format(existing.AvailableStockMilli)} {existing.UnitCode}",
            Location = new Point(342, 194),
            Size = new Size(194, 16),
            ForeColor = XonitTheme.Primary,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold)
        };
        var catCombo = new ComboBox { Location = new Point(155, 262), Width = 381, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = categories.ToList(), DisplayMember = "Name", ValueMember = "CategoryId" };
        var unitCombo = new ComboBox { Location = new Point(155, 298), Width = 381, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = units.ToList(), DisplayMember = "Code", ValueMember = "UnitId" };
        if (existing is not null) { catCombo.SelectedValue = existing.CategoryId; unitCombo.SelectedValue = existing.UnitId; }

        var infoBox = new TextBox
        {
            Location = new Point(24, 340),
            Size = new Size(512, 92),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = XonitTheme.SurfaceMuted,
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont,
            PlaceholderText = "Detected brand, package size, provenance, origin, ingredients & attribution will appear here..."
        };

        var lockMetaCheck = new CheckBox
        {
            Text = "Lock metadata",
            Location = new Point(24, 502),
            Width = 124,
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallBoldFont
        };

        Product? activeExisting = existing;
        RetailPOS.Core.Interfaces.ExternalProductInfo? lastExternal = null;
        var addedCount = 0;
        var savedAny = false;

        void UpdateMarginPreview()
        {
            if (decimal.TryParse(costBox.Text, out var c) && decimal.TryParse(priceBox.Text, out var s) && s > 0)
            {
                var diff = s - c;
                var pct = c > 0 ? (diff / c) * 100m : 100m;
                marginLabel.ForeColor = diff < 0 ? XonitTheme.Danger : XonitTheme.SuccessText;
                marginLabel.Text = diff < 0
                    ? $"LOSS: {diff:0.00} ({pct:0.0}%)"
                    : $"Margin: +{diff:0.00} ({pct:0.0}%)";
            }
            else
            {
                marginLabel.ForeColor = XonitTheme.TextSecondary;
                marginLabel.Text = "Margin: —";
            }
        }
        costBox.TextChanged += (_, _) => UpdateMarginPreview();
        priceBox.TextChanged += (_, _) => UpdateMarginPreview();
        UpdateMarginPreview();

        async Task RunSmartLookupAsync(bool forceRefresh = false)
        {
            var rawCode = barcodeBox.Text.Trim();
            if (string.IsNullOrEmpty(rawCode)) return;

            lookupBtn.Enabled = false;
            retryBtn.Enabled = false;
            lookupStatusLabel.ForeColor = XonitTheme.TextSecondary;
            lookupStatusLabel.Text = forceRefresh ? "Refreshing online providers..." : "Analyzing barcode & checking local database...";
            try
            {
                var analysis = RetailPOS.Application.Services.BarcodeIntelligenceEngine.Analyze(rawCode);
                var lookupCode = string.IsNullOrEmpty(analysis.LookupBarcode) ? rawCode : analysis.LookupBarcode;

                // 1. Offline-first: check local SQLite first
                var local = await _services.ProductService.LookupByBarcodeAsync(lookupCode);
                if (local is not null && (activeExisting is null || local.ProductId != activeExisting.ProductId))
                {
                    lookupStatusLabel.ForeColor = XonitTheme.Warning;
                    lookupStatusLabel.Text = $"Item already added: {local.ProductName} ({local.Sku})";

                    if (existing is null)
                    {
                        var editNow = MessageBox.Show(
                            $"Item already added!\n\n" +
                            $"Name: {local.ProductName}\n" +
                            $"SKU: {local.Sku}\n" +
                            $"Price: {Money.Format(local.SellingPriceMinor)}\n" +
                            $"Stock: {Quantity.Format(local.AvailableStockMilli)} {local.UnitCode}\n\n" +
                            $"Load it here to update Cost / Selling Price / Add Stock?",
                            "Item Already Added",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Information);
                        if (editNow == DialogResult.Yes)
                        {
                            activeExisting = local;
                            nameBox.Text = local.ProductName;
                            skuBox.Text = local.Sku;
                            barcodeBox.Text = local.PrimaryBarcode ?? lookupCode;
                            costBox.Text = Money.FromMinorUnits(local.CostPriceMinor).ToString("0.00");
                            priceBox.Text = Money.FromMinorUnits(local.SellingPriceMinor).ToString("0.00");
                            reorderBox.Text = Quantity.FromMilliUnits(local.ReorderLevelMilli).ToString("0.###");
                            qtyLabel.Text = "ADD STOCK QTY";
                            qtyBox.Text = "0";
                            sessionCountLabel.Text = $"Current stock: {Quantity.Format(local.AvailableStockMilli)} {local.UnitCode}";
                            catCombo.SelectedValue = local.CategoryId;
                            unitCombo.SelectedValue = local.UnitId;
                            lookupStatusLabel.ForeColor = XonitTheme.Primary;
                            lookupStatusLabel.Text = $"Loaded existing product '{local.ProductName}'. Update Cost/Price/Add Stock and press Enter.";
                            costBox.Focus();
                            costBox.SelectAll();
                            return;
                        }
                    }

                    barcodeBox.Focus();
                    barcodeBox.SelectAll();
                    return;
                }

                // 2. Multi-provider orchestrator with negative caching, retry & provenance
                lookupStatusLabel.Text = $"{analysis.Summary} · Searching GTIN / Open Facts APIs...";
                var detailed = await _services.BarcodeOrchestrator.LookupDetailedAsync(rawCode, forceRefresh: forceRefresh);
                lastExternal = detailed.Product;

                if (string.IsNullOrWhiteSpace(skuBox.Text))
                    skuBox.Text = $"BAR-{lookupCode[^Math.Min(8, lookupCode.Length)..]}";

                if (detailed.Product is null)
                {
                    lookupStatusLabel.ForeColor = XonitTheme.Warning;
                    lookupStatusLabel.Text = $"{detailed.StatusMessage ?? analysis.Summary} — enter name, cost & price.";
                    if (analysis.BatchOrLot is not null || analysis.ExpiryDate.HasValue)
                    {
                        infoBox.Text = $"Barcode Intelligence: {analysis.Summary}\r\n"
                            + $"GTIN-14: {analysis.NormalizedGtin14 ?? "-"}\r\n"
                            + $"Lot/Batch: {analysis.BatchOrLot ?? "-"}  |  Expiry: {analysis.ExpiryDate?.ToString("yyyy-MM-dd") ?? "-"}";
                    }
                    nameBox.Focus();
                    nameBox.SelectAll();
                    return;
                }

                var external = detailed.Product;
                barcodeBox.Text = lookupCode;
                var suggested = external.GetSuggestedDisplayName();
                if (!string.IsNullOrWhiteSpace(suggested) && (activeExisting is null || string.IsNullOrWhiteSpace(nameBox.Text)))
                    nameBox.Text = suggested;

                // Auto-match category if an existing local category matches
                if (!string.IsNullOrWhiteSpace(external.Category))
                {
                    var matchCat = categories.FirstOrDefault(c =>
                        external.Category.Contains(c.Name, StringComparison.OrdinalIgnoreCase)
                        || c.Name.Contains(external.Category, StringComparison.OrdinalIgnoreCase));
                    if (matchCat is not null) catCombo.SelectedValue = matchCat.CategoryId;
                }

                // Strict regex unit matching from package size (prevents "10 bags" -> G or "salt" -> L)
                if (!string.IsNullOrWhiteSpace(external.PackageSize))
                {
                    var unitMatch = System.Text.RegularExpressions.Regex.Match(
                        external.PackageSize.ToLowerInvariant(),
                        @"\b\d+(?:[.,]\d+)?\s*(ml|kg|g|l)\b");
                    if (unitMatch.Success)
                    {
                        var unitCode = unitMatch.Groups[1].Value.ToUpperInvariant();
                        var matchUnit = units.FirstOrDefault(u => string.Equals(u.Code, unitCode, StringComparison.OrdinalIgnoreCase));
                        if (matchUnit is not null) unitCombo.SelectedValue = matchUnit.UnitId;
                    }
                }

                var attribution = detailed.Attributions.Count > 0
                    ? string.Join(" | ", detailed.Attributions)
                    : (external.AttributionText ?? string.Empty);

                infoBox.Text = $"Format: {analysis.Summary}  |  GTIN-14: {external.Gtin14 ?? analysis.NormalizedGtin14 ?? "-"}\r\n"
                    + $"Source: {external.Source}{(detailed.FromCache ? " (Cached)" : "")}  |  Brand: {external.Brand ?? "-"}  |  Size: {external.PackageSize ?? "-"}\r\n"
                    + $"Origin/Mfg: {external.CountryOfOrigin ?? external.Manufacturer ?? "-"}  |  Ingredients: {external.Ingredients ?? "-"}\r\n"
                    + $"{attribution}";

                lookupStatusLabel.ForeColor = XonitTheme.SuccessText;
                lookupStatusLabel.Text = $"Auto-filled from {external.Source}! Type Cost → Enter → Price → Enter.";
                costBox.Focus();
                costBox.SelectAll();
            }
            finally
            {
                lookupBtn.Enabled = true;
                retryBtn.Enabled = true;
            }
        }

        async Task SaveProductAsync(bool scanNext)
        {
            try
            {
                if (!decimal.TryParse(costBox.Text, out var cost) || cost < 0m)
                {
                    MessageBox.Show("Cost price must be a valid number (0 or greater).", "Invalid Cost Price", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    costBox.Focus();
                    costBox.SelectAll();
                    return;
                }
                if (!decimal.TryParse(priceBox.Text, out var price) || price < 0m)
                {
                    MessageBox.Show("Selling price must be a valid number (0 or greater).", "Invalid Selling Price", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    priceBox.Focus();
                    priceBox.SelectAll();
                    return;
                }
                if (!decimal.TryParse(reorderBox.Text, out var reorder) || reorder < 0m)
                {
                    MessageBox.Show("Reorder level must be a valid number (0 or greater).", "Invalid Reorder Level", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    reorderBox.Focus();
                    reorderBox.SelectAll();
                    return;
                }
                if (!decimal.TryParse(qtyBox.Text, out var stockQty) || stockQty < 0m)
                {
                    MessageBox.Show("Opening / Add Stock quantity must be 0 or greater.", "Invalid Quantity", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    qtyBox.Focus();
                    qtyBox.SelectAll();
                    return;
                }
                long savedProductId;
                if (activeExisting is null)
                {
                    savedProductId = await _services.ProductService.CreateProductAsync(new Product
                    {
                        ProductName = nameBox.Text,
                        Sku = skuBox.Text,
                        PrimaryBarcode = barcodeBox.Text,
                        CostPriceMinor = Money.ToMinorUnits(cost),
                        SellingPriceMinor = Money.ToMinorUnits(price),
                        ReorderLevelMilli = Quantity.ToMilliUnits(Math.Max(0m, reorder)),
                        CategoryId = (long)catCombo.SelectedValue!,
                        UnitId = (long)unitCombo.SelectedValue!
                    });
                }
                else
                {
                    activeExisting.ProductName = nameBox.Text;
                    activeExisting.Sku = skuBox.Text;
                    activeExisting.PrimaryBarcode = barcodeBox.Text;
                    activeExisting.CostPriceMinor = Money.ToMinorUnits(cost);
                    activeExisting.SellingPriceMinor = Money.ToMinorUnits(price);
                    activeExisting.ReorderLevelMilli = Quantity.ToMilliUnits(Math.Max(0m, reorder));
                    activeExisting.CategoryId = (long)catCombo.SelectedValue!;
                    activeExisting.UnitId = (long)unitCombo.SelectedValue!;
                    await _services.ProductService.UpdateProductAsync(activeExisting);
                    savedProductId = activeExisting.ProductId;
                }

                // Persist enriched external metadata & field provenance to SQLite
                if (lastExternal is not null)
                {
                    await _services.BarcodeIntelligence.SaveExternalMetadataAsync(new RetailPOS.Core.Interfaces.ProductExternalMetadataRecord
                    {
                        ProductId = savedProductId,
                        Provider = lastExternal.Source,
                        ProviderProductId = lastExternal.ProviderProductId,
                        GenericName = lastExternal.GenericName,
                        Brand = lastExternal.Brand,
                        BrandOwner = lastExternal.BrandOwner,
                        Variant = lastExternal.Variant,
                        PackagingType = lastExternal.PackagingType,
                        NetContent = lastExternal.PackageSize,
                        CountryOfOrigin = lastExternal.CountryOfOrigin,
                        CountriesSold = lastExternal.CountriesSold,
                        Description = lastExternal.Description,
                        Ingredients = lastExternal.Ingredients,
                        Allergens = lastExternal.Allergens,
                        NutritionJson = lastExternal.NutritionJson,
                        StorageInstructions = lastExternal.StorageInstructions,
                        ImageUrl = lastExternal.ImageUrl,
                        Manufacturer = lastExternal.Manufacturer,
                        FieldProvenanceJson = lastExternal.FieldProvenance is null ? null : System.Text.Json.JsonSerializer.Serialize(lastExternal.FieldProvenance),
                        RawMetadataJson = lastExternal.RawMetadataJson,
                        AttributionText = lastExternal.AttributionText,
                        RetrievedAtUtc = DateTime.UtcNow
                    });
                }

                // Persist manual lock state for external metadata protection
                await _services.BarcodeIntelligence.SetManualLockAsync(savedProductId, lockMetaCheck.Checked);

                // Optional opening / top-up stock batch so item is immediately sellable at POS
                var stockMilli = Quantity.ToMilliUnits(stockQty);
                if (stockMilli > 0)
                {
                    var batchPrefix = activeExisting is null ? "OPEN" : "TOPUP";
                    await _services.InventoryService.ReceiveBatchAsync(new StockBatch
                    {
                        BatchNumber = $"{batchPrefix}-{DateTime.Now:yyyyMMdd-HHmmss}-{savedProductId}",
                        ProductId = savedProductId,
                        ReceivedQuantityMilli = stockMilli,
                        UnitCostMinor = Money.ToMinorUnits(Math.Max(0m, cost)),
                        ReceivedAtUtc = DateTime.UtcNow
                    }, _currentUserId);
                }

                _lastSavedProduct = new LastSavedProductTemplate(
                    nameBox.Text.Trim(),
                    Money.ToMinorUnits(cost),
                    Money.ToMinorUnits(price),
                    Quantity.ToMilliUnits(Math.Max(0m, reorder)),
                    (long)catCombo.SelectedValue!,
                    (long)unitCombo.SelectedValue!);

                savedAny = true;
                if (scanNext && existing is null)
                {
                    addedCount++;
                    var savedName = nameBox.Text.Trim();
                    activeExisting = null;
                    lastExternal = null;
                    barcodeBox.Clear();
                    nameBox.Clear();
                    skuBox.Clear();
                    costBox.Text = "0.00";
                    priceBox.Text = "0.00";
                    qtyBox.Text = "0";
                    qtyLabel.Text = "OPENING STOCK";
                    infoBox.Clear();
                    sessionCountLabel.Text = $"Added this session: {addedCount}";
                    lookupStatusLabel.ForeColor = XonitTheme.SuccessText;
                    lookupStatusLabel.Text = stockMilli > 0
                        ? $"Saved '{savedName}' (+{Quantity.Format(stockMilli)} stock)! Scan next barcode."
                        : $"Saved '{savedName}'! Ready — scan next barcode.";
                    barcodeBox.Focus();
                    return;
                }

                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (RetailPOS.Core.Exceptions.DuplicateKeyException ex)
            {
                lookupStatusLabel.ForeColor = XonitTheme.Warning;
                lookupStatusLabel.Text = $"Item already added: {ex.Message}";
                MessageBox.Show($"Item already added!\n\n{ex.Message}", "Item Already Added", MessageBoxButtons.OK, MessageBoxIcon.Information);
                barcodeBox.Focus();
                barcodeBox.SelectAll();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        lookupBtn.Click += async (_, _) => await RunSmartLookupAsync(forceRefresh: false);
        retryBtn.Click += async (_, _) => await RunSmartLookupAsync(forceRefresh: true);
        barcodeBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await RunSmartLookupAsync(forceRefresh: false);
            }
        };
        nameBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                costBox.Focus();
                costBox.SelectAll();
            }
        };
        costBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                priceBox.Focus();
                priceBox.SelectAll();
            }
        };
        priceBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                qtyBox.Focus();
                qtyBox.SelectAll();
            }
        };
        qtyBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await SaveProductAsync(scanNext: existing is null);
            }
        };

        var loadImageBtn = XonitTheme.CreateSecondaryButton("Load Image", 36);
        loadImageBtn.Location = new Point(24, 444);
        loadImageBtn.Width = 122;
        loadImageBtn.Click += async (_, _) =>
        {
            var code = barcodeBox.Text.Trim();
            var url = lastExternal?.ImageUrl;
            if (string.IsNullOrWhiteSpace(url) && existing is not null)
            {
                var metas = await _services.BarcodeIntelligence.GetExternalMetadataForProductAsync(existing.ProductId);
                url = metas.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m.ImageUrl))?.ImageUrl;
            }
            if (string.IsNullOrWhiteSpace(url))
            {
                MessageBox.Show("No remote image URL found for this product. Run Smart Lookup first.", "Product Image", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            loadImageBtn.Enabled = false;
            try
            {
                var path = await _services.ImageCache.DownloadOnDemandAsync(code, url);
                if (path is null || !File.Exists(path))
                {
                    MessageBox.Show("Could not download image (offline or exceeds 2 MB limit).", "Product Image", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                using var imgDlg = XonitTheme.CreateModalDialog($"Product Image — {nameBox.Text}", 360, 360);
                var pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
                using var fs = File.OpenRead(path);
                pic.Image = Image.FromStream(fs);
                imgDlg.Controls.Add(pic);
                imgDlg.ShowDialog(dlg);
            }
            finally
            {
                loadImageBtn.Enabled = true;
            }
        };

        if (existing is not null)
        {
            var existingMetas = await _services.BarcodeIntelligence.GetExternalMetadataForProductAsync(existing.ProductId);
            lockMetaCheck.Checked = existingMetas.Any(m => m.IsManuallyLocked);
        }

        var cloneBtn = XonitTheme.CreateSecondaryButton("Clone Last", 36);
        cloneBtn.Location = new Point(155, 444);
        cloneBtn.Width = 186;
        cloneBtn.Enabled = existing is null && _lastSavedProduct is not null;
        cloneBtn.Click += (_, _) =>
        {
            if (_lastSavedProduct is null) return;
            nameBox.Text = _lastSavedProduct.ProductName;
            costBox.Text = Money.FromMinorUnits(_lastSavedProduct.CostPriceMinor).ToString("0.00");
            priceBox.Text = Money.FromMinorUnits(_lastSavedProduct.SellingPriceMinor).ToString("0.00");
            reorderBox.Text = Quantity.FromMilliUnits(_lastSavedProduct.ReorderLevelMilli).ToString("0.###");
            catCombo.SelectedValue = _lastSavedProduct.CategoryId;
            unitCombo.SelectedValue = _lastSavedProduct.UnitId;
            lookupStatusLabel.ForeColor = XonitTheme.Primary;
            lookupStatusLabel.Text = "Cloned last product fields — adjust barcode, variant name, or price.";
            barcodeBox.Focus();
            barcodeBox.SelectAll();
        };

        var searchWebBtn = XonitTheme.CreateSecondaryButton("Search Web", 36);
        searchWebBtn.Location = new Point(350, 444);
        searchWebBtn.Width = 186;
        searchWebBtn.Click += (_, _) =>
        {
            var q = !string.IsNullOrWhiteSpace(barcodeBox.Text) ? barcodeBox.Text.Trim() : nameBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(q))
            {
                MessageBox.Show("Enter or scan a barcode (or product name) first.", "Search Web", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                var url = $"https://www.google.com/search?q={Uri.EscapeDataString(q)}";
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show($"Could not open browser: {ex.Message}", "Search Web", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        var saveNextBtn = XonitTheme.CreatePrimaryButton("Save & Scan Next  (Enter)", 44);
        saveNextBtn.Location = new Point(155, 492);
        saveNextBtn.Width = 228;
        saveNextBtn.Visible = existing is null;
        saveNextBtn.Click += async (_, _) => await SaveProductAsync(scanNext: true);

        var saveCloseBtn = existing is null
            ? XonitTheme.CreateSecondaryButton("Save & Close", 44)
            : XonitTheme.CreatePrimaryButton("Save Changes", 44);
        saveCloseBtn.Location = existing is null ? new Point(392, 492) : new Point(155, 492);
        saveCloseBtn.Width = existing is null ? 144 : 381;
        saveCloseBtn.Click += async (_, _) => await SaveProductAsync(scanNext: false);

        genBarcodeBtn.Click += async (_, _) =>
        {
            var generated = await _services.ProductService.GenerateUniqueInternalBarcodeAsync();
            barcodeBox.Text = generated;
            lookupStatusLabel.Text = $"Generated unique EAN-13: {InternalBarcodeGenerator.FormatEan13HumanReadable(generated)}";
            lookupStatusLabel.ForeColor = XonitTheme.SuccessText;
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Primary Barcode", 24, 26), barcodeBox, genBarcodeBtn, lookupBtn, retryBtn,
            lookupStatusLabel,
            XonitTheme.CreateFieldLabel("Product Name", 24, 86), nameBox,
            XonitTheme.CreateFieldLabel("SKU", 24, 122), skuBox,
            XonitTheme.CreateFieldLabel("Cost Price", 24, 158), costBox, marginLabel,
            XonitTheme.CreateFieldLabel("Selling Price", 24, 194), priceBox, sessionCountLabel,
            XonitTheme.CreateFieldLabel("Reorder Level", 24, 230), reorderBox, qtyLabel, qtyBox,
            XonitTheme.CreateFieldLabel("Category", 24, 266), catCombo,
            XonitTheme.CreateFieldLabel("Unit", 24, 302), unitCombo,
            infoBox,
            loadImageBtn, cloneBtn, searchWebBtn,
            lockMetaCheck, saveNextBtn, saveCloseBtn
        });
        dlg.Shown += (_, _) => barcodeBox.Focus();

        dlg.ShowDialog(this);
        if (savedAny)
            await LoadProductsAsync();
    }

    private async Task OpenBarcodesDialogAsync(Product product)
    {
        using var dlg = XonitTheme.CreateModalDialog($"Barcodes — {product.ProductName}", 420, 320);
        var list = new ListBox { Location = new Point(20, 20), Size = new Size(376, 170), Font = XonitTheme.MonoFont };
        var newBox = new TextBox { Location = new Point(20, 206), Width = 200, PlaceholderText = "Scan or enter barcode..." };
        var genBtn = XonitTheme.CreateSecondaryButton("Generate", 30);
        genBtn.Location = new Point(226, 202);
        genBtn.Width = 82;
        var addBtn = XonitTheme.CreatePrimaryButton("Add", 30);
        addBtn.Location = new Point(314, 202);
        addBtn.Width = 82;
        var delBtn = XonitTheme.CreateDangerButton("Remove Selected", 34);
        delBtn.Location = new Point(20, 250);
        delBtn.Width = 160;
        var closeBtn = XonitTheme.CreateSecondaryButton("Close", 34);
        closeBtn.Location = new Point(288, 250);
        closeBtn.Width = 108;
        closeBtn.DialogResult = DialogResult.OK;

        IReadOnlyList<ProductBarcode> barcodes = Array.Empty<ProductBarcode>();
        async Task RefreshList()
        {
            barcodes = await _services.Products.GetBarcodesAsync(product.ProductId);
            list.Items.Clear();
            foreach (var b in barcodes) list.Items.Add(b.IsPrimary ? $"{b.Barcode}  (Primary)" : b.Barcode);
        }

        addBtn.Click += async (_, _) =>
        {
            try
            {
                await _services.ProductService.AddBarcodeAsync(product.ProductId, newBox.Text, isPrimary: false);
                newBox.Clear();
                await RefreshList();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        delBtn.Click += async (_, _) =>
        {
            if (list.SelectedIndex < 0 || list.SelectedIndex >= barcodes.Count) return;
            await _services.Products.RemoveBarcodeAsync(barcodes[list.SelectedIndex].BarcodeId);
            await RefreshList();
        };

        genBtn.Click += async (_, _) =>
        {
            try
            {
                var generated = await _services.ProductService.GenerateUniqueInternalBarcodeAsync();
                await _services.ProductService.AddBarcodeAsync(product.ProductId, generated, isPrimary: barcodes.Count == 0);
                newBox.Text = generated;
                await RefreshList();
                MessageBox.Show($"Generated & saved internal EAN-13 barcode:\n{generated}", "Barcode Generated", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[] { list, newBox, genBtn, addBtn, delBtn, closeBtn });
        await RefreshList();
        dlg.ShowDialog(this);
        await LoadProductsAsync();
    }

    private async Task OpenCategoriesDialogAsync()
    {
        using var dlg = XonitTheme.CreateModalDialog("Manage Categories", 400, 320);
        var list = new ListBox { Location = new Point(20, 20), Size = new Size(356, 175) };
        var nameBox = new TextBox { Location = new Point(20, 210), Width = 246, PlaceholderText = "New category name..." };
        var addBtn = XonitTheme.CreatePrimaryButton("Add", 30);
        addBtn.Location = new Point(274, 206);
        addBtn.Width = 102;
        var closeBtn = XonitTheme.CreateSecondaryButton("Close", 34);
        closeBtn.Location = new Point(274, 252);
        closeBtn.Width = 102;
        closeBtn.DialogResult = DialogResult.OK;

        async Task RefreshCats()
        {
            var cats = await _services.ProductService.GetCategoriesAsync();
            list.Items.Clear();
            foreach (var c in cats) list.Items.Add(c.Name);
        }

        addBtn.Click += async (_, _) =>
        {
            try
            {
                await _services.ProductService.CreateCategoryAsync(nameBox.Text);
                nameBox.Clear();
                await RefreshCats();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[] { list, nameBox, addBtn, closeBtn });
        await RefreshCats();
        dlg.ShowDialog(this);
        await LoadCategoryDropdownAsync();
    }

    private async Task OpenCsvImportPreviewAsync()
    {
        using var ofd = new OpenFileDialog { Filter = "CSV Files (*.csv)|*.csv", Title = "Select Product CSV (Dry-Run Validation)" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        var content = await File.ReadAllTextAsync(ofd.FileName);
        var existingProducts = await _services.ProductService.GetAllForExportAsync(includeInactive: true);
        var existingSkus = existingProducts.Select(p => p.Sku).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingBarcodes = existingProducts
            .Where(p => !string.IsNullOrWhiteSpace(p.PrimaryBarcode))
            .Select(p => p.PrimaryBarcode!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var res = CsvProductImportService.ParseAndValidate(content, existingSkus, existingBarcodes);
        var errors = res.Errors.ToList();
        var validRows = new List<CsvProductRow>(res.ValidRows.Count);
        foreach (var row in res.ValidRows)
        {
            var rowFailed = false;
            if (await _services.Products.SkuExistsAsync(row.Sku))
            {
                errors.Add($"Row {row.RowNumber}: SKU '{row.Sku}' already exists in the database.");
                rowFailed = true;
            }
            if (!string.IsNullOrWhiteSpace(row.Barcode) && await _services.Products.BarcodeExistsAsync(row.Barcode))
            {
                errors.Add($"Row {row.RowNumber}: Barcode '{row.Barcode}' already exists in the database.");
                rowFailed = true;
            }
            if (!rowFailed)
                validRows.Add(row);
        }

        var summary = $"CSV Dry-Run Validation Complete:\n\nValid rows ready to import: {validRows.Count}\nValidation errors: {errors.Count}";
        if (errors.Count > 0)
            summary += "\n\nFirst errors:\n" + string.Join("\n", errors.Take(8));

        if (validRows.Count == 0 || MessageBox.Show(summary + "\n\nImport valid rows now?", "CSV Import Preview", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            if (validRows.Count == 0)
                MessageBox.Show(summary, "CSV Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var cats = (await _services.ProductService.GetCategoriesAsync(includeInactive: true)).ToList();
        var units = (await _services.ProductService.GetUnitsAsync()).ToList();
        if (units.Count == 0)
        {
            MessageBox.Show("No units are configured in the database.", "CSV Import Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var existingCatNames = cats.Select(c => c.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newCategoryNames = new List<string>();
        var newCatSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var productsToImport = new List<Product>(validRows.Count);

        foreach (var row in validRows)
        {
            var catName = string.IsNullOrWhiteSpace(row.CategoryName)
                ? (cats.Count > 0 ? cats[0].Name : "General")
                : row.CategoryName.Trim();

            var existingCat = cats.FirstOrDefault(c => string.Equals(c.Name.Trim(), catName, StringComparison.OrdinalIgnoreCase));
            if (existingCat is null && !existingCatNames.Contains(catName) && newCatSet.Add(catName))
                newCategoryNames.Add(catName);

            var unit = units.FirstOrDefault(u => string.Equals(u.Code, row.UnitCode, StringComparison.OrdinalIgnoreCase)) ?? units[0];
            productsToImport.Add(new Product
            {
                Sku = row.Sku,
                ProductName = row.ProductName,
                PrimaryBarcode = row.Barcode,
                CategoryId = existingCat?.CategoryId ?? 0,
                CategoryName = existingCat is null ? catName : existingCat.Name,
                UnitId = unit.UnitId,
                UnitCode = unit.Code,
                CostPriceMinor = Money.ToMinorUnits(row.CostPrice),
                SellingPriceMinor = Money.ToMinorUnits(row.SellingPrice),
                ReorderLevelMilli = Quantity.ToMilliUnits(row.ReorderLevel),
                IsActive = true
            });
        }

        try
        {
            var imported = await _services.Products.BulkImportProductsAsync(productsToImport, newCategoryNames);
            var createdCats = newCategoryNames.Count;
            if (createdCats > 0) await LoadCategoryDropdownAsync();
            MessageBox.Show(
                createdCats > 0
                    ? $"Imported {imported} product(s) and auto-created {createdCats} new category(ies)."
                    : $"Imported {imported} product(s) successfully.",
                "CSV Import Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await LoadProductsAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"CSV import failed (no partial rows were saved):\n\n{ex.Message}", "CSV Import Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void DownloadSampleCsvTemplate()
    {
        using var sfd = new SaveFileDialog
        {
            Filter = "CSV File (*.csv)|*.csv",
            FileName = "XONIT_Product_Import_Template.csv",
            Title = "Save Sample Product CSV Template"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        var sample = "SKU,ProductName,Barcode,Category,Unit,CostPrice,SellingPrice,ReorderLevel\r\n" +
                     "ELC-001,USB-C Data Cable 1m,8901234567890,Electronics,PCS,250.00,450.00,10\r\n" +
                     "GRC-001,Red Rice 1kg,4791234567891,Groceries & Staples,KG,190.00,240.00,15\r\n";
        File.WriteAllText(sfd.FileName, sample);
        MessageBox.Show($"Sample CSV template saved to:\n{sfd.FileName}\n\nMissing categories are auto-created when importing.", "Sample CSV Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task OpenPrintLabelDialogAsync(Product product)
    {
        var labelCfg = await _services.LoadBarcodeLabelSettingsAsync();
        var storeName = (await _services.GetStoreProfileAsync()).StoreName;
        var activeBarcode = !string.IsNullOrWhiteSpace(product.PrimaryBarcode)
            ? product.PrimaryBarcode
            : await _services.ProductService.GenerateUniqueInternalBarcodeAsync();
        var isGenerated = string.IsNullOrWhiteSpace(product.PrimaryBarcode);

        using var dlg = XonitTheme.CreateModalDialog($"Barcode Generator & Label Print — {product.Sku}", 640, 540);
        var barcodeBox = new TextBox { Location = new Point(140, 20), Width = 220, Text = activeBarcode, Font = XonitTheme.MonoFont };
        var genBtn = XonitTheme.CreateSecondaryButton("Generate EAN-13", 30);
        genBtn.Location = new Point(368, 17);
        genBtn.Width = 126;

        var saveToProductBtn = XonitTheme.CreateSecondaryButton("Save to Product", 30);
        saveToProductBtn.Location = new Point(500, 17);
        saveToProductBtn.Width = 116;
        saveToProductBtn.Enabled = isGenerated;

        var copiesBox = new NumericUpDown { Location = new Point(140, 58), Width = 72, Minimum = 1, Maximum = 500, Value = 1 };
        var sizeCombo = new ComboBox { Location = new Point(296, 58), Width = 116, DropDownStyle = ComboBoxStyle.DropDownList };
        sizeCombo.Items.AddRange(new object[]
        {
            BarcodeLabelSettings.Preset50x25,
            BarcodeLabelSettings.Preset50x30,
            BarcodeLabelSettings.Preset40x30,
            BarcodeLabelSettings.Preset38x25,
            BarcodeLabelSettings.Preset35x25,
            BarcodeLabelSettings.Preset60x40,
            BarcodeLabelSettings.PresetCustom
        });
        sizeCombo.SelectedItem = sizeCombo.Items.Contains(labelCfg.SizePreset) ? labelCfg.SizePreset : BarcodeLabelSettings.PresetCustom;

        var wBox = new NumericUpDown { Location = new Point(422, 58), Width = 60, Minimum = 20, Maximum = 210, Value = Math.Clamp(labelCfg.WidthMm, 20, 210) };
        var hBox = new NumericUpDown { Location = new Point(490, 58), Width = 60, Minimum = 12, Maximum = 297, Value = Math.Clamp(labelCfg.HeightMm, 12, 297) };
        var gapBox = new NumericUpDown { Location = new Point(558, 58), Width = 58, Minimum = 0, Maximum = 20, DecimalPlaces = 1, Increment = 0.5m, Value = Math.Clamp(labelCfg.GapMm, 0, 20) };

        var targetBox = new TextBox { Location = new Point(140, 96), Width = 476, Text = labelCfg.PrinterTarget, PlaceholderText = "win:Printer Name  or  COM4  or  \\\\.\\USB001  (blank = default Windows printer)" };

        var showStoreChk = new CheckBox { Text = "Store Name", Location = new Point(140, 130), AutoSize = true, Checked = labelCfg.ShowStoreName, Font = XonitTheme.SmallBoldFont };
        var showPriceChk = new CheckBox { Text = "Price", Location = new Point(242, 130), AutoSize = true, Checked = labelCfg.ShowPrice, Font = XonitTheme.SmallBoldFont };
        var showSkuChk = new CheckBox { Text = "SKU", Location = new Point(314, 130), AutoSize = true, Checked = labelCfg.ShowSku, Font = XonitTheme.SmallBoldFont };
        var showDigitsChk = new CheckBox { Text = "Digits", Location = new Point(376, 130), AutoSize = true, Checked = labelCfg.ShowBarcodeText, Font = XonitTheme.SmallBoldFont };
        var formatHint = new Label { Location = new Point(444, 131), Size = new Size(172, 18), ForeColor = XonitTheme.TextSecondary, Font = XonitTheme.SmallFont, TextAlign = ContentAlignment.MiddleRight };

        var previewHost = XonitTheme.CreateCard(new Padding(6));
        previewHost.Location = new Point(24, 160);
        previewHost.Size = new Size(592, 294);
        var previewPic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
        previewHost.Controls.Add(previewPic);

        BarcodeLabelSettings BuildSettings() => labelCfg with
        {
            PrinterTarget = targetBox.Text.Trim(),
            SizePreset = sizeCombo.SelectedItem?.ToString() ?? BarcodeLabelSettings.PresetCustom,
            WidthMm = wBox.Value,
            HeightMm = hBox.Value,
            GapMm = gapBox.Value,
            ShowStoreName = showStoreChk.Checked,
            ShowPrice = showPriceChk.Checked,
            ShowSku = showSkuChk.Checked,
            ShowBarcodeText = showDigitsChk.Checked
        };

        void RefreshPreview()
        {
            var code = barcodeBox.Text.Trim();
            if (string.IsNullOrEmpty(code)) code = product.Sku;
            var cfg = BuildSettings();
            formatHint.Text = InternalBarcodeGenerator.IsValidEan13(code) ? "Format: EAN-13 (GS1)" : "Format: Code 128B";
            var aspect = (float)Math.Max(20m, cfg.WidthMm) / (float)Math.Max(12m, cfg.HeightMm);
            var pw = Math.Clamp((int)Math.Round(260 * aspect), 280, 560);
            var ph = Math.Clamp((int)Math.Round(pw / aspect), 140, 276);
            var old = previewPic.Image;
            previewPic.Image = RetailPOS.Desktop.Hardware.BarcodeLabelRenderer.RenderLabelBitmap(
                product.ProductName, code, product.SellingPriceMinor, pw, ph,
                sku: product.Sku,
                storeName: cfg.ShowStoreName ? storeName : null,
                showPrice: cfg.ShowPrice,
                showSku: cfg.ShowSku,
                showBarcodeText: cfg.ShowBarcodeText);
            old?.Dispose();
        }

        sizeCombo.SelectedIndexChanged += (_, _) =>
        {
            var preset = sizeCombo.SelectedItem?.ToString() ?? BarcodeLabelSettings.PresetCustom;
            if (preset != BarcodeLabelSettings.PresetCustom)
            {
                var (w, h) = BarcodeLabelSettings.GetPresetDimensions(preset);
                wBox.Value = w;
                hBox.Value = h;
            }
            RefreshPreview();
        };
        barcodeBox.TextChanged += (_, _) => { saveToProductBtn.Enabled = true; RefreshPreview(); };
        foreach (var num in new[] { wBox, hBox, gapBox }) num.ValueChanged += (_, _) => RefreshPreview();
        foreach (var chk in new[] { showStoreChk, showPriceChk, showSkuChk, showDigitsChk }) chk.CheckedChanged += (_, _) => RefreshPreview();
        RefreshPreview();

        genBtn.Click += async (_, _) =>
        {
            barcodeBox.Text = await _services.ProductService.GenerateUniqueInternalBarcodeAsync();
            saveToProductBtn.Enabled = true;
            RefreshPreview();
        };
        saveToProductBtn.Click += async (_, _) =>
        {
            try
            {
                var code = barcodeBox.Text.Trim();
                await _services.ProductService.SetPrimaryBarcodeSafeAsync(product.ProductId, code);
                product.PrimaryBarcode = code;
                saveToProductBtn.Enabled = false;
                MessageBox.Show($"Barcode '{code}' saved as primary for '{product.ProductName}'.", "Barcode Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
                await LoadProductsAsync();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Save Barcode Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        var printBtn = XonitTheme.CreatePrimaryButton("Print Label", 40);
        printBtn.Location = new Point(24, 472);
        printBtn.Width = 176;
        printBtn.Click += async (_, _) =>
        {
            var code = barcodeBox.Text.Trim();
            var cfg = BuildSettings();
            await _services.SaveBarcodeLabelSettingsAsync(cfg);
            try
            {
                if (string.IsNullOrWhiteSpace(cfg.PrinterTarget) || cfg.PrinterTarget.StartsWith("win:", StringComparison.OrdinalIgnoreCase))
                {
                    var winPrinter = cfg.PrinterTarget.StartsWith("win:", StringComparison.OrdinalIgnoreCase) ? cfg.PrinterTarget[4..].Trim() : string.Empty;
                    await RetailPOS.Desktop.Hardware.BarcodeLabelRenderer.PrintWindowsLabelAsync(
                        winPrinter, product.ProductName, code, product.SellingPriceMinor, (int)copiesBox.Value, cfg, product.Sku, storeName);
                }
                else
                {
                    if (InternalBarcodeGenerator.HasNonAscii(product.ProductName))
                    {
                        if (MessageBox.Show("Product name contains non-ASCII characters (Sinhala/Tamil). TSPL printers print ASCII only and may show '???'.\nContinue anyway? (Tip: use 'win:<Printer>' for full Unicode labels.)", "Unicode Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                            return;
                    }
                    var req = new BarcodeLabelRequest(product.ProductName, product.Sku, code, product.SellingPriceMinor);
                    await new TsplLabelPrinter(cfg.PrinterTarget).PrintCalibratedLabelAsync(
                        req, (int)copiesBox.Value, cfg, storeName);
                }
                MessageBox.Show($"Printed {(int)copiesBox.Value} barcode label(s).", "Label Printed", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show($"Label print failed: {ex.Message}", "Print Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };

        var savePngBtn = XonitTheme.CreateSecondaryButton("Save 300-DPI PNG", 40);
        savePngBtn.Location = new Point(212, 472);
        savePngBtn.Width = 152;
        savePngBtn.Click += async (_, _) =>
        {
            var cfg = BuildSettings();
            await _services.SaveBarcodeLabelSettingsAsync(cfg);
            using var sfd = new SaveFileDialog { Filter = "PNG Barcode Image (*.png)|*.png", FileName = $"Barcode_{product.Sku}.png" };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;
            RetailPOS.Desktop.Hardware.BarcodeLabelRenderer.SaveLabelPng(sfd.FileName, product.ProductName, barcodeBox.Text.Trim(), product.SellingPriceMinor, cfg, product.Sku, storeName, dpi: 300);
            MessageBox.Show($"300-DPI barcode image saved to:\n{sfd.FileName}", "Saved PNG", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        var saveTsplBtn = XonitTheme.CreateSecondaryButton("Save .TSPL", 40);
        saveTsplBtn.Location = new Point(376, 472);
        saveTsplBtn.Width = 120;
        saveTsplBtn.Click += async (_, _) =>
        {
            var cfg = BuildSettings();
            await _services.SaveBarcodeLabelSettingsAsync(cfg);
            var req = new BarcodeLabelRequest(product.ProductName, product.Sku, barcodeBox.Text.Trim(), product.SellingPriceMinor);
            using var sfd = new SaveFileDialog { Filter = "TSPL Label File (*.tspl)|*.tspl", FileName = $"Label_{product.Sku}.tspl" };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;
            File.WriteAllText(sfd.FileName, BarcodeLabelFormatter.BuildCalibratedTsplCommand(req, (int)copiesBox.Value, cfg, storeName));
            MessageBox.Show($"TSPL label command saved to:\n{sfd.FileName}", "Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        var closeBtn = XonitTheme.CreateSecondaryButton("Close", 40);
        closeBtn.Location = new Point(508, 472);
        closeBtn.Width = 108;
        closeBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("BARCODE", 24, 24), barcodeBox, genBtn, saveToProductBtn,
            XonitTheme.CreateFieldLabel("COPIES", 24, 62), copiesBox,
            XonitTheme.CreateFieldLabel("SIZE / GAP", 222, 62), sizeCombo, wBox, hBox, gapBox,
            XonitTheme.CreateFieldLabel("PRINTER TARGET", 24, 100), targetBox,
            showStoreChk, showPriceChk, showSkuChk, showDigitsChk, formatHint,
            previewHost,
            printBtn, savePngBtn, saveTsplBtn, closeBtn
        });
        dlg.Disposed += (_, _) => previewPic.Image?.Dispose();
        dlg.ShowDialog(this);
    }

    private async Task OpenBatchLabelsDialogAsync()
    {
        var labelCfg = await _services.LoadBarcodeLabelSettingsAsync();
        var storeName = (await _services.GetStoreProfileAsync()).StoreName;

        using var dlg = XonitTheme.CreateModalDialog("Barcode & Sticker Studio — Search, Generate & Print", 1020, 620);

        // Top search & filter bar (queries ENTIRE database, not just current page!)
        var searchBox = new TextBox { Location = new Point(20, 18), Width = 280, PlaceholderText = "Search name, SKU, or scan barcode..." };
        var searchBtn = XonitTheme.CreatePrimaryButton("Search", 30);
        searchBtn.Location = new Point(308, 15);
        searchBtn.Width = 84;
        var missingOnlyChk = new CheckBox { Text = "Missing Barcode Only", Location = new Point(404, 21), AutoSize = true, Font = XonitTheme.SmallBoldFont };
        var genMissingBtn = XonitTheme.CreateSecondaryButton("Generate Missing", 30);
        genMissingBtn.Location = new Point(570, 15);
        genMissingBtn.Width = 148;
        var setAllQtyBox = new NumericUpDown { Location = new Point(792, 17), Width = 64, Minimum = 1, Maximum = 999, Value = Math.Clamp(labelCfg.DefaultCopies, 1, 999) };
        var setAllBtn = XonitTheme.CreateSecondaryButton("Set All", 30);
        setAllBtn.Location = new Point(862, 15);
        setAllBtn.Width = 70;
        var settingsBtn = XonitTheme.CreateSecondaryButton("Settings", 30);
        settingsBtn.Location = new Point(938, 15);
        settingsBtn.Width = 72;

        // Mode bar: Thermal Roll vs Custom Sheet / A4
        var modeCombo = new ComboBox { Location = new Point(108, 56), Width = 228, DropDownStyle = ComboBoxStyle.DropDownList };
        modeCombo.Items.AddRange(new object[] { "Thermal Roll / Label Printer", "Custom Sheet / A4 Page" });
        modeCombo.SelectedIndex = 0;

        var sheetCombo = new ComboBox { Location = new Point(430, 56), Width = 178, DropDownStyle = ComboBoxStyle.DropDownList, Enabled = false };
        sheetCombo.Items.AddRange(new object[]
        {
            BarcodeLabelSettings.SheetA4_3x8,
            BarcodeLabelSettings.SheetA4_4x10,
            BarcodeLabelSettings.SheetA4_2x7,
            BarcodeLabelSettings.SheetA4_5x13,
            BarcodeLabelSettings.SheetCustom
        });
        sheetCombo.SelectedItem = sheetCombo.Items.Contains(labelCfg.SheetPreset) ? labelCfg.SheetPreset : BarcodeLabelSettings.SheetA4_3x8;

        var targetBox = new TextBox { Location = new Point(682, 56), Width = 326, Text = labelCfg.PrinterTarget, PlaceholderText = "win:Printer Name  or  COM3  or  \\\\.\\USB001" };

        // Left: Searchable product grid with editable Copies
        var gridHost = XonitTheme.CreateCard(new Padding(1));
        gridHost.Location = new Point(20, 96);
        gridHost.Size = new Size(696, 446);
        var grid = XonitTheme.CreateStyledGrid();
        grid.ReadOnly = false;
        grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Sel", HeaderText = "PRINT", Width = 54 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Sku", HeaderText = "SKU", ReadOnly = true, Width = 88 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "PRODUCT NAME", ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Barcode", HeaderText = "BARCODE", ReadOnly = true, Width = 132 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Price", HeaderText = "PRICE", ReadOnly = true, Width = 84 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Copies", HeaderText = "QTY", Width = 60 });
        gridHost.Controls.Add(grid);

        // Right: Live Sticker Preview
        var previewCard = XonitTheme.CreateCard(new Padding(10));
        previewCard.Location = new Point(728, 96);
        previewCard.Size = new Size(280, 446);
        var prevHdr = new Label { Text = "LIVE STICKER PREVIEW", Dock = DockStyle.Top, Height = 22, Font = XonitTheme.SmallBoldFont, ForeColor = XonitTheme.TextSecondary };
        var prevMeta = new Label { Text = "", Dock = DockStyle.Top, Height = 34, Font = XonitTheme.SmallFont, ForeColor = XonitTheme.Primary };
        var prevPic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        var prevNote = new Label { Text = "Select a row to preview.\nProducts without a barcode show '(Missing)'. Click 'Generate Missing' to create & save unique EAN-13 codes.", Dock = DockStyle.Bottom, Height = 56, Font = XonitTheme.SmallFont, ForeColor = XonitTheme.TextSecondary };
        previewCard.Controls.Add(prevPic);
        previewCard.Controls.Add(prevNote);
        previewCard.Controls.Add(prevMeta);
        previewCard.Controls.Add(prevHdr);

        var loadedProducts = new List<Product>();

        void UpdatePreviewForRow(int rowIdx)
        {
            if (rowIdx < 0 || rowIdx >= loadedProducts.Count) return;
            var p = loadedProducts[rowIdx];
            var hasBarcode = !string.IsNullOrWhiteSpace(p.PrimaryBarcode);
            var code = hasBarcode ? p.PrimaryBarcode!.Trim() : string.Empty;
            prevMeta.Text = hasBarcode
                ? $"{labelCfg.WidthMm:0.#}×{labelCfg.HeightMm:0.#}mm · {labelCfg.Dpi} DPI · {labelCfg.LabelsPerRow}-up\n{(InternalBarcodeGenerator.IsValidEan13(code) ? "EAN-13 (GS1)" : "Code 128B")}"
                : $"{labelCfg.WidthMm:0.#}×{labelCfg.HeightMm:0.#}mm · {labelCfg.Dpi} DPI · {labelCfg.LabelsPerRow}-up\nNo barcode — generate first";
            var aspect = (float)Math.Max(15m, labelCfg.WidthMm) / (float)Math.Max(10m, labelCfg.HeightMm);
            var pw = Math.Clamp((int)Math.Round(180 * aspect), 220, 420);
            var ph = Math.Clamp((int)Math.Round(pw / aspect), 120, 240);
            var old = prevPic.Image;
            prevPic.Image = RetailPOS.Desktop.Hardware.BarcodeLabelRenderer.RenderLabelBitmap(
                p.ProductName, code, p.SellingPriceMinor, pw, ph,
                sku: p.Sku,
                storeName: labelCfg.ShowStoreName ? storeName : null,
                showPrice: labelCfg.ShowPrice,
                showSku: labelCfg.ShowSku,
                showBarcodeText: hasBarcode && labelCfg.ShowBarcodeText);
            old?.Dispose();
        }

        async Task ReloadQueueAsync()
        {
            var term = searchBox.Text.Trim();
            var items = (await _services.ProductService.SearchAllForPickerAsync(
                searchText: string.IsNullOrWhiteSpace(term) ? null : term,
                missingBarcodeOnly: missingOnlyChk.Checked,
                includeInactive: false)).ToList();

            loadedProducts.Clear();
            loadedProducts.AddRange(items);
            grid.Rows.Clear();
            var defQty = Math.Clamp(labelCfg.DefaultCopies, 1, 999).ToString();
            foreach (var p in items)
            {
                var hasBarcode = !string.IsNullOrWhiteSpace(p.PrimaryBarcode);
                grid.Rows.Add(
                    hasBarcode && !missingOnlyChk.Checked,
                    p.Sku,
                    p.ProductName,
                    hasBarcode ? p.PrimaryBarcode : "(Missing)",
                    Money.Format(p.SellingPriceMinor),
                    defQty);
            }
            if (loadedProducts.Count > 0)
            {
                UpdatePreviewForRow(0);
            }
            else
            {
                var old = prevPic.Image;
                prevPic.Image = null;
                old?.Dispose();
                prevMeta.Text = "No matching products.";
            }
        }

        grid.SelectionChanged += (_, _) =>
        {
            if (grid.CurrentRow is not null)
                UpdatePreviewForRow(grid.CurrentRow.Index);
        };
        searchBtn.Click += async (_, _) => await ReloadQueueAsync();
        searchBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await ReloadQueueAsync(); searchBox.SelectAll(); }
        };
        missingOnlyChk.CheckedChanged += async (_, _) => await ReloadQueueAsync();
        modeCombo.SelectedIndexChanged += (_, _) => sheetCombo.Enabled = modeCombo.SelectedIndex == 1;
        setAllBtn.Click += (_, _) =>
        {
            var q = ((int)setAllQtyBox.Value).ToString();
            foreach (DataGridViewRow r in grid.Rows) r.Cells["Copies"].Value = q;
        };
        var summaryLbl = new Label { Location = new Point(20, 560), AutoSize = true, Font = XonitTheme.SmallBoldFont, ForeColor = XonitTheme.TextSecondary, Text = "Tip: Products with existing GTIN barcodes keep them unchanged." };
        var showCutGuidesChk = new CheckBox
        {
            Text = "Show Cut Guides",
            Location = new Point(460, 560),
            AutoSize = true,
            Checked = labelCfg.ShowCutGuides,
            Font = XonitTheme.SmallBoldFont
        };

        settingsBtn.Click += async (_, _) =>
        {
            using var sdlg = XonitTheme.CreateModalDialog("Sticker & Barcode Printer Settings", 990, 590);
            var panel = new StickerPrinterSettingsPanel(_services);
            sdlg.Controls.Add(panel);
            sdlg.ShowDialog(dlg);
            labelCfg = await _services.LoadBarcodeLabelSettingsAsync();
            targetBox.Text = labelCfg.PrinterTarget;
            sheetCombo.SelectedItem = sheetCombo.Items.Contains(labelCfg.SheetPreset) ? labelCfg.SheetPreset : BarcodeLabelSettings.SheetA4_3x8;
            showCutGuidesChk.Checked = labelCfg.ShowCutGuides;
            if (grid.CurrentRow is not null) UpdatePreviewForRow(grid.CurrentRow.Index);
        };

        genMissingBtn.Click += async (_, _) =>
        {
            var targets = new List<(int RowIdx, Product Product)>();
            for (var i = 0; i < grid.Rows.Count && i < loadedProducts.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(loadedProducts[i].PrimaryBarcode))
                    targets.Add((i, loadedProducts[i]));
            }
            if (targets.Count == 0)
            {
                MessageBox.Show("All listed products already have a barcode.", "Generate Missing", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show($"Generate unique EAN-13 barcodes and save to database for {targets.Count} product(s) without barcodes?", "Confirm Generation", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var generatedCount = 0;
            var failures = new List<string>();
            foreach (var (rowIdx, p) in targets)
            {
                try
                {
                    var code = await _services.ProductService.GenerateUniqueInternalBarcodeAsync();
                    await _services.ProductService.SetPrimaryBarcodeSafeAsync(p.ProductId, code);
                    p.PrimaryBarcode = code;
                    grid.Rows[rowIdx].Cells["Barcode"].Value = code;
                    grid.Rows[rowIdx].Cells["Sel"].Value = true;
                    generatedCount++;
                }
                catch (Exception ex)
                {
                    _services.Logger.Warning(ex, "Failed to generate/save barcode for product {ProductId} ({Sku}).", p.ProductId, p.Sku);
                    failures.Add($"{p.Sku} ({p.ProductName}): {ex.Message}");
                }
            }
            if (grid.CurrentRow is not null) UpdatePreviewForRow(grid.CurrentRow.Index);
            await LoadProductsAsync();
            if (failures.Count > 0)
            {
                var sample = string.Join("\n", failures.Take(5));
                if (failures.Count > 5)
                    sample += $"\n...and {failures.Count - 5} more.";
                MessageBox.Show(
                    $"Generated and saved {generatedCount} unique barcode(s) to database.\n\n{failures.Count} product(s) failed:\n{sample}",
                    "Barcodes Generated with Warnings",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            else
            {
                MessageBox.Show($"Generated and saved {generatedCount} unique barcode(s) to database.", "Barcodes Generated", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };

        List<BatchLabelEntry> CollectSelected(out int skippedMissingBarcode, out List<string> invalidCopyRows)
        {
            grid.EndEdit();
            var list = new List<BatchLabelEntry>();
            skippedMissingBarcode = 0;
            invalidCopyRows = new List<string>();
            for (var i = 0; i < grid.Rows.Count && i < loadedProducts.Count; i++)
            {
                var row = grid.Rows[i];
                if (row.Cells["Sel"].Value is not true) continue;
                var p = loadedProducts[i];
                var rawCopies = row.Cells["Copies"].Value?.ToString()?.Trim();
                if (!int.TryParse(rawCopies, out var copies) || copies <= 0)
                {
                    invalidCopyRows.Add($"Row {i + 1} ({p.ProductName}): '{rawCopies ?? ""}'");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(p.PrimaryBarcode))
                {
                    skippedMissingBarcode++;
                    continue;
                }
                list.Add(new BatchLabelEntry(p.ProductName, p.Sku, p.PrimaryBarcode.Trim(), p.SellingPriceMinor, copies));
            }
            return list;
        }

        var printBtn = XonitTheme.CreatePrimaryButton("Print Stickers", 42);
        printBtn.Location = new Point(664, 554);
        printBtn.Width = 224;
        printBtn.Click += async (_, _) =>
        {
            var selected = CollectSelected(out var skippedMissingBarcode, out var invalidCopyRows);
            if (invalidCopyRows.Count > 0)
            {
                var sample = string.Join("\n", invalidCopyRows.Take(8));
                if (invalidCopyRows.Count > 8)
                    sample += $"\n...and {invalidCopyRows.Count - 8} more.";
                MessageBox.Show(
                    $"Invalid Qty (copies) on {invalidCopyRows.Count} selected row(s). Enter a whole number greater than 0:\n\n{sample}",
                    "Invalid Copy Count",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
            if (skippedMissingBarcode > 0)
            {
                var msg = selected.Count == 0
                    ? $"{skippedMissingBarcode} selected product(s) have no barcode and were skipped.\nClick 'Generate Missing' first to assign EAN-13 barcodes before printing."
                    : $"{skippedMissingBarcode} selected product(s) have no barcode and were skipped.\nClick 'Generate Missing' first if you want to include them.\n\nContinue printing the remaining {selected.Count} product(s)?";

                if (selected.Count == 0)
                {
                    MessageBox.Show(msg, "Missing Barcodes", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (MessageBox.Show(msg, "Missing Barcodes Skipped", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    return;
            }

            if (selected.Count == 0)
            {
                MessageBox.Show("Select at least one product with Qty > 0.", "Print Stickers", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var sheetPreset = sheetCombo.SelectedItem?.ToString() ?? labelCfg.SheetPreset;
            var cfg = labelCfg with { PrinterTarget = targetBox.Text.Trim(), SheetPreset = sheetPreset, ShowCutGuides = showCutGuidesChk.Checked };
            if (modeCombo.SelectedIndex == 1 && sheetPreset != BarcodeLabelSettings.SheetCustom)
            {
                var (cols, rows, sw, sh) = BarcodeLabelSettings.GetSheetPresetSpec(sheetPreset);
                cfg = cfg with { SheetColumns = cols, SheetRows = rows, SheetWidthMm = sw, SheetHeightMm = sh };
            }
            await _services.SaveBarcodeLabelSettingsAsync(cfg);

            try
            {
                var totalLabels = selected.Sum(s => s.Copies);
                if (modeCombo.SelectedIndex == 1)
                {
                    var winPrinter = cfg.PrinterTarget.StartsWith("win:", StringComparison.OrdinalIgnoreCase) ? cfg.PrinterTarget[4..].Trim() : string.Empty;
                    await RetailPOS.Desktop.Hardware.BarcodeLabelRenderer.PrintA4StickerSheetAsync(winPrinter, selected, cfg, storeName);
                    MessageBox.Show($"Sent {totalLabels} sticker(s) to sheet printer ({cfg.SheetColumns}×{cfg.SheetRows}, {cfg.SheetWidthMm:0}×{cfg.SheetHeightMm:0}mm).", "Stickers Printed", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else if (string.IsNullOrWhiteSpace(cfg.PrinterTarget) || cfg.PrinterTarget.StartsWith("win:", StringComparison.OrdinalIgnoreCase))
                {
                    var winPrinter = cfg.PrinterTarget.StartsWith("win:", StringComparison.OrdinalIgnoreCase) ? cfg.PrinterTarget[4..].Trim() : string.Empty;
                    await RetailPOS.Desktop.Hardware.BarcodeLabelRenderer.PrintThermalRollBatchAsync(winPrinter, selected, cfg, storeName);
                    MessageBox.Show($"Sent {totalLabels} sticker(s) to thermal label printer ({cfg.WidthMm:0.#}×{cfg.HeightMm:0.#}mm, {cfg.LabelsPerRow}-up).", "Stickers Printed", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    if (selected.Any(x => InternalBarcodeGenerator.HasNonAscii(x.ProductName)))
                    {
                        if (MessageBox.Show(
                            "One or more selected product names contain non-ASCII characters (Sinhala/Tamil). TSPL printers print ASCII only and may show '???'.\nContinue anyway? (Tip: use 'win:<Printer>' for full Unicode labels.)",
                            "Unicode Warning",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning) != DialogResult.Yes)
                        {
                            return;
                        }
                    }

                    var printer = new TsplLabelPrinter(cfg.PrinterTarget);
                    await printer.PrintCalibratedBatchAsync(selected, cfg, storeName);
                    MessageBox.Show($"Sent {totalLabels} calibrated TSPL sticker(s) to {cfg.PrinterTarget}.", "Stickers Printed", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Sticker print failed: {ex.Message}", "Print Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        var closeBtn = XonitTheme.CreateSecondaryButton("Close", 42);
        closeBtn.Location = new Point(898, 554);
        closeBtn.Width = 110;
        closeBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[]
        {
            searchBox, searchBtn, missingOnlyChk, genMissingBtn,
            XonitTheme.CreateFieldLabel("QTY ALL", 730, 22), setAllQtyBox, setAllBtn, settingsBtn,
            XonitTheme.CreateFieldLabel("PRINT MODE", 20, 60), modeCombo,
            XonitTheme.CreateFieldLabel("SHEET PRESET", 346, 60), sheetCombo,
            XonitTheme.CreateFieldLabel("PRINTER", 622, 60), targetBox,
            gridHost, previewCard,
            summaryLbl, showCutGuidesChk, printBtn, closeBtn
        });
        dlg.Disposed += (_, _) => prevPic.Image?.Dispose();
        await ReloadQueueAsync();
        dlg.ShowDialog(this);
    }

    private async Task OpenUnitsAndBundlesDialogAsync(Product product)
    {
        var units = (await _services.ProductService.GetUnitsAsync()).ToList();
        var allProducts = (await _services.ProductService.SearchAllForPickerAsync(includeInactive: false))
            .Where(p => p.ProductId != product.ProductId)
            .ToList();

        using var dlg = XonitTheme.CreateModalDialog($"Units & Bundles — {product.ProductName}", 560, 440);
        var tabs = new TabControl { Dock = DockStyle.Fill, Font = XonitTheme.BodyFont };

        // Tab 1: Multi-Unit Conversions (Case / Pack -> Base Unit)
        var unitTab = new TabPage("Multi-Unit (Case / Pack)") { BackColor = XonitTheme.Background, Padding = new Padding(14) };
        var unitCombo = new ComboBox { Location = new Point(160, 22), Width = 350, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = units, DisplayMember = "Code", ValueMember = "UnitId" };
        var factorBox = new TextBox { Location = new Point(160, 62), Width = 170, Text = "12", PlaceholderText = "Base units per pack" };
        var uPriceBox = new TextBox { Location = new Point(160, 102), Width = 170, Text = Money.FromMinorUnits(product.SellingPriceMinor).ToString("0.00") };
        var uBarcodeBox = new TextBox { Location = new Point(160, 142), Width = 350, PlaceholderText = "Optional case/pack barcode" };
        var isDefPurchase = new CheckBox { Text = "Default purchase unit", Location = new Point(160, 180), AutoSize = true };
        var addUnitBtn = XonitTheme.CreatePrimaryButton("Add Unit Conversion", 40);
        addUnitBtn.Location = new Point(160, 218);
        addUnitBtn.Width = 220;
        addUnitBtn.Click += async (_, _) =>
        {
            try
            {
                if (!decimal.TryParse(factorBox.Text, out var factor) || factor <= 0)
                {
                    MessageBox.Show("Factor must be greater than 0 (e.g. 24 for a case of 24).", "Invalid Factor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (!decimal.TryParse(uPriceBox.Text, out var price) || price < 0m)
                {
                    MessageBox.Show("Pack selling price must be a valid number (0 or greater).", "Invalid Price", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    uPriceBox.Focus();
                    uPriceBox.SelectAll();
                    return;
                }
                await _services.MultiUnitAndBundles.AddUnitConversionAsync(
                    product.ProductId,
                    (long)unitCombo.SelectedValue!,
                    uBarcodeBox.Text,
                    Quantity.ToMilliUnits(factor),
                    Money.ToMinorUnits(Math.Max(0m, price)),
                    isDefPurchase.Checked);
                MessageBox.Show("Multi-unit conversion saved! Its barcode is immediately searchable everywhere.", "Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
                uBarcodeBox.Clear();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        var uHint = new Label
        {
            Text = $"Base unit: {product.UnitCode} · Example: 1 CASE = 24 {product.UnitCode} (Factor = 24).\nCase barcodes automatically match during POS scan & Product search.",
            Location = new Point(22, 280),
            Size = new Size(490, 46),
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont
        };
        unitTab.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("PACK / CASE UNIT", 22, 26), unitCombo,
            XonitTheme.CreateFieldLabel($"QTY IN {product.UnitCode}", 22, 66), factorBox,
            XonitTheme.CreateFieldLabel("PACK SELLING PRICE", 22, 106), uPriceBox,
            XonitTheme.CreateFieldLabel("PACK BARCODE", 22, 146), uBarcodeBox,
            isDefPurchase, addUnitBtn, uHint
        });

        // Tab 2: Bundle / Hamper Components
        var bundleTab = new TabPage("Bundle Components") { BackColor = XonitTheme.Background, Padding = new Padding(14) };
        var compList = new ListBox { Location = new Point(22, 22), Size = new Size(490, 150), Font = XonitTheme.BodyFont };
        var compCombo = new ComboBox { Location = new Point(160, 190), Width = 350, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = allProducts, DisplayMember = "ProductName", ValueMember = "ProductId" };
        var compQtyBox = new TextBox { Location = new Point(160, 230), Width = 140, Text = "1" };
        var addCompBtn = XonitTheme.CreatePrimaryButton("Add Component", 40);
        addCompBtn.Location = new Point(160, 276);
        addCompBtn.Width = 180;

        async Task RefreshBundleAsync()
        {
            var comps = await _services.MultiUnitAndBundles.GetBundleComponentsAsync(product.ProductId);
            compList.Items.Clear();
            foreach (var (cid, qtyMilli) in comps)
            {
                var found = allProducts.FirstOrDefault(p => p.ProductId == cid);
                compList.Items.Add($"{found?.ProductName ?? $"Product #{cid}"}  ×  {Quantity.Format(qtyMilli)}");
            }
            if (comps.Count == 0) compList.Items.Add("(No bundle components defined yet)");
        }

        addCompBtn.Click += async (_, _) =>
        {
            if (compCombo.SelectedValue is not long cid) return;
            if (!decimal.TryParse(compQtyBox.Text, out var q) || q <= 0)
            {
                MessageBox.Show("Component quantity must be greater than 0.", "Invalid Qty", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                await _services.MultiUnitAndBundles.AddBundleComponentAsync(product.ProductId, cid, Quantity.ToMilliUnits(q));
                await RefreshBundleAsync();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        bundleTab.Controls.AddRange(new Control[]
        {
            compList,
            XonitTheme.CreateFieldLabel("COMPONENT ITEM", 22, 194), compCombo,
            XonitTheme.CreateFieldLabel("QTY PER BUNDLE", 22, 234), compQtyBox,
            addCompBtn
        });

        tabs.TabPages.AddRange(new[] { unitTab, bundleTab });
        dlg.Controls.Add(tabs);
        await RefreshBundleAsync();
        dlg.ShowDialog(this);
    }

    private sealed record FilterItem<T>(string Text, T Value)
    {
        public override string ToString() => Text;
    }
}

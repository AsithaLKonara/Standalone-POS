using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

public sealed class ProductsView : UserControl
{
    private readonly AppServices _services;
    private readonly Action? _onAlertsChanged;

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

    public ProductsView(AppServices services, Action? onAlertsChanged = null)
    {
        _services = services;
        _onAlertsChanged = onAlertsChanged;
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

        filterFlow.Controls.AddRange(new Control[]
        {
            _searchBox, _categoryFilterCombo, _stockFilterCombo, _includeInactiveCheck, searchBtn, clearBtn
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

        var csvImportBtn = XonitTheme.CreateSecondaryButton("CSV Import", 44);
        csvImportBtn.Width = 114;
        csvImportBtn.Margin = new Padding(0, 0, 8, 2);
        csvImportBtn.Click += async (_, _) => await OpenCsvImportPreviewAsync();

        var deleteBtn = XonitTheme.CreateDangerButton("Deactivate", 44);
        deleteBtn.Width = 112;
        deleteBtn.Margin = new Padding(0, 0, 8, 2);
        deleteBtn.Click += async (_, _) => await DeactivateSelectedAsync();

        actionFlow.Controls.AddRange(new Control[] { addBtn, editBtn, barcodeBtn, catBtn, csvImportBtn, deleteBtn });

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
        gridCard.Controls.Add(_grid);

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

        var page = await _services.ProductService.SearchAsync(new ProductSearchQuery
        {
            SearchText = _searchBox.Text,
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

        using var dlg = XonitTheme.CreateModalDialog(existing is null ? "New Product — Smart Barcode Lookup" : $"Edit Product — {existing.Sku}", 500, 500);
        var barcodeBox = new TextBox { Location = new Point(155, 22), Width = 206, Text = existing?.PrimaryBarcode ?? "", PlaceholderText = "Scan EAN-13 / UPC-A / EAN-8" };
        var lookupBtn = XonitTheme.CreateSecondaryButton("Smart Lookup", 26);
        lookupBtn.Location = new Point(368, 20);
        lookupBtn.Width = 108;

        var lookupStatusLabel = new Label
        {
            Text = existing is null ? "Scan barcode & click Smart Lookup (local DB first, then Open Food Facts)." : "",
            Location = new Point(24, 52),
            Size = new Size(452, 20),
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont
        };

        var nameBox = new TextBox { Location = new Point(155, 80), Width = 321, Text = existing?.ProductName ?? "" };
        var skuBox = new TextBox { Location = new Point(155, 116), Width = 321, Text = existing?.Sku ?? "" };
        var costBox = new TextBox { Location = new Point(155, 152), Width = 321, Text = existing is null ? "0.00" : Money.FromMinorUnits(existing.CostPriceMinor).ToString("0.00") };
        var priceBox = new TextBox { Location = new Point(155, 188), Width = 321, Text = existing is null ? "0.00" : Money.FromMinorUnits(existing.SellingPriceMinor).ToString("0.00") };
        var reorderBox = new TextBox { Location = new Point(155, 224), Width = 321, Text = existing is null ? "5" : Quantity.FromMilliUnits(existing.ReorderLevelMilli).ToString("0.###") };
        var catCombo = new ComboBox { Location = new Point(155, 260), Width = 321, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = categories.ToList(), DisplayMember = "Name", ValueMember = "CategoryId" };
        var unitCombo = new ComboBox { Location = new Point(155, 296), Width = 321, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = units.ToList(), DisplayMember = "Code", ValueMember = "UnitId" };
        if (existing is not null) { catCombo.SelectedValue = existing.CategoryId; unitCombo.SelectedValue = existing.UnitId; }

        var infoBox = new TextBox
        {
            Location = new Point(24, 336),
            Size = new Size(452, 82),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = XonitTheme.SurfaceMuted,
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont,
            PlaceholderText = "Detected brand, package size, provenance, origin, ingredients & attribution will appear here..."
        };

        RetailPOS.Core.Interfaces.ExternalProductInfo? lastExternal = null;

        async Task RunSmartLookupAsync()
        {
            var rawCode = barcodeBox.Text.Trim();
            if (string.IsNullOrEmpty(rawCode)) return;

            lookupBtn.Enabled = false;
            lookupStatusLabel.ForeColor = XonitTheme.TextSecondary;
            lookupStatusLabel.Text = "Analyzing barcode & checking local database...";
            try
            {
                var analysis = RetailPOS.Application.Services.BarcodeIntelligenceEngine.Analyze(rawCode);
                var lookupCode = string.IsNullOrEmpty(analysis.LookupBarcode) ? rawCode : analysis.LookupBarcode;

                // 1. Offline-first: check local SQLite first
                var local = await _services.ProductService.LookupByBarcodeAsync(lookupCode);
                if (local is not null && (existing is null || local.ProductId != existing.ProductId))
                {
                    lookupStatusLabel.ForeColor = XonitTheme.Warning;
                    lookupStatusLabel.Text = $"{analysis.Summary} · Already registered: {local.ProductName} ({local.Sku})";
                    return;
                }

                // 2. Multi-provider orchestrator with negative caching, retry & provenance
                lookupStatusLabel.Text = $"{analysis.Summary} · Searching providers...";
                var detailed = await _services.BarcodeOrchestrator.LookupDetailedAsync(rawCode);
                lastExternal = detailed.Product;

                if (detailed.Product is null)
                {
                    lookupStatusLabel.ForeColor = XonitTheme.Warning;
                    lookupStatusLabel.Text = detailed.StatusMessage ?? analysis.Summary;
                    if (analysis.BatchOrLot is not null || analysis.ExpiryDate.HasValue)
                    {
                        infoBox.Text = $"Barcode Intelligence: {analysis.Summary}\r\n"
                            + $"GTIN-14: {analysis.NormalizedGtin14 ?? "-"}\r\n"
                            + $"Lot/Batch: {analysis.BatchOrLot ?? "-"}  |  Expiry: {analysis.ExpiryDate?.ToString("yyyy-MM-dd") ?? "-"}";
                    }
                    return;
                }

                var external = detailed.Product;
                barcodeBox.Text = lookupCode;
                var suggested = external.GetSuggestedDisplayName();
                if (!string.IsNullOrWhiteSpace(suggested) && (existing is null || string.IsNullOrWhiteSpace(nameBox.Text)))
                    nameBox.Text = suggested;

                if (string.IsNullOrWhiteSpace(skuBox.Text))
                    skuBox.Text = $"BAR-{lookupCode[^Math.Min(8, lookupCode.Length)..]}";

                // Auto-match category if an existing local category matches
                if (!string.IsNullOrWhiteSpace(external.Category))
                {
                    var matchCat = categories.FirstOrDefault(c =>
                        external.Category.Contains(c.Name, StringComparison.OrdinalIgnoreCase)
                        || c.Name.Contains(external.Category, StringComparison.OrdinalIgnoreCase));
                    if (matchCat is not null) catCombo.SelectedValue = matchCat.CategoryId;
                }

                // Auto-match unit from package size (e.g. 500ml -> ML, 1.5l -> L, 250g -> G, 1kg -> KG)
                if (!string.IsNullOrWhiteSpace(external.PackageSize))
                {
                    var sz = external.PackageSize.ToLowerInvariant();
                    string? unitCode = sz.Contains("ml") ? "ML" : sz.Contains("kg") ? "KG" : sz.Contains("g") ? "G" : sz.Contains("l") ? "L" : null;
                    if (unitCode is not null)
                    {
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

                lookupStatusLabel.ForeColor = XonitTheme.Success;
                lookupStatusLabel.Text = $"Found ({external.Source})! Enter cost & selling price, then save offline.";
                costBox.Focus();
            }
            finally
            {
                lookupBtn.Enabled = true;
            }
        }

        lookupBtn.Click += async (_, _) => await RunSmartLookupAsync();
        barcodeBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await RunSmartLookupAsync();
            }
        };

        var saveBtn = XonitTheme.CreatePrimaryButton(existing is null ? "Save Product (Offline Cache)" : "Save Changes", 40);
        saveBtn.Location = new Point(155, 434);
        saveBtn.Width = 321;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(costBox.Text, out var cost);
                decimal.TryParse(priceBox.Text, out var price);
                decimal.TryParse(reorderBox.Text, out var reorder);
                long savedProductId;
                if (existing is null)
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
                    existing.ProductName = nameBox.Text;
                    existing.Sku = skuBox.Text;
                    existing.PrimaryBarcode = barcodeBox.Text;
                    existing.CostPriceMinor = Money.ToMinorUnits(cost);
                    existing.SellingPriceMinor = Money.ToMinorUnits(price);
                    existing.ReorderLevelMilli = Quantity.ToMilliUnits(Math.Max(0m, reorder));
                    existing.CategoryId = (long)catCombo.SelectedValue!;
                    existing.UnitId = (long)unitCombo.SelectedValue!;
                    await _services.ProductService.UpdateProductAsync(existing);
                    savedProductId = existing.ProductId;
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
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Primary Barcode", 24, 26), barcodeBox, lookupBtn,
            lookupStatusLabel,
            XonitTheme.CreateFieldLabel("Product Name", 24, 84), nameBox,
            XonitTheme.CreateFieldLabel("SKU", 24, 120), skuBox,
            XonitTheme.CreateFieldLabel("Cost Price", 24, 156), costBox,
            XonitTheme.CreateFieldLabel("Selling Price", 24, 192), priceBox,
            XonitTheme.CreateFieldLabel("Reorder Level", 24, 228), reorderBox,
            XonitTheme.CreateFieldLabel("Category", 24, 264), catCombo,
            XonitTheme.CreateFieldLabel("Unit", 24, 300), unitCombo,
            infoBox,
            saveBtn
        });
        dlg.AcceptButton = saveBtn;

        if (dlg.ShowDialog(this) == DialogResult.OK)
            await LoadProductsAsync();
    }

    private async Task OpenBarcodesDialogAsync(Product product)
    {
        using var dlg = XonitTheme.CreateModalDialog($"Barcodes — {product.ProductName}", 420, 320);
        var list = new ListBox { Location = new Point(20, 20), Size = new Size(376, 170), Font = XonitTheme.MonoFont };
        var newBox = new TextBox { Location = new Point(20, 206), Width = 260, PlaceholderText = "Scan or enter barcode..." };
        var addBtn = XonitTheme.CreatePrimaryButton("Add", 30);
        addBtn.Location = new Point(288, 202);
        addBtn.Width = 108;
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

        dlg.Controls.AddRange(new Control[] { list, newBox, addBtn, delBtn, closeBtn });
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
        var existingPage = await _services.ProductService.SearchAsync(new ProductSearchQuery { IncludeInactive = true, Page = 1, PageSize = 10_000 });
        var existingSkus = existingPage.Items.Select(p => p.Sku).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingBarcodes = existingPage.Items.Where(p => !string.IsNullOrWhiteSpace(p.PrimaryBarcode)).Select(p => p.PrimaryBarcode!).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var res = CsvProductImportService.ParseAndValidate(content, existingSkus, existingBarcodes);
        var summary = $"CSV Dry-Run Validation Complete:\n\nValid rows ready to import: {res.ValidRows.Count}\nValidation errors: {res.Errors.Count}";
        if (res.Errors.Count > 0)
            summary += "\n\nFirst errors:\n" + string.Join("\n", res.Errors.Take(8));

        if (res.ValidRows.Count == 0 || MessageBox.Show(summary + "\n\nImport valid rows now?", "CSV Import Preview", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            if (res.ValidRows.Count == 0)
                MessageBox.Show(summary, "CSV Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var cats = (await _services.ProductService.GetCategoriesAsync()).ToList();
        var units = (await _services.ProductService.GetUnitsAsync()).ToList();
        var imported = 0;
        foreach (var row in res.ValidRows)
        {
            var cat = cats.FirstOrDefault(c => string.Equals(c.Name, row.CategoryName, StringComparison.OrdinalIgnoreCase)) ?? cats[0];
            var unit = units.FirstOrDefault(u => string.Equals(u.Code, row.UnitCode, StringComparison.OrdinalIgnoreCase)) ?? units[0];
            await _services.ProductService.CreateProductAsync(new Product
            {
                Sku = row.Sku,
                ProductName = row.ProductName,
                PrimaryBarcode = row.Barcode,
                CategoryId = cat.CategoryId,
                UnitId = unit.UnitId,
                CostPriceMinor = Money.ToMinorUnits(row.CostPrice),
                SellingPriceMinor = Money.ToMinorUnits(row.SellingPrice),
                ReorderLevelMilli = Quantity.ToMilliUnits(row.ReorderLevel)
            });
            imported++;
        }

        MessageBox.Show($"Imported {imported} product(s) successfully.", "CSV Import Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        await LoadProductsAsync();
    }

    private sealed record FilterItem<T>(string Text, T Value)
    {
        public override string ToString() => Text;
    }
}

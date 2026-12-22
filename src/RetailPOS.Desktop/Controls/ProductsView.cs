using System.Drawing;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

public sealed class ProductsView : UserControl
{
    private readonly AppServices _services;
    private readonly TextBox _searchBox;
    private readonly DataGridView _grid;
    private readonly Label _pageInfoLabel;
    private readonly Button _prevBtn;
    private readonly Button _nextBtn;
    private IReadOnlyList<Product> _items = Array.Empty<Product>();
    private int _currentPage = 1;
    private int _totalPages = 1;
    private const int PageSize = 50;

    public ProductsView(AppServices services)
    {
        _services = services;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Top toolbar card
        var toolbar = XonitTheme.CreateCard(new Padding(12));
        toolbar.Dock = DockStyle.Top;
        toolbar.Height = 58;

        _searchBox = new TextBox { PlaceholderText = "Search by name, SKU, or barcode...", Width = 280, Location = new Point(12, 16) };
        _searchBox.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _currentPage = 1; await LoadProductsAsync(); } };

        var searchBtn = XonitTheme.CreateSecondaryButton("Search", 32);
        searchBtn.Location = new Point(300, 12);
        searchBtn.Width = 80;
        searchBtn.Click += async (_, _) => { _currentPage = 1; await LoadProductsAsync(); };

        var addBtn = XonitTheme.CreatePrimaryButton("+ New Product", 32);
        addBtn.Location = new Point(390, 12);
        addBtn.Width = 118;
        addBtn.Click += async (_, _) => await OpenProductDialogAsync(null);

        var editBtn = XonitTheme.CreateSecondaryButton("Edit", 32);
        editBtn.Location = new Point(516, 12);
        editBtn.Width = 74;
        editBtn.Click += async (_, _) => { var p = GetSelected(); if (p is not null) await OpenProductDialogAsync(p); };

        var barcodeBtn = XonitTheme.CreateSecondaryButton("Barcodes", 32);
        barcodeBtn.Location = new Point(598, 12);
        barcodeBtn.Width = 90;
        barcodeBtn.Click += async (_, _) => { var p = GetSelected(); if (p is not null) await OpenBarcodesDialogAsync(p); };

        var catBtn = XonitTheme.CreateSecondaryButton("Categories", 32);
        catBtn.Location = new Point(696, 12);
        catBtn.Width = 96;
        catBtn.Click += async (_, _) => await OpenCategoriesDialogAsync();

        var deleteBtn = XonitTheme.CreateDangerButton("Deactivate", 32);
        deleteBtn.Location = new Point(800, 12);
        deleteBtn.Width = 96;
        deleteBtn.Click += async (_, _) => await DeactivateSelectedAsync();

        toolbar.Controls.AddRange(new Control[] { _searchBox, searchBtn, addBtn, editBtn, barcodeBtn, catBtn, deleteBtn });

        // Pagination footer
        var footer = XonitTheme.CreateCard(new Padding(12, 8, 12, 8));
        footer.Dock = DockStyle.Bottom;
        footer.Height = 46;
        _prevBtn = XonitTheme.CreateSecondaryButton("← Previous", 28);
        _prevBtn.Location = new Point(12, 8);
        _prevBtn.Width = 100;
        _prevBtn.Click += async (_, _) => { if (_currentPage > 1) { _currentPage--; await LoadProductsAsync(); } };

        _pageInfoLabel = new Label { Text = "Page 1 of 1", Location = new Point(124, 14), AutoSize = true, ForeColor = XonitTheme.TextSecondary, Font = XonitTheme.SmallBoldFont };

        _nextBtn = XonitTheme.CreateSecondaryButton("Next →", 28);
        _nextBtn.Location = new Point(260, 8);
        _nextBtn.Width = 90;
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
        _grid.CellDoubleClick += async (_, _) => { var p = GetSelected(); if (p is not null) await OpenProductDialogAsync(p); };
        gridCard.Controls.Add(_grid);

        Controls.Add(gridCard);
        Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 8 });
        Controls.Add(footer);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        Controls.Add(toolbar);

        Load += async (_, _) => await LoadProductsAsync();
    }

    private Product? GetSelected()
    {
        if (_grid.SelectedRows.Count == 0) return null;
        var idx = _grid.SelectedRows[0].Index;
        return idx >= 0 && idx < _items.Count ? _items[idx] : null;
    }

    private async Task LoadProductsAsync()
    {
        var page = await _services.ProductService.SearchAsync(new ProductSearchQuery { SearchText = _searchBox.Text, Page = _currentPage, PageSize = PageSize });
        _items = page.Items;
        _totalPages = Math.Max(1, page.TotalPages);
        _pageInfoLabel.Text = $"Page {page.Page} of {_totalPages} ({page.TotalCount} products)";
        _prevBtn.Enabled = _currentPage > 1;
        _nextBtn.Enabled = _currentPage < _totalPages;

        _grid.Rows.Clear();
        foreach (var p in _items)
        {
            _grid.Rows.Add(
                p.Sku, p.ProductName, p.PrimaryBarcode ?? "-", p.CategoryName ?? "-",
                Money.Format(p.CostPriceMinor), Money.Format(p.SellingPriceMinor),
                Quantity.Format(p.ReorderLevelMilli),
                $"{Quantity.Format(p.AvailableStockMilli)} {p.UnitCode}");
        }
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

        using var dlg = XonitTheme.CreateModalDialog(existing is null ? "New Product" : $"Edit Product — {existing.Sku}", 440, 440);
        var nameBox = new TextBox { Location = new Point(155, 22), Width = 250, Text = existing?.ProductName ?? "" };
        var skuBox = new TextBox { Location = new Point(155, 58), Width = 250, Text = existing?.Sku ?? "" };
        var barcodeBox = new TextBox { Location = new Point(155, 94), Width = 250, Text = existing?.PrimaryBarcode ?? "" };
        var costBox = new TextBox { Location = new Point(155, 130), Width = 250, Text = existing is null ? "0.00" : Money.FromMinorUnits(existing.CostPriceMinor).ToString("0.00") };
        var priceBox = new TextBox { Location = new Point(155, 166), Width = 250, Text = existing is null ? "0.00" : Money.FromMinorUnits(existing.SellingPriceMinor).ToString("0.00") };
        var reorderBox = new TextBox { Location = new Point(155, 202), Width = 250, Text = existing is null ? "5" : Quantity.FromMilliUnits(existing.ReorderLevelMilli).ToString("0.###") };
        var catCombo = new ComboBox { Location = new Point(155, 238), Width = 250, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = categories.ToList(), DisplayMember = "Name", ValueMember = "CategoryId" };
        var unitCombo = new ComboBox { Location = new Point(155, 274), Width = 250, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = units.ToList(), DisplayMember = "Code", ValueMember = "UnitId" };
        if (existing is not null) { catCombo.SelectedValue = existing.CategoryId; unitCombo.SelectedValue = existing.UnitId; }

        var saveBtn = XonitTheme.CreatePrimaryButton(existing is null ? "Create Product" : "Save Changes", 38);
        saveBtn.Location = new Point(155, 326);
        saveBtn.Width = 250;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(costBox.Text, out var cost);
                decimal.TryParse(priceBox.Text, out var price);
                decimal.TryParse(reorderBox.Text, out var reorder);
                if (existing is null)
                {
                    await _services.ProductService.CreateProductAsync(new Product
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
            XonitTheme.CreateFieldLabel("Product Name", 24, 26), nameBox,
            XonitTheme.CreateFieldLabel("SKU", 24, 62), skuBox,
            XonitTheme.CreateFieldLabel("Primary Barcode", 24, 98), barcodeBox,
            XonitTheme.CreateFieldLabel("Cost Price", 24, 134), costBox,
            XonitTheme.CreateFieldLabel("Selling Price", 24, 170), priceBox,
            XonitTheme.CreateFieldLabel("Reorder Level", 24, 206), reorderBox,
            XonitTheme.CreateFieldLabel("Category", 24, 242), catCombo,
            XonitTheme.CreateFieldLabel("Unit", 24, 278), unitCombo,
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
    }
}

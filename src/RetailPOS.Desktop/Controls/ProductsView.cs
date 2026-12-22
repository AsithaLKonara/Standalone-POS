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
    private IReadOnlyList<Product> _items = Array.Empty<Product>();

    public ProductsView(AppServices services)
    {
        _services = services;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var toolbar = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = XonitTheme.Surface, Padding = new Padding(10) };
        _searchBox = new TextBox { PlaceholderText = "Search by name, SKU, or barcode...", Width = 320, Location = new Point(10, 12) };
        _searchBox.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await LoadProductsAsync(); } };

        var searchBtn = XonitTheme.CreateSecondaryButton("Search", 30);
        searchBtn.Location = new Point(338, 10);
        searchBtn.Width = 90;
        searchBtn.Click += async (_, _) => await LoadProductsAsync();

        var addBtn = XonitTheme.CreatePrimaryButton("+ New Product", 30);
        addBtn.Location = new Point(436, 10);
        addBtn.Width = 120;
        addBtn.Click += async (_, _) => await OpenAddProductDialogAsync();

        var deleteBtn = XonitTheme.CreateSecondaryButton("Deactivate", 30);
        deleteBtn.Location = new Point(564, 10);
        deleteBtn.Width = 100;
        deleteBtn.Click += async (_, _) => await DeactivateSelectedAsync();

        toolbar.Controls.AddRange(new Control[] { _searchBox, searchBtn, addBtn, deleteBtn });

        _grid = new DataGridView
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
        _grid.Columns.Add("SKU", "SKU");
        _grid.Columns.Add("Name", "Product Name");
        _grid.Columns.Add("Barcode", "Barcode");
        _grid.Columns.Add("Category", "Category");
        _grid.Columns.Add("Cost", "Cost");
        _grid.Columns.Add("Price", "Selling Price");
        _grid.Columns.Add("Stock", "Available Stock");

        Controls.Add(_grid);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        Controls.Add(toolbar);

        Load += async (_, _) => await LoadProductsAsync();
    }

    private async Task LoadProductsAsync()
    {
        var page = await _services.ProductService.SearchAsync(new ProductSearchQuery { SearchText = _searchBox.Text, Page = 1, PageSize = 100 });
        _items = page.Items;
        _grid.Rows.Clear();
        foreach (var p in _items)
        {
            _grid.Rows.Add(
                p.Sku, p.ProductName, p.PrimaryBarcode ?? "-", p.CategoryName ?? "-",
                Money.Format(p.CostPriceMinor), Money.Format(p.SellingPriceMinor),
                $"{Quantity.Format(p.AvailableStockMilli)} {p.UnitCode}");
        }
    }

    private async Task DeactivateSelectedAsync()
    {
        if (_grid.SelectedRows.Count == 0) return;
        var idx = _grid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _items.Count) return;

        await _services.ProductService.SoftDeleteAsync(_items[idx].ProductId);
        await LoadProductsAsync();
    }

    private async Task OpenAddProductDialogAsync()
    {
        var categories = await _services.ProductService.GetCategoriesAsync();
        var units = await _services.ProductService.GetUnitsAsync();
        if (categories.Count == 0 || units.Count == 0) return;

        using var dlg = new Form { Text = "New Product", Size = new Size(420, 380), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
        var nameBox = new TextBox { Location = new Point(150, 20), Width = 220 };
        var skuBox = new TextBox { Location = new Point(150, 56), Width = 220 };
        var barcodeBox = new TextBox { Location = new Point(150, 92), Width = 220 };
        var costBox = new TextBox { Location = new Point(150, 128), Width = 220, Text = "0.00" };
        var priceBox = new TextBox { Location = new Point(150, 164), Width = 220, Text = "0.00" };
        var catCombo = new ComboBox { Location = new Point(150, 200), Width = 220, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = categories.ToList(), DisplayMember = "Name", ValueMember = "CategoryId" };
        var unitCombo = new ComboBox { Location = new Point(150, 236), Width = 220, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = units.ToList(), DisplayMember = "Code", ValueMember = "UnitId" };

        var saveBtn = XonitTheme.CreatePrimaryButton("Save Product");
        saveBtn.Location = new Point(150, 282);
        saveBtn.Width = 220;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(costBox.Text, out var cost);
                decimal.TryParse(priceBox.Text, out var price);
                await _services.ProductService.CreateProductAsync(new Product
                {
                    ProductName = nameBox.Text,
                    Sku = skuBox.Text,
                    PrimaryBarcode = barcodeBox.Text,
                    CostPriceMinor = Money.ToMinorUnits(cost),
                    SellingPriceMinor = Money.ToMinorUnits(price),
                    CategoryId = (long)catCombo.SelectedValue!,
                    UnitId = (long)unitCombo.SelectedValue!
                });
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
            new Label { Text = "Product Name", Location = new Point(20, 24), AutoSize = true }, nameBox,
            new Label { Text = "SKU", Location = new Point(20, 60), AutoSize = true }, skuBox,
            new Label { Text = "Barcode", Location = new Point(20, 96), AutoSize = true }, barcodeBox,
            new Label { Text = "Cost Price", Location = new Point(20, 132), AutoSize = true }, costBox,
            new Label { Text = "Selling Price", Location = new Point(20, 168), AutoSize = true }, priceBox,
            new Label { Text = "Category", Location = new Point(20, 204), AutoSize = true }, catCombo,
            new Label { Text = "Unit", Location = new Point(20, 240), AutoSize = true }, unitCombo,
            saveBtn
        });

        if (dlg.ShowDialog(this) == DialogResult.OK)
            await LoadProductsAsync();
    }
}

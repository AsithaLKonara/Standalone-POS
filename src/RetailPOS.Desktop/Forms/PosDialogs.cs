using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Desktop.Forms;

public sealed class PaymentDialog : Form
{
    public List<CheckoutPaymentInput> Payments { get; } = new();

    private readonly long _totalMinor;
    private readonly RadioButton _cashRadio;
    private readonly RadioButton _cardRadio;
    private readonly RadioButton _splitRadio;
    private readonly TextBox _cashBox;
    private readonly TextBox _cardBox;
    private readonly TextBox _refBox;
    private readonly Label _changeLabel;

    public PaymentDialog(long totalMinor)
    {
        _totalMinor = totalMinor;
        Text = "Checkout Payment";
        ClientSize = new Size(440, 390);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var totalCard = XonitTheme.CreateCard(new Padding(16));
        totalCard.Location = new Point(20, 16);
        totalCard.Size = new Size(400, 74);
        totalCard.Controls.Add(XonitTheme.CreateFieldLabel("TOTAL AMOUNT DUE", 16, 12));
        totalCard.Controls.Add(new Label
        {
            Text = Money.Format(totalMinor),
            Font = new Font("Segoe UI", 20f, FontStyle.Bold),
            ForeColor = XonitTheme.Primary,
            Location = new Point(16, 30),
            AutoSize = true
        });

        _cashRadio = new RadioButton { Text = "Cash", Location = new Point(24, 108), AutoSize = true, Checked = true, Font = XonitTheme.BodyBoldFont };
        _cardRadio = new RadioButton { Text = "Card", Location = new Point(110, 108), AutoSize = true, Font = XonitTheme.BodyBoldFont };
        _splitRadio = new RadioButton { Text = "Split (Cash + Card)", Location = new Point(196, 108), AutoSize = true, Font = XonitTheme.BodyBoldFont };

        _cashBox = new TextBox { Location = new Point(24, 162), Width = 188, Font = new Font("Segoe UI", 12f), Text = Money.FromMinorUnits(totalMinor).ToString("0.00") };
        _cardBox = new TextBox { Location = new Point(228, 162), Width = 188, Font = new Font("Segoe UI", 12f), Text = "0.00", Enabled = false };
        _refBox = new TextBox { Location = new Point(24, 224), Width = 392, PlaceholderText = "Optional card slip / terminal reference", Enabled = false };

        _changeLabel = new Label
        {
            Text = "Change: Rs. 0.00",
            Font = XonitTheme.HeadingFont,
            ForeColor = XonitTheme.Success,
            Location = new Point(24, 266),
            AutoSize = true
        };

        var confirmBtn = XonitTheme.CreatePrimaryButton("Confirm & Complete Sale", 42);
        confirmBtn.Location = new Point(24, 316);
        confirmBtn.Size = new Size(272, 42);
        confirmBtn.Click += (_, _) => ConfirmPayment();

        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 42);
        cancelBtn.Location = new Point(308, 316);
        cancelBtn.Size = new Size(108, 42);
        cancelBtn.DialogResult = DialogResult.Cancel;

        _cashRadio.CheckedChanged += (_, _) => UpdateMode();
        _cardRadio.CheckedChanged += (_, _) => UpdateMode();
        _splitRadio.CheckedChanged += (_, _) => UpdateMode();
        _cashBox.TextChanged += (_, _) => UpdateChange();
        _cardBox.TextChanged += (_, _) => UpdateChange();

        Controls.AddRange(new Control[]
        {
            totalCard,
            _cashRadio, _cardRadio, _splitRadio,
            XonitTheme.CreateFieldLabel("Cash Amount", 24, 142), _cashBox,
            XonitTheme.CreateFieldLabel("Card Amount", 228, 142), _cardBox,
            XonitTheme.CreateFieldLabel("Card Reference", 24, 204), _refBox,
            _changeLabel,
            confirmBtn, cancelBtn
        });

        AcceptButton = confirmBtn;
        CancelButton = cancelBtn;
    }

    private void UpdateMode()
    {
        var totalText = Money.FromMinorUnits(_totalMinor).ToString("0.00");
        if (_cashRadio.Checked)
        {
            _cashBox.Enabled = true;
            _cardBox.Enabled = false;
            _refBox.Enabled = false;
            _cashBox.Text = totalText;
            _cardBox.Text = "0.00";
        }
        else if (_cardRadio.Checked)
        {
            _cashBox.Enabled = false;
            _cardBox.Enabled = true;
            _refBox.Enabled = true;
            _cashBox.Text = "0.00";
            _cardBox.Text = totalText;
        }
        else
        {
            _cashBox.Enabled = true;
            _cardBox.Enabled = true;
            _refBox.Enabled = true;
        }
        UpdateChange();
    }

    private void UpdateChange()
    {
        decimal.TryParse(_cashBox.Text, out var cash);
        decimal.TryParse(_cardBox.Text, out var card);
        var paid = Money.ToMinorUnits(Math.Max(0m, cash)) + Money.ToMinorUnits(Math.Max(0m, card));
        var diff = paid - _totalMinor;
        if (diff >= 0)
        {
            _changeLabel.ForeColor = XonitTheme.Success;
            _changeLabel.Text = $"Change: {Money.Format(diff)}";
        }
        else
        {
            _changeLabel.ForeColor = XonitTheme.Danger;
            _changeLabel.Text = $"Remaining: {Money.Format(-diff)}";
        }
    }

    private void ConfirmPayment()
    {
        decimal.TryParse(_cashBox.Text, out var cash);
        decimal.TryParse(_cardBox.Text, out var card);
        var cashMinor = _cashBox.Enabled ? Money.ToMinorUnits(Math.Max(0m, cash)) : 0L;
        var cardMinor = _cardBox.Enabled ? Money.ToMinorUnits(Math.Max(0m, card)) : 0L;

        if (cashMinor + cardMinor < _totalMinor)
        {
            MessageBox.Show("Total payment is less than the amount due.", "Insufficient Payment", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Payments.Clear();
        if (cashMinor > 0) Payments.Add(new CheckoutPaymentInput(PaymentMethod.Cash, cashMinor));
        if (cardMinor > 0) Payments.Add(new CheckoutPaymentInput(PaymentMethod.Card, cardMinor, string.IsNullOrWhiteSpace(_refBox.Text) ? null : _refBox.Text.Trim()));

        DialogResult = DialogResult.OK;
        Close();
    }
}

public sealed class ReceiptPreviewDialog : Form
{
    public ReceiptPreviewDialog(Receipt receipt, AppServices services, string? printWarning = null)
    {
        Text = receipt.IsReprint ? $"Receipt Reprint — {receipt.ReceiptNumber}" : $"Receipt Preview — {receipt.ReceiptNumber}";
        ClientSize = new Size(460, 560);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var topOffset = 14;
        if (!string.IsNullOrWhiteSpace(printWarning))
        {
            var warn = new Label
            {
                Text = $"Printing warning: {printWarning}",
                BackColor = XonitTheme.WarningSoft,
                ForeColor = XonitTheme.Warning,
                Location = new Point(16, 12),
                Size = new Size(428, 36),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0)
            };
            Controls.Add(warn);
            topOffset = 58;
        }

        var preview = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = XonitTheme.MonoFont,
            BackColor = XonitTheme.Surface,
            ForeColor = XonitTheme.TextPrimary,
            Location = new Point(16, topOffset),
            Size = new Size(428, 490 - topOffset),
            Text = EscPosReceiptFormatter.FormatPlainText(receipt)
        };

        var printBtn = XonitTheme.CreatePrimaryButton("Print Receipt", 38);
        printBtn.Location = new Point(16, 504);
        printBtn.Size = new Size(210, 38);
        printBtn.Click += async (_, _) =>
        {
            try
            {
                var printer = await services.CreateReceiptPrinterAsync();
                if (printer is null)
                {
                    MessageBox.Show("Configure a Printer Target in Settings first.", "Printer Not Configured", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                await printer.PrintReceiptAsync(receipt);
                MessageBox.Show("Receipt sent to printer.", "Printed", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Print failed: {ex.Message}", "Print Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        var closeBtn = XonitTheme.CreateSecondaryButton("Close", 38);
        closeBtn.Location = new Point(236, 504);
        closeBtn.Size = new Size(208, 38);
        closeBtn.DialogResult = DialogResult.OK;

        Controls.AddRange(new Control[] { preview, printBtn, closeBtn });
        CancelButton = closeBtn;
    }
}

public sealed class ProductPickerDialog : Form
{
    private readonly AppServices _services;
    private readonly TextBox _searchBox;
    private readonly DataGridView _grid;
    private IReadOnlyList<RetailPOS.Core.Entities.Product> _results = Array.Empty<RetailPOS.Core.Entities.Product>();

    public RetailPOS.Core.Entities.Product? SelectedProduct { get; private set; }

    public ProductPickerDialog(AppServices services, string title = "Select Product")
    {
        _services = services;
        Text = title;
        ClientSize = new Size(640, 440);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        _searchBox = new TextBox
        {
            Location = new Point(16, 16),
            Width = 500,
            PlaceholderText = "Search by product name, SKU, or barcode..."
        };
        _searchBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await LoadAsync();
            }
        };

        var searchBtn = XonitTheme.CreateSecondaryButton("Search", 28);
        searchBtn.Location = new Point(526, 14);
        searchBtn.Width = 98;
        searchBtn.Click += async (_, _) => await LoadAsync();

        var gridCard = XonitTheme.CreateCard(new Padding(1));
        gridCard.Location = new Point(16, 54);
        gridCard.Size = new Size(608, 318);
        _grid = XonitTheme.CreateStyledGrid();
        _grid.Columns.Add("SKU", "SKU");
        _grid.Columns.Add("Name", "PRODUCT NAME");
        _grid.Columns.Add("Barcode", "BARCODE");
        _grid.Columns.Add("Stock", "STOCK");
        _grid.CellDoubleClick += (_, _) => ConfirmSelection();
        gridCard.Controls.Add(_grid);

        var selectBtn = XonitTheme.CreatePrimaryButton("Select Product", 38);
        selectBtn.Location = new Point(360, 386);
        selectBtn.Width = 152;
        selectBtn.Click += (_, _) => ConfirmSelection();

        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 38);
        cancelBtn.Location = new Point(522, 386);
        cancelBtn.Width = 102;
        cancelBtn.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[] { _searchBox, searchBtn, gridCard, selectBtn, cancelBtn });
        CancelButton = cancelBtn;
        Load += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var page = await _services.ProductService.SearchAsync(new RetailPOS.Core.DTOs.ProductSearchQuery
        {
            SearchText = _searchBox.Text.Trim(),
            Page = 1,
            PageSize = 100
        });
        _results = page.Items;
        _grid.Rows.Clear();
        foreach (var p in _results)
        {
            _grid.Rows.Add(
                p.Sku,
                p.ProductName,
                p.PrimaryBarcode ?? "-",
                $"{Quantity.Format(p.AvailableStockMilli)} {p.UnitCode}");
        }
    }

    private void ConfirmSelection()
    {
        if (_grid.SelectedRows.Count == 0) return;
        var idx = _grid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _results.Count) return;
        SelectedProduct = _results[idx];
        DialogResult = DialogResult.OK;
        Close();
    }
}

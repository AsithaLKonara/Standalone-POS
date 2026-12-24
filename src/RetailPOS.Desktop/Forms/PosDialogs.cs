using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Desktop.Forms;

public sealed class PaymentDialog : Form
{
    public List<CheckoutPaymentInput> Payments { get; } = new();

    private readonly long _totalMinor;
    private readonly Customer? _customer;
    private readonly RadioButton _cashRadio;
    private readonly RadioButton _cardRadio;
    private readonly RadioButton _bankRadio;
    private readonly RadioButton _creditRadio;
    private readonly RadioButton _storeCreditRadio;
    private readonly RadioButton _splitRadio;
    private readonly TextBox _cashBox;
    private readonly TextBox _cardBox;
    private readonly TextBox _otherBox;
    private readonly ComboBox _otherMethodCombo;
    private readonly TextBox _refBox;
    private readonly Label _changeLabel;

    public PaymentDialog(long totalMinor, Customer? customer = null)
    {
        _totalMinor = totalMinor;
        _customer = customer;
        Text = "Checkout Payment";
        ClientSize = new Size(470, 470);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var totalCard = XonitTheme.CreateCard(new Padding(16));
        totalCard.Location = new Point(20, 14);
        totalCard.Size = new Size(430, 74);
        totalCard.Controls.Add(XonitTheme.CreateFieldLabel("TOTAL AMOUNT DUE", 16, 10));
        totalCard.Controls.Add(new Label
        {
            Text = Money.Format(totalMinor),
            Font = new Font("Segoe UI", 20f, FontStyle.Bold),
            ForeColor = XonitTheme.Primary,
            Location = new Point(14, 28),
            AutoSize = true
        });
        if (customer is not null)
        {
            totalCard.Controls.Add(new Label
            {
                Text = $"{customer.FullName}\nAvail. Credit: {Money.Format(customer.AvailableCreditMinor)}",
                Font = XonitTheme.SmallBoldFont,
                ForeColor = XonitTheme.TextSecondary,
                Location = new Point(230, 20),
                Size = new Size(188, 40),
                TextAlign = ContentAlignment.MiddleRight
            });
        }

        _cashRadio = new RadioButton { Text = "Cash", Location = new Point(22, 102), AutoSize = true, Checked = true, Font = XonitTheme.BodyBoldFont };
        _cardRadio = new RadioButton { Text = "Card", Location = new Point(92, 102), AutoSize = true, Font = XonitTheme.BodyBoldFont };
        _bankRadio = new RadioButton { Text = "Bank Transfer", Location = new Point(160, 102), AutoSize = true, Font = XonitTheme.BodyBoldFont };
        _creditRadio = new RadioButton { Text = "Customer Credit", Location = new Point(22, 128), AutoSize = true, Enabled = customer is not null, Font = XonitTheme.BodyBoldFont };
        _storeCreditRadio = new RadioButton { Text = "Store Credit", Location = new Point(176, 128), AutoSize = true, Enabled = customer is not null && customer.StoreCreditBalanceMinor > 0, Font = XonitTheme.BodyBoldFont };
        _splitRadio = new RadioButton { Text = "Split Payment", Location = new Point(304, 102), AutoSize = true, Font = XonitTheme.BodyBoldFont };

        _cashBox = new TextBox { Location = new Point(22, 182), Width = 204, Font = new Font("Segoe UI", 12f), Text = Money.FromMinorUnits(totalMinor).ToString("0.00") };
        _cardBox = new TextBox { Location = new Point(242, 182), Width = 206, Font = new Font("Segoe UI", 12f), Text = "0.00", Enabled = false };

        _otherMethodCombo = new ComboBox { Location = new Point(22, 240), Width = 204, DropDownStyle = ComboBoxStyle.DropDownList, Enabled = false };
        _otherMethodCombo.Items.AddRange(new object[] { "Bank Transfer", "Customer Credit", "Store Credit" });
        _otherMethodCombo.SelectedIndex = 0;

        _otherBox = new TextBox { Location = new Point(242, 238), Width = 206, Font = new Font("Segoe UI", 12f), Text = "0.00", Enabled = false };
        _refBox = new TextBox { Location = new Point(22, 298), Width = 426, PlaceholderText = "Optional card slip / bank transfer reference", Enabled = false };

        _changeLabel = new Label
        {
            Text = "Change: Rs. 0.00",
            Font = XonitTheme.HeadingFont,
            ForeColor = XonitTheme.SuccessText,
            Location = new Point(22, 342),
            AutoSize = true
        };

        var confirmBtn = XonitTheme.CreatePrimaryButton("Confirm & Complete Sale", 42);
        confirmBtn.Location = new Point(22, 396);
        confirmBtn.Size = new Size(300, 42);
        confirmBtn.Click += (_, _) => ConfirmPayment();

        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 42);
        cancelBtn.Location = new Point(334, 396);
        cancelBtn.Size = new Size(114, 42);
        cancelBtn.DialogResult = DialogResult.Cancel;

        foreach (var r in new[] { _cashRadio, _cardRadio, _bankRadio, _creditRadio, _storeCreditRadio, _splitRadio })
            r.CheckedChanged += (_, _) => UpdateMode();
        _cashBox.TextChanged += (_, _) => UpdateChange();
        _cardBox.TextChanged += (_, _) => UpdateChange();
        _otherBox.TextChanged += (_, _) => UpdateChange();

        Controls.AddRange(new Control[]
        {
            totalCard,
            _cashRadio, _cardRadio, _bankRadio, _creditRadio, _storeCreditRadio, _splitRadio,
            XonitTheme.CreateFieldLabel("CASH AMOUNT", 22, 162), _cashBox,
            XonitTheme.CreateFieldLabel("CARD AMOUNT", 242, 162), _cardBox,
            XonitTheme.CreateFieldLabel("OTHER METHOD", 22, 220), _otherMethodCombo,
            XonitTheme.CreateFieldLabel("OTHER AMOUNT", 242, 220), _otherBox,
            XonitTheme.CreateFieldLabel("REFERENCE", 22, 278), _refBox,
            _changeLabel,
            confirmBtn, cancelBtn
        });

        AcceptButton = confirmBtn;
        CancelButton = cancelBtn;
    }

    private void UpdateMode()
    {
        var totalText = Money.FromMinorUnits(_totalMinor).ToString("0.00");
        _cashBox.Enabled = false;
        _cardBox.Enabled = false;
        _otherBox.Enabled = false;
        _otherMethodCombo.Enabled = false;
        _refBox.Enabled = false;
        _cashBox.Text = "0.00";
        _cardBox.Text = "0.00";
        _otherBox.Text = "0.00";

        if (_cashRadio.Checked)
        {
            _cashBox.Enabled = true;
            _cashBox.Text = totalText;
        }
        else if (_cardRadio.Checked)
        {
            _cardBox.Enabled = true;
            _refBox.Enabled = true;
            _cardBox.Text = totalText;
        }
        else if (_bankRadio.Checked)
        {
            _otherMethodCombo.SelectedIndex = 0;
            _otherBox.Enabled = true;
            _refBox.Enabled = true;
            _otherBox.Text = totalText;
        }
        else if (_creditRadio.Checked)
        {
            _otherMethodCombo.SelectedIndex = 1;
            _otherBox.Enabled = true;
            _otherBox.Text = totalText;
        }
        else if (_storeCreditRadio.Checked)
        {
            _otherMethodCombo.SelectedIndex = 2;
            _otherBox.Enabled = true;
            _otherBox.Text = totalText;
        }
        else if (_splitRadio.Checked)
        {
            _cashBox.Enabled = true;
            _cardBox.Enabled = true;
            _otherMethodCombo.Enabled = true;
            _otherBox.Enabled = true;
            _refBox.Enabled = true;
            _cashBox.Text = totalText;
        }

        UpdateChange();
    }

    private void UpdateChange()
    {
        decimal.TryParse(_cashBox.Text, out var cash);
        decimal.TryParse(_cardBox.Text, out var card);
        decimal.TryParse(_otherBox.Text, out var other);
        var paid = (_cashBox.Enabled ? Money.ToMinorUnits(Math.Max(0m, cash)) : 0L)
                   + (_cardBox.Enabled ? Money.ToMinorUnits(Math.Max(0m, card)) : 0L)
                   + (_otherBox.Enabled ? Money.ToMinorUnits(Math.Max(0m, other)) : 0L);

        var diff = paid - _totalMinor;
        if (diff >= 0)
        {
            _changeLabel.ForeColor = XonitTheme.SuccessText;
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
        decimal.TryParse(_otherBox.Text, out var other);
        var cashMinor = _cashBox.Enabled ? Money.ToMinorUnits(Math.Max(0m, cash)) : 0L;
        var cardMinor = _cardBox.Enabled ? Money.ToMinorUnits(Math.Max(0m, card)) : 0L;
        var otherMinor = _otherBox.Enabled ? Money.ToMinorUnits(Math.Max(0m, other)) : 0L;

        if (cashMinor + cardMinor + otherMinor < _totalMinor)
        {
            MessageBox.Show("Total payment is less than the amount due.", "Insufficient Payment", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var otherMethod = _otherMethodCombo.SelectedIndex switch
        {
            1 => PaymentMethod.CustomerCredit,
            2 => PaymentMethod.StoreCredit,
            _ => PaymentMethod.BankTransfer
        };

        if (otherMinor > 0 && otherMethod is PaymentMethod.CustomerCredit or PaymentMethod.StoreCredit && _customer is null)
        {
            MessageBox.Show("Please select a customer on the POS screen before using Customer Credit or Store Credit.", "Customer Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var refText = string.IsNullOrWhiteSpace(_refBox.Text) ? null : _refBox.Text.Trim();
        Payments.Clear();
        if (cashMinor > 0) Payments.Add(new CheckoutPaymentInput(PaymentMethod.Cash, cashMinor));
        if (cardMinor > 0) Payments.Add(new CheckoutPaymentInput(PaymentMethod.Card, cardMinor, refText));
        if (otherMinor > 0) Payments.Add(new CheckoutPaymentInput(otherMethod, otherMinor, refText));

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
    private IReadOnlyList<Product> _results = Array.Empty<Product>();

    public Product? SelectedProduct { get; private set; }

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
        var page = await _services.ProductService.SearchAsync(new ProductSearchQuery
        {
            SearchText = _searchBox.Text.Trim(),
            Page = 1,
            PageSize = 100
        });
        _results = page.Items;
        _grid.SuspendLayout();
        _grid.Rows.Clear();
        foreach (var p in _results)
        {
            _grid.Rows.Add(
                p.Sku,
                p.ProductName,
                p.PrimaryBarcode ?? "-",
                $"{Quantity.Format(p.AvailableStockMilli)} {p.UnitCode}");
        }
        _grid.ResumeLayout();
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

public sealed class CustomerPickerDialog : Form
{
    private readonly AppServices _services;
    private readonly TextBox _searchBox;
    private readonly DataGridView _grid;
    private IReadOnlyList<Customer> _results = Array.Empty<Customer>();

    public Customer? SelectedCustomer { get; private set; }
    public bool ClearedWalkIn { get; private set; }

    public CustomerPickerDialog(AppServices services)
    {
        _services = services;
        Text = "Select Customer";
        ClientSize = new Size(640, 440);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        _searchBox = new TextBox { Location = new Point(16, 16), Width = 496, PlaceholderText = "Search customer by name, code, or phone..." };
        _searchBox.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await LoadAsync(); } };

        var searchBtn = XonitTheme.CreateSecondaryButton("Search", 28);
        searchBtn.Location = new Point(522, 14);
        searchBtn.Width = 102;
        searchBtn.Click += async (_, _) => await LoadAsync();

        var gridCard = XonitTheme.CreateCard(new Padding(1));
        gridCard.Location = new Point(16, 54);
        gridCard.Size = new Size(608, 318);
        _grid = XonitTheme.CreateStyledGrid();
        _grid.Columns.Add("Code", "CODE");
        _grid.Columns.Add("Name", "NAME");
        _grid.Columns.Add("Phone", "PHONE");
        _grid.Columns.Add("Credit", "AVAIL. CREDIT");
        _grid.Columns.Add("Balance", "OWED");
        _grid.CellDoubleClick += (_, _) => ConfirmSelection();
        gridCard.Controls.Add(_grid);

        var walkInBtn = XonitTheme.CreateSecondaryButton("Walk-In (Clear)", 38);
        walkInBtn.Location = new Point(16, 386);
        walkInBtn.Width = 140;
        walkInBtn.Click += (_, _) => { ClearedWalkIn = true; SelectedCustomer = null; DialogResult = DialogResult.OK; Close(); };

        var selectBtn = XonitTheme.CreatePrimaryButton("Select Customer", 38);
        selectBtn.Location = new Point(360, 386);
        selectBtn.Width = 152;
        selectBtn.Click += (_, _) => ConfirmSelection();

        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 38);
        cancelBtn.Location = new Point(522, 386);
        cancelBtn.Width = 102;
        cancelBtn.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[] { _searchBox, searchBtn, gridCard, walkInBtn, selectBtn, cancelBtn });
        CancelButton = cancelBtn;
        Load += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _results = await _services.CustomerService.SearchAsync(_searchBox.Text.Trim());
        _grid.SuspendLayout();
        _grid.Rows.Clear();
        foreach (var c in _results)
        {
            _grid.Rows.Add(
                c.CustomerCode,
                c.FullName,
                c.Phone ?? "-",
                Money.Format(c.AvailableCreditMinor),
                Money.Format(c.OutstandingBalanceMinor));
        }
        _grid.ResumeLayout();
    }

    private void ConfirmSelection()
    {
        if (_grid.SelectedRows.Count == 0) return;
        var idx = _grid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _results.Count) return;
        SelectedCustomer = _results[idx];
        DialogResult = DialogResult.OK;
        Close();
    }
}

public sealed class ManagerApprovalDialog : Form
{
    private readonly AppServices _services;
    private readonly string _requiredPermission;
    private readonly TextBox _userBox;
    private readonly TextBox _passBox;
    private readonly Label _errorLbl;

    public User? ApprovedByUser { get; private set; }

    public ManagerApprovalDialog(AppServices services, string requiredPermission, string actionDescription)
    {
        _services = services;
        _requiredPermission = requiredPermission;
        Text = "Manager Approval Required";
        ClientSize = new Size(380, 260);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var infoLbl = new Label
        {
            Text = $"Supervisor authorization needed for:\n{actionDescription}",
            Location = new Point(20, 16),
            Size = new Size(340, 42),
            ForeColor = XonitTheme.TextPrimary,
            Font = XonitTheme.BodyBoldFont
        };

        _userBox = new TextBox { Location = new Point(20, 88), Width = 340, PlaceholderText = "Manager / Owner username" };
        _passBox = new TextBox { Location = new Point(20, 140), Width = 340, UseSystemPasswordChar = true, PlaceholderText = "Password" };
        _errorLbl = new Label { Location = new Point(20, 170), Size = new Size(340, 20), ForeColor = XonitTheme.Danger, Font = XonitTheme.SmallBoldFont };

        var approveBtn = XonitTheme.CreatePrimaryButton("Authorize", 38);
        approveBtn.Location = new Point(20, 202);
        approveBtn.Size = new Size(216, 38);
        approveBtn.Click += async (_, _) => await TryAuthorizeAsync(approveBtn);

        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 38);
        cancelBtn.Location = new Point(246, 202);
        cancelBtn.Size = new Size(114, 38);
        cancelBtn.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[]
        {
            infoLbl,
            XonitTheme.CreateFieldLabel("USERNAME", 20, 68), _userBox,
            XonitTheme.CreateFieldLabel("PASSWORD", 20, 120), _passBox,
            _errorLbl,
            approveBtn, cancelBtn
        });

        AcceptButton = approveBtn;
        CancelButton = cancelBtn;
    }

    private async Task TryAuthorizeAsync(Button approveBtn)
    {
        _errorLbl.Text = string.Empty;
        var username = _userBox.Text.Trim();
        var password = _passBox.Text;
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
        {
            _errorLbl.Text = "Enter both username and password.";
            return;
        }

        approveBtn.Enabled = false;
        try
        {
            var approver = await _services.Auth.LoginAsync(username, password);
            if (approver is null)
            {
                _errorLbl.Text = "Invalid credentials.";
                return;
            }

            var allowed = await _services.PermissionService.HasPermissionAsync(approver.UserId, _requiredPermission);
            if (!allowed)
            {
                _errorLbl.Text = $"'{approver.DisplayName}' lacks permission ({_requiredPermission}).";
                return;
            }

            ApprovedByUser = approver;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _errorLbl.Text = ex.Message;
        }
        finally
        {
            approveBtn.Enabled = true;
        }
    }
}

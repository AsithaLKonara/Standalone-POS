using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Desktop.Forms;

/// <summary>
/// Touch-first Checkout Payment screen with large method tiles, split tender support,
/// Sri Lankan cash quick-denominations, and built-in numeric keypad (Touch UI/UX Plan §4A).
/// </summary>
public sealed class PaymentDialog : Form
{
    public List<CheckoutPaymentInput> Payments { get; } = new();
    public long CardSurchargeMinor { get; private set; }
    public bool PrintReceipt => _printReceiptCheck.Checked;

    private readonly long _totalMinor;
    private readonly decimal _cardSurchargePercent;
    private readonly Customer? _customer;
    private readonly Label _dueAmountLbl;
    private readonly Label _surchargeLbl;
    private readonly Label _cashValueLbl;
    private readonly Label _cardValueLbl;
    private readonly Label _otherValueLbl;
    private readonly Panel _cashCard;
    private readonly Panel _cardCard;
    private readonly Panel _otherCard;
    private readonly TouchTextBox _refBox;
    private readonly Label _changeLabel;
    private readonly CheckBox _printReceiptCheck;
    private readonly TouchButton _confirmBtn;
    private readonly List<TouchButton> _methodButtons = new();

    private string _activeMode = "Cash"; // Cash, Card, Bank, Credit, StoreCredit, Split
    private string _activeField = "Cash"; // Cash, Card, Other
    private string _cashText;
    private string _cardText = "0";
    private string _otherText = "0";
    private bool _replaceOnNextDigit = true;

    public PaymentDialog(long totalMinor, Customer? customer = null, decimal cardSurchargePercent = 0m)
    {
        _totalMinor = totalMinor;
        _cardSurchargePercent = Math.Clamp(cardSurchargePercent, 0m, 20m);
        _customer = customer;
        _cashText = Money.FromMinorUnits(totalMinor).ToString("0.00");

        Text = "Checkout Payment";
        ClientSize = new Size(856, 568);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // ============================================================
        // LEFT COLUMN: Total, Tender Methods, Amounts, Change
        // ============================================================
        var left = new Panel { Location = new Point(18, 16), Size = new Size(428, 536), BackColor = Color.Transparent };

        var totalCard = XonitTheme.CreateCard(new Padding(14));
        totalCard.Location = new Point(0, 0);
        totalCard.Size = new Size(428, 86);
        totalCard.BackColor = XonitTheme.PrimarySoft;
        totalCard.Controls.Add(XonitTheme.CreateFieldLabel("TOTAL AMOUNT DUE", 14, 10));
        _dueAmountLbl = new Label
        {
            Text = Money.Format(totalMinor),
            Font = new Font("Segoe UI", 24f, FontStyle.Bold),
            ForeColor = XonitTheme.Primary,
            Location = new Point(12, 26),
            AutoSize = true
        };
        _surchargeLbl = new Label
        {
            Text = string.Empty,
            Font = new Font("Segoe UI", 8.25f, FontStyle.Bold),
            ForeColor = XonitTheme.Warning,
            Location = new Point(14, 64),
            Size = new Size(400, 18)
        };
        totalCard.Controls.Add(_dueAmountLbl);
        totalCard.Controls.Add(_surchargeLbl);
        if (customer is not null)
        {
            totalCard.Controls.Add(new Label
            {
                Text = $"{customer.FullName}\nCredit: {Money.Format(customer.AvailableCreditMinor)}",
                Font = XonitTheme.SmallBoldFont,
                ForeColor = XonitTheme.TextSecondary,
                Location = new Point(238, 22),
                Size = new Size(176, 44),
                TextAlign = ContentAlignment.MiddleRight
            });
        }

        // Payment Method Grid (2 rows x 3 cols, 50px tall)
        var methodGrid = new TableLayoutPanel { Location = new Point(0, 96), Size = new Size(428, 112), ColumnCount = 3, RowCount = 2 };
        for (var c = 0; c < 3; c++) methodGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        for (var r = 0; r < 2; r++) methodGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        void AddMethodBtn(string mode, string label, int col, int row, bool enabled = true)
        {
            var btn = TouchButton.Secondary(label, 50);
            btn.Tag = mode;
            btn.Enabled = enabled;
            btn.Dock = DockStyle.Fill;
            btn.Margin = new Padding(3);
            btn.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            btn.Click += (_, _) => SelectMode(mode);
            _methodButtons.Add(btn);
            methodGrid.Controls.Add(btn, col, row);
        }

        AddMethodBtn("Cash", "CASH [Alt+1]", 0, 0);
        AddMethodBtn("Card", "CARD [Alt+2]", 1, 0);
        AddMethodBtn("Bank", "BANK [Alt+3]", 2, 0);
        AddMethodBtn("Credit", "CREDIT [Alt+4]", 0, 1, customer is not null);
        AddMethodBtn("StoreCredit", "STORE CR. [Alt+5]", 1, 1, customer is not null && customer.StoreCreditBalanceMinor > 0);
        AddMethodBtn("Split", "SPLIT [Alt+6]", 2, 1);

        // Tender Amount Cards (only relevant card(s) shown per mode; Split shows all 3)
        (_cashCard, _cashValueLbl) = CreateTenderCard("CASH TENDERED", 0, 218, () => { if (_activeMode is "Cash" or "Split") SelectField("Cash"); });
        (_cardCard, _cardValueLbl) = CreateTenderCard("CARD AMOUNT", 146, 218, () => { if (_activeMode is "Card" or "Split") SelectField("Card"); });
        (_otherCard, _otherValueLbl) = CreateTenderCard("BANK / CREDIT", 292, 218, () => { if (_activeMode is "Bank" or "Credit" or "StoreCredit" or "Split") SelectField("Other"); });

        _refBox = new TouchTextBox("Optional slip / transfer ref", showKeyboardButton: true)
        {
            Location = new Point(0, 316),
            Width = 428
        };

        var changeCard = XonitTheme.CreateCard(new Padding(10));
        changeCard.Location = new Point(0, 376);
        changeCard.Size = new Size(428, 52);
        _changeLabel = new Label
        {
            Text = "Change: Rs. 0.00",
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 16f, FontStyle.Bold),
            ForeColor = XonitTheme.SuccessText,
            TextAlign = ContentAlignment.MiddleCenter
        };
        changeCard.Controls.Add(_changeLabel);

        _printReceiptCheck = new CheckBox
        {
            Text = "Print receipt bill automatically  [Alt+P]",
            Location = new Point(2, 434),
            AutoSize = true,
            Checked = true,
            Font = XonitTheme.SmallBoldFont,
            ForeColor = XonitTheme.TextPrimary,
            Cursor = Cursors.Hand
        };

        _confirmBtn = TouchButton.Success("CONFIRM & PRINT [Enter]", 64);
        _confirmBtn.Location = new Point(0, 466);
        _confirmBtn.Size = new Size(300, 64);
        _confirmBtn.Font = new Font("Segoe UI", 12.5f, FontStyle.Bold);
        _confirmBtn.Click += (_, _) => ConfirmPayment();
        _printReceiptCheck.CheckedChanged += (_, _) =>
        {
            _confirmBtn.Text = _printReceiptCheck.Checked ? "CONFIRM & PRINT [Enter]" : "CONFIRM PAYMENT [Enter]";
        };

        var cancelBtn = TouchButton.Secondary("Cancel [Esc]", 64);
        cancelBtn.Location = new Point(310, 466);
        cancelBtn.Size = new Size(118, 64);
        cancelBtn.DialogResult = DialogResult.Cancel;

        left.Controls.AddRange(new Control[]
        {
            totalCard, methodGrid,
            _cashCard, _cardCard, _otherCard,
            XonitTheme.CreateFieldLabel("REFERENCE (OPTIONAL)", 2, 296), _refBox,
            changeCard,
            _printReceiptCheck,
            _confirmBtn, cancelBtn
        });

        // ============================================================
        // RIGHT COLUMN: Quick Cash Denominations + Numeric Keypad
        // ============================================================
        var right = XonitTheme.CreateCard(new Padding(12));
        right.Location = new Point(458, 16);
        right.Size = new Size(380, 536);

        var presetLbl = XonitTheme.CreateFieldLabel("QUICK CASH PRESETS", 14, 12);
        var exactBtn = TouchButton.Primary($"EXACT ({Money.FromMinorUnits(totalMinor):0.00})", 48);
        exactBtn.Location = new Point(12, 34);
        exactBtn.Size = new Size(356, 48);
        exactBtn.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        exactBtn.Click += (_, _) => SetActiveFieldAmount(Money.FromMinorUnits(_totalMinor).ToString("0.00"));

        var presetsRow = new FlowLayoutPanel { Location = new Point(10, 88), Size = new Size(360, 56), WrapContents = false };
        foreach (var note in new[] { 100L, 500L, 1000L, 2000L, 5000L })
        {
            var b = TouchButton.Secondary(note.ToString(), 48);
            b.MinimumSize = new Size(TouchMetrics.MinTarget, 48);
            b.Width = 64;
            b.Margin = new Padding(4, 2, 3, 2);
            b.FillColor = XonitTheme.PrimarySoft;
            b.TextColor = XonitTheme.Primary;
            b.BorderColor = XonitTheme.Primary;
            var v = note;
            b.Click += (_, _) => SetActiveFieldAmount(v.ToString("0.00"));
            presetsRow.Controls.Add(b);
        }

        var numPad = new TouchNumericPad(allowDecimal: true)
        {
            Location = new Point(8, 152),
            Size = new Size(364, 372)
        };
        numPad.DigitPressed += AppendDigit;
        numPad.BackspacePressed += BackspaceDigit;
        numPad.ClearPressed += () => SetActiveFieldAmount("0");

        right.Controls.AddRange(new Control[] { presetLbl, exactBtn, presetsRow, numPad });

        Controls.AddRange(new Control[] { left, right });
        CancelButton = cancelBtn;
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            // Keyboard-first mode switching: Alt+1..6 and Alt+P (print receipt toggle)
            if (e.Alt)
            {
                switch (e.KeyCode)
                {
                    case Keys.D1: case Keys.NumPad1: SelectMode("Cash"); e.Handled = e.SuppressKeyPress = true; return;
                    case Keys.D2: case Keys.NumPad2: SelectMode("Card"); e.Handled = e.SuppressKeyPress = true; return;
                    case Keys.D3: case Keys.NumPad3: SelectMode("Bank"); e.Handled = e.SuppressKeyPress = true; return;
                    case Keys.D4: case Keys.NumPad4: if (_customer is not null) SelectMode("Credit"); e.Handled = e.SuppressKeyPress = true; return;
                    case Keys.D5: case Keys.NumPad5: if (_customer is not null && _customer.StoreCreditBalanceMinor > 0) SelectMode("StoreCredit"); e.Handled = e.SuppressKeyPress = true; return;
                    case Keys.D6: case Keys.NumPad6: SelectMode("Split"); e.Handled = e.SuppressKeyPress = true; return;
                    case Keys.P: _printReceiptCheck.Checked = !_printReceiptCheck.Checked; e.Handled = e.SuppressKeyPress = true; return;
                }
            }

            // Allow normal typing inside optional slip/transfer reference box
            if (_refBox.InnerBox.Focused)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    ConfirmPayment();
                }
                return;
            }

            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                ConfirmPayment();
                return;
            }

            if (TouchNumericPad.TryMapKeyboardKey(e, out var digit, out var isBack, out var isClear))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (isClear) SetActiveFieldAmount("0");
                else if (isBack) BackspaceDigit();
                else if (digit is not null) AppendDigit(digit);
            }
        };

        SelectMode("Cash");
    }

    private static (Panel Card, Label ValueLbl) CreateTenderCard(string title, int x, int y, Action onTap)
    {
        var card = new Panel { Location = new Point(x, y), Size = new Size(136, 68), BackColor = XonitTheme.Surface, Padding = new Padding(8), Cursor = Cursors.Hand };
        card.Paint += (_, e) =>
        {
            var active = card.Tag is true;
            using var pen = new Pen(active ? XonitTheme.Primary : XonitTheme.BorderStrong, active ? 2.5f : 1f);
            e.Graphics.DrawRectangle(pen, 1, 1, card.Width - 3, card.Height - 3);
        };
        var tLbl = new Label { Text = title, Location = new Point(8, 8), AutoSize = true, Font = new Font("Segoe UI", 8f, FontStyle.Bold), ForeColor = XonitTheme.TextSecondary, Cursor = Cursors.Hand };
        var vLbl = new Label { Text = "0.00", Location = new Point(6, 28), Size = new Size(124, 30), Font = new Font("Segoe UI", 13.5f, FontStyle.Bold), ForeColor = XonitTheme.DarkNavy, TextAlign = ContentAlignment.MiddleRight, Cursor = Cursors.Hand };
        card.Controls.AddRange(new Control[] { tLbl, vLbl });
        card.Click += (_, _) => onTap();
        tLbl.Click += (_, _) => onTap();
        vLbl.Click += (_, _) => onTap();
        return (card, vLbl);
    }

    private void SelectMode(string mode)
    {
        _activeMode = mode;
        var full = Money.FromMinorUnits(_totalMinor).ToString("0.00");
        _cashText = "0";
        _cardText = "0";
        _otherText = "0";

        if (mode == "Cash") { _cashText = full; _activeField = "Cash"; }
        else if (mode == "Card")
        {
            var fee = Money.CalculatePercentageMinor(_totalMinor, _cardSurchargePercent);
            _cardText = Money.FromMinorUnits(_totalMinor + fee).ToString("0.00");
            _activeField = "Card";
        }
        else if (mode is "Bank" or "Credit" or "StoreCredit") { _otherText = full; _activeField = "Other"; }
        else if (mode == "Split") { _cashText = full; _activeField = "Cash"; }

        // Show ONLY the tender card(s) relevant to the active mode (no split confusion in Cash/Card!)
        var isSplit = mode == "Split";
        _cashCard.Visible = isSplit || mode == "Cash";
        _cardCard.Visible = isSplit || mode == "Card";
        _otherCard.Visible = isSplit || mode is "Bank" or "Credit" or "StoreCredit";

        if (isSplit)
        {
            _cashCard.Location = new Point(0, 218); _cashCard.Size = new Size(136, 68); _cashValueLbl.Width = 124;
            _cardCard.Location = new Point(146, 218); _cardCard.Size = new Size(136, 68); _cardValueLbl.Width = 124;
            _otherCard.Location = new Point(292, 218); _otherCard.Size = new Size(136, 68); _otherValueLbl.Width = 124;
        }
        else if (mode == "Cash")
        {
            _cashCard.Location = new Point(0, 218); _cashCard.Size = new Size(428, 68); _cashValueLbl.Width = 412;
        }
        else if (mode == "Card")
        {
            _cardCard.Location = new Point(0, 218); _cardCard.Size = new Size(428, 68); _cardValueLbl.Width = 412;
        }
        else
        {
            _otherCard.Location = new Point(0, 218); _otherCard.Size = new Size(428, 68); _otherValueLbl.Width = 412;
        }

        _replaceOnNextDigit = true;
        foreach (var b in _methodButtons)
        {
            var selected = (string?)b.Tag == mode;
            b.FillColor = selected ? XonitTheme.DarkNavy : XonitTheme.Surface;
            b.TextColor = selected ? Color.White : XonitTheme.TextPrimary;
            b.BorderColor = selected ? XonitTheme.DarkNavy : XonitTheme.BorderStrong;
            b.Invalidate();
        }
        RefreshValues();
    }

    private void SelectField(string field)
    {
        _activeField = field;
        _replaceOnNextDigit = true;
        RefreshValues();
    }

    private string GetActiveText() => _activeField switch { "Card" => _cardText, "Other" => _otherText, _ => _cashText };

    private void SetActiveFieldAmount(string value)
    {
        if (_activeField == "Card") _cardText = value;
        else if (_activeField == "Other") _otherText = value;
        else _cashText = value;
        _replaceOnNextDigit = true;
        RefreshValues();
    }

    private void AppendDigit(string d)
    {
        var cur = _replaceOnNextDigit ? "" : GetActiveText();
        _replaceOnNextDigit = false;
        if (d == "." && cur.Contains('.')) return;
        var next = (cur == "0" && d != ".") ? d : cur + d;
        if (string.IsNullOrEmpty(next)) next = "0";

        if (_activeField == "Card") _cardText = next;
        else if (_activeField == "Other") _otherText = next;
        else _cashText = next;
        RefreshValues();
    }

    private void BackspaceDigit()
    {
        _replaceOnNextDigit = false;
        var cur = GetActiveText();
        var next = cur.Length > 1 ? cur[..^1] : "0";
        if (_activeField == "Card") _cardText = next;
        else if (_activeField == "Other") _otherText = next;
        else _cashText = next;
        RefreshValues();
    }

    private void RefreshValues()
    {
        _cashValueLbl.Text = _cashText;
        _cardValueLbl.Text = _cardText;
        _otherValueLbl.Text = _otherText;

        _cashCard.Tag = _activeField == "Cash";
        _cardCard.Tag = _activeField == "Card";
        _otherCard.Tag = _activeField == "Other";
        _cashCard.Invalidate();
        _cardCard.Invalidate();
        _otherCard.Invalidate();

        decimal.TryParse(_cashText, out var cash);
        decimal.TryParse(_cardText, out var card);
        decimal.TryParse(_otherText, out var other);
        var cashMinor = Money.ToMinorUnits(Math.Max(0m, cash));
        var cardMinor = Money.ToMinorUnits(Math.Max(0m, card));
        var otherMinor = Money.ToMinorUnits(Math.Max(0m, other));

        // Calculate card surcharge/interest fee when paying by card (Card mode or Split with card portion)
        var cardFeeMinor = 0L;
        if (_cardSurchargePercent > 0m && (_activeMode == "Card" || cardMinor > 0))
        {
            var baseForCard = _activeMode == "Card" ? _totalMinor : Math.Min(cardMinor, Math.Max(0L, _totalMinor - cashMinor - otherMinor));
            cardFeeMinor = Money.CalculatePercentageMinor(baseForCard, _cardSurchargePercent);
        }
        CardSurchargeMinor = cardFeeMinor;
        var effectiveDue = _totalMinor + cardFeeMinor;

        _dueAmountLbl.Text = Money.Format(effectiveDue);
        _surchargeLbl.Text = cardFeeMinor > 0
            ? $"Includes {_cardSurchargePercent:0.##}% card fee: +{Money.Format(cardFeeMinor)} (Bill: {Money.Format(_totalMinor)})"
            : string.Empty;

        var paid = cashMinor + cardMinor + otherMinor;
        var diff = paid - effectiveDue;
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
        decimal.TryParse(_cashText, out var cash);
        decimal.TryParse(_cardText, out var card);
        decimal.TryParse(_otherText, out var other);
        var cashMinor = Money.ToMinorUnits(Math.Max(0m, cash));
        var cardMinor = Money.ToMinorUnits(Math.Max(0m, card));
        var otherMinor = Money.ToMinorUnits(Math.Max(0m, other));

        var effectiveDue = _totalMinor + CardSurchargeMinor;
        if (cashMinor + cardMinor + otherMinor < effectiveDue)
        {
            MessageBox.Show($"Total payment is less than the amount due ({Money.Format(effectiveDue)}).", "Insufficient Payment", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var otherMethod = _activeMode switch
        {
            "Credit" => PaymentMethod.CustomerCredit,
            "StoreCredit" => PaymentMethod.StoreCredit,
            _ => PaymentMethod.BankTransfer
        };

        if (otherMinor > 0 && otherMethod is PaymentMethod.CustomerCredit or PaymentMethod.StoreCredit && _customer is null)
        {
            MessageBox.Show("Please select a customer before using Credit.", "Customer Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var refText = string.IsNullOrWhiteSpace(_refBox.Text) ? null : _refBox.Text.Trim();
        var cardRef = CardSurchargeMinor > 0
            ? (string.IsNullOrWhiteSpace(refText) ? $"Card Fee {_cardSurchargePercent:0.##}%: {Money.Format(CardSurchargeMinor)}" : $"{refText} | Card Fee {_cardSurchargePercent:0.##}%: {Money.Format(CardSurchargeMinor)}")
            : refText;
        Payments.Clear();
        if (cashMinor > 0) Payments.Add(new CheckoutPaymentInput(PaymentMethod.Cash, cashMinor));
        if (cardMinor > 0) Payments.Add(new CheckoutPaymentInput(PaymentMethod.Card, cardMinor, cardRef));
        if (otherMinor > 0) Payments.Add(new CheckoutPaymentInput(otherMethod, otherMinor, refText));

        DialogResult = DialogResult.OK;
        Close();
    }
}

public sealed class ReceiptPreviewDialog : Form
{
    public ReceiptPreviewDialog(Receipt receipt, AppServices services, string? printWarning = null)
    {
        Text = receipt.IsReprint ? $"Bill Reprint — {receipt.ReceiptNumber}" : $"Bill Preview — {receipt.ReceiptNumber}";
        ClientSize = new Size(496, 652);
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
                Size = new Size(464, 40),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 10, 0)
            };
            Controls.Add(warn);
            topOffset = 62;
        }

        // Scrollable real graphical bill preview (shows uploaded logo + complete business details!)
        var scrollHost = new Panel
        {
            Location = new Point(16, topOffset),
            Size = new Size(464, 560 - topOffset),
            AutoScroll = true,
            BackColor = Color.FromArgb(228, 228, 231),
            Padding = new Padding(24, 14, 24, 14)
        };

        var fallbackLogo = Path.Combine(AppContext.BaseDirectory, "Assets", "xonit_logo.png");
        var previewBmp = RetailPOS.Desktop.Hardware.WindowsUnicodeReceiptPrinter.RenderPreviewBitmap(
            receipt,
            receipt.PaperWidth == PaperWidth.Mm58 ? 300 : 388,
            File.Exists(fallbackLogo) ? fallbackLogo : null);

        var paperBox = new PictureBox
        {
            Image = previewBmp,
            Size = previewBmp.Size,
            Location = new Point(Math.Max(12, (scrollHost.ClientSize.Width - previewBmp.Width - 20) / 2), 14),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.White
        };
        scrollHost.Controls.Add(paperBox);

        var printBtn = TouchButton.Primary("PRINT BILL", TouchMetrics.DialogButtonHeight);
        printBtn.Location = new Point(16, 578);
        printBtn.Size = new Size(164, TouchMetrics.DialogButtonHeight);
        printBtn.Click += async (_, _) =>
        {
            try
            {
                var printer = await services.CreateReceiptPrinterAsync();
                if (printer is null)
                {
                    MessageBox.Show("Configure a Printer Target in Settings first (use 'win:Printer Name' for logo & Unicode printing).", "Printer Not Configured", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                await printer.PrintReceiptAsync(receipt);
                MessageBox.Show("Bill sent to printer.", "Printed", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Print failed: {ex.Message}", "Print Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        var htmlBtn = TouchButton.Secondary("SAVE HTML / PDF", TouchMetrics.DialogButtonHeight);
        htmlBtn.Location = new Point(190, 578);
        htmlBtn.Size = new Size(166, TouchMetrics.DialogButtonHeight);
        htmlBtn.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog
            {
                Filter = "HTML Print Bill (*.html)|*.html",
                FileName = $"Bill_{receipt.ReceiptNumber.Replace("/", "-")}.html"
            };
            if (sfd.ShowDialog(this) != DialogResult.OK) return;
            var html = RetailPOS.Desktop.Hardware.WindowsUnicodeReceiptPrinter.BuildHtmlBill(receipt);
            File.WriteAllText(sfd.FileName, html, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            MessageBox.Show($"Bill saved to:\n{sfd.FileName}\n\nOpen in any browser and press Print → Save as PDF.", "Bill Exported", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        var closeBtn = TouchButton.Secondary("CLOSE", TouchMetrics.DialogButtonHeight);
        closeBtn.Location = new Point(366, 578);
        closeBtn.Size = new Size(114, TouchMetrics.DialogButtonHeight);
        closeBtn.DialogResult = DialogResult.OK;

        Controls.AddRange(new Control[] { scrollHost, printBtn, htmlBtn, closeBtn });
        Disposed += (_, _) => previewBmp.Dispose();
        CancelButton = closeBtn;
    }
}

public sealed class ProductPickerDialog : Form
{
    private readonly AppServices _services;
    private readonly TouchTextBox _searchBox;
    private readonly DataGridView _grid;
    private IReadOnlyList<Product> _results = Array.Empty<Product>();

    public Product? SelectedProduct { get; private set; }

    public ProductPickerDialog(AppServices services, string title = "Select Product")
    {
        _services = services;
        Text = title;
        ClientSize = new Size(700, 520);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        _searchBox = new TouchTextBox("Search product name, SKU, or barcode...", showKeyboardButton: true)
        {
            Location = new Point(16, 16),
            Width = 540
        };
        _searchBox.InnerBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await LoadAsync(autoSelectSingleBarcode: true);
            }
        };

        var searchBtn = TouchButton.Primary("Search", TouchMetrics.InputHeight);
        searchBtn.Location = new Point(566, 16);
        searchBtn.Width = 118;
        searchBtn.Click += async (_, _) => await LoadAsync();

        var gridCard = XonitTheme.CreateCard(new Padding(1));
        gridCard.Location = new Point(16, 78);
        gridCard.Size = new Size(668, 354);
        _grid = XonitTheme.CreateStyledGrid();
        _grid.Columns.Add("SKU", "SKU");
        _grid.Columns.Add("Name", "PRODUCT NAME");
        _grid.Columns.Add("Barcode", "BARCODE");
        _grid.Columns.Add("Stock", "STOCK");
        _grid.CellDoubleClick += (_, _) => ConfirmSelection();
        gridCard.Controls.Add(_grid);

        var selectBtn = TouchButton.Success("Select Product", TouchMetrics.DialogButtonHeight);
        selectBtn.Location = new Point(386, 446);
        selectBtn.Width = 176;
        selectBtn.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        selectBtn.Click += (_, _) => ConfirmSelection();

        var cancelBtn = TouchButton.Secondary("Cancel", TouchMetrics.DialogButtonHeight);
        cancelBtn.Location = new Point(572, 446);
        cancelBtn.Width = 112;
        cancelBtn.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[] { _searchBox, searchBtn, gridCard, selectBtn, cancelBtn });
        CancelButton = cancelBtn;
        Load += async (_, _) => await LoadAsync();
        Shown += (_, _) => _searchBox.InnerBox.Focus();
    }

    private async Task LoadAsync(bool autoSelectSingleBarcode = false)
    {
        var raw = _searchBox.Text.Trim();
        var effective = raw;
        if (!string.IsNullOrEmpty(raw))
        {
            var analysis = BarcodeIntelligenceEngine.Analyze(raw);
            if (!string.IsNullOrEmpty(analysis.LookupBarcode) && analysis.Format is BarcodeFormat.Gs1128 or BarcodeFormat.Gtin14)
                effective = analysis.LookupBarcode;
        }

        var page = await _services.ProductService.SearchAsync(new ProductSearchQuery { SearchText = effective, Page = 1, PageSize = 100 });
        _results = page.Items;
        _grid.SuspendLayout();
        _grid.Rows.Clear();
        foreach (var p in _results)
            _grid.Rows.Add(p.Sku, p.ProductName, p.PrimaryBarcode ?? "-", $"{Quantity.Format(p.AvailableStockMilli)} {p.UnitCode}");
        _grid.ResumeLayout();
        if (_results.Count > 0)
            _grid.Rows[0].Selected = true;

        if (autoSelectSingleBarcode && !string.IsNullOrEmpty(raw))
        {
            if (_results.Count == 1)
            {
                ConfirmSelection();
                return;
            }
            _searchBox.InnerBox.SelectAll();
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

public sealed class CustomerPickerDialog : Form
{
    private readonly AppServices _services;
    private readonly TouchTextBox _searchBox;
    private readonly DataGridView _grid;
    private IReadOnlyList<Customer> _results = Array.Empty<Customer>();

    public Customer? SelectedCustomer { get; private set; }
    public bool ClearedWalkIn { get; private set; }

    public CustomerPickerDialog(AppServices services)
    {
        _services = services;
        Text = "Select Customer";
        ClientSize = new Size(720, 520);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        _searchBox = new TouchTextBox("Search customer by name, code, or phone...", showKeyboardButton: true)
        {
            Location = new Point(16, 16),
            Width = 560
        };
        _searchBox.InnerBox.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await LoadAsync(); } };

        var searchBtn = TouchButton.Primary("Search", TouchMetrics.InputHeight);
        searchBtn.Location = new Point(586, 16);
        searchBtn.Width = 118;
        searchBtn.Click += async (_, _) => await LoadAsync();

        var gridCard = XonitTheme.CreateCard(new Padding(1));
        gridCard.Location = new Point(16, 78);
        gridCard.Size = new Size(688, 354);
        _grid = XonitTheme.CreateStyledGrid();
        _grid.Columns.Add("Code", "CODE");
        _grid.Columns.Add("Name", "NAME");
        _grid.Columns.Add("Phone", "PHONE");
        _grid.Columns.Add("Credit", "AVAIL. CREDIT");
        _grid.Columns.Add("Balance", "OWED");
        _grid.CellDoubleClick += (_, _) => ConfirmSelection();
        gridCard.Controls.Add(_grid);

        var walkInBtn = TouchButton.Warning("Walk-In (Clear)", TouchMetrics.DialogButtonHeight);
        walkInBtn.Location = new Point(16, 446);
        walkInBtn.Width = 170;
        walkInBtn.Click += (_, _) => { ClearedWalkIn = true; SelectedCustomer = null; DialogResult = DialogResult.OK; Close(); };

        var selectBtn = TouchButton.Success("Select Customer", TouchMetrics.DialogButtonHeight);
        selectBtn.Location = new Point(406, 446);
        selectBtn.Width = 178;
        selectBtn.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        selectBtn.Click += (_, _) => ConfirmSelection();

        var cancelBtn = TouchButton.Secondary("Cancel", TouchMetrics.DialogButtonHeight);
        cancelBtn.Location = new Point(594, 446);
        cancelBtn.Width = 110;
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
            _grid.Rows.Add(c.CustomerCode, c.FullName, c.Phone ?? "-", Money.Format(c.AvailableCreditMinor), Money.Format(c.OutstandingBalanceMinor));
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
    private readonly TouchTextBox _userBox;
    private readonly TouchTextBox _passBox;
    private readonly Label _errorLbl;

    public User? ApprovedByUser { get; private set; }

    public ManagerApprovalDialog(AppServices services, string requiredPermission, string actionDescription)
    {
        _services = services;
        _requiredPermission = requiredPermission;
        Text = "Manager Approval Required";
        ClientSize = new Size(440, 344);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var infoLbl = new Label
        {
            Text = $"Supervisor authorization needed for:\n{actionDescription}",
            Location = new Point(24, 16),
            Size = new Size(392, 46),
            ForeColor = XonitTheme.TextPrimary,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold)
        };

        _userBox = new TouchTextBox("Manager / Owner username", showKeyboardButton: true) { Location = new Point(24, 92), Width = 392 };
        _passBox = new TouchTextBox("Password", showKeyboardButton: true, isPassword: true) { Location = new Point(24, 174), Width = 392 };
        _errorLbl = new Label { Location = new Point(24, 232), Size = new Size(392, 22), ForeColor = XonitTheme.Danger, Font = XonitTheme.SmallBoldFont };

        var approveBtn = TouchButton.Primary("AUTHORIZE", TouchMetrics.DialogButtonHeight);
        approveBtn.Location = new Point(24, 264);
        approveBtn.Size = new Size(256, TouchMetrics.DialogButtonHeight);
        approveBtn.Click += async (_, _) => await TryAuthorizeAsync(approveBtn);

        var cancelBtn = TouchButton.Secondary("Cancel", TouchMetrics.DialogButtonHeight);
        cancelBtn.Location = new Point(290, 264);
        cancelBtn.Size = new Size(126, TouchMetrics.DialogButtonHeight);
        cancelBtn.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[]
        {
            infoLbl,
            XonitTheme.CreateFieldLabel("USERNAME", 24, 70), _userBox,
            XonitTheme.CreateFieldLabel("PASSWORD", 24, 152), _passBox,
            _errorLbl,
            approveBtn, cancelBtn
        });
        CancelButton = cancelBtn;
    }

    private async Task TryAuthorizeAsync(TouchButton approveBtn)
    {
        _errorLbl.Text = string.Empty;
        var username = _userBox.Text.Trim();
        var password = _passBox.Text;
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
        {
            _errorLbl.Text = "Enter both username and password.";
            return;
        }

        approveBtn.IsLoading = true;
        try
        {
            var approver = await _services.Auth.LoginAsync(username, password);
            if (approver is null) { _errorLbl.Text = "Invalid credentials."; return; }

            var allowed = await _services.PermissionService.HasPermissionAsync(approver.UserId, _requiredPermission);
            if (!allowed) { _errorLbl.Text = $"'{approver.DisplayName}' lacks permission ({_requiredPermission})."; return; }

            ApprovedByUser = approver;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex) { _errorLbl.Text = ex.Message; }
        finally { approveBtn.IsLoading = false; }
    }
}

/// <summary>
/// Touch-friendly Recent Bills / Reprint Picker dialog (avoids manually typing receipt numbers).
/// </summary>
public sealed class RecentBillsDialog : Form
{
    private readonly AppServices _services;
    private readonly TouchTextBox _searchBox;
    private readonly DataGridView _grid;
    private List<Sale> _allSales = new();
    private List<Sale> _filtered = new();

    public Sale? SelectedSale { get; private set; }

    public RecentBillsDialog(AppServices services, string title = "Recent Bills — Select to Reprint")
    {
        _services = services;
        Text = title;
        ClientSize = new Size(760, 540);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        _searchBox = new TouchTextBox("Filter by receipt number or date (YYYY-MM-DD)...", showKeyboardButton: true)
        {
            Location = new Point(16, 16),
            Width = 594
        };
        _searchBox.InnerBox.TextChanged += (_, _) => ApplyFilter();

        var refreshBtn = TouchButton.Primary("Refresh", TouchMetrics.InputHeight);
        refreshBtn.Location = new Point(620, 16);
        refreshBtn.Width = 124;
        refreshBtn.Click += async (_, _) => await LoadSalesAsync();

        var gridCard = XonitTheme.CreateCard(new Padding(1));
        gridCard.Location = new Point(16, 78);
        gridCard.Size = new Size(728, 376);
        _grid = XonitTheme.CreateStyledGrid();
        _grid.Columns.Add("Receipt", "RECEIPT NUMBER");
        _grid.Columns.Add("DateTime", "DATE / TIME");
        _grid.Columns.Add("Total", "TOTAL");
        _grid.Columns.Add("Status", "STATUS");
        _grid.CellDoubleClick += (_, _) => ConfirmSelection();
        gridCard.Controls.Add(_grid);

        var selectBtn = TouchButton.Success("Select Bill", TouchMetrics.DialogButtonHeight);
        selectBtn.Location = new Point(448, 468);
        selectBtn.Width = 176;
        selectBtn.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        selectBtn.Click += (_, _) => ConfirmSelection();

        var cancelBtn = TouchButton.Secondary("Cancel", TouchMetrics.DialogButtonHeight);
        cancelBtn.Location = new Point(634, 468);
        cancelBtn.Width = 110;
        cancelBtn.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[] { _searchBox, refreshBtn, gridCard, selectBtn, cancelBtn });
        CancelButton = cancelBtn;
        Load += async (_, _) => await LoadSalesAsync();
    }

    private async Task LoadSalesAsync()
    {
        var from = DateTime.Today.AddDays(-30).ToString("yyyy-MM-dd");
        var to = DateTime.Today.ToString("yyyy-MM-dd");
        _allSales = (await _services.Sales.GetByDateRangeAsync(from, to, limit: 150)).ToList();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var q = _searchBox.Text.Trim();
        _filtered = string.IsNullOrEmpty(q)
            ? _allSales
            : _allSales.Where(s =>
                s.ReceiptNumber.Contains(q, StringComparison.OrdinalIgnoreCase)
                || s.SaleDateLocal.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        _grid.SuspendLayout();
        _grid.Rows.Clear();
        foreach (var s in _filtered)
        {
            _grid.Rows.Add(
                s.ReceiptNumber,
                s.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                Money.Format(s.TotalMinor),
                s.Status.ToString());
        }
        _grid.ResumeLayout();
        if (_grid.Rows.Count > 0) _grid.Rows[0].Selected = true;
    }

    private void ConfirmSelection()
    {
        if (_grid.SelectedRows.Count == 0) return;
        var idx = _grid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _filtered.Count) return;
        SelectedSale = _filtered[idx];
        DialogResult = DialogResult.OK;
        Close();
    }
}

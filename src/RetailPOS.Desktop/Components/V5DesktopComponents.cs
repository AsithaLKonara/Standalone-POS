using System.Drawing;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Desktop.Components;

/// <summary>
/// Secondary-monitor Dual-Screen Customer Display (zero extra hardware cost via HDMI/VGA).
/// Note: The canonical WindowsUnicodeReceiptPrinter lives in RetailPOS.Desktop.Hardware.
/// </summary>
public sealed class CustomerDisplayForm : Form
{
    private readonly Label _storeLbl;
    private readonly Label _lastItemLbl;
    private readonly Label _totalLbl;
    private readonly Label _savingsLbl;

    public CustomerDisplayForm(string storeName = "XONIT Supermarket")
    {
        Text = "XONIT Customer Display";
        XonitTheme.ApplyAppIcon(this);
        BackColor = XonitTheme.DarkNavy;
        ForeColor = Color.White;
        FormBorderStyle = FormBorderStyle.None;
        Size = new Size(800, 480);
        StartPosition = FormStartPosition.Manual;

        _storeLbl = new Label { Text = storeName, Font = new Font("Segoe UI", 24f, FontStyle.Bold), ForeColor = Color.White, Location = new Point(40, 36), AutoSize = true };
        _lastItemLbl = new Label { Text = "Welcome!", Font = new Font("Segoe UI", 28f, FontStyle.Regular), ForeColor = Color.FromArgb(212, 212, 216), Location = new Point(40, 140), Size = new Size(720, 90) };
        _totalLbl = new Label { Text = "TOTAL: Rs. 0.00", Font = new Font("Segoe UI", 42f, FontStyle.Bold), ForeColor = ColorTranslator.FromHtml("#4ADE80"), Location = new Point(40, 260), AutoSize = true };
        _savingsLbl = new Label { Text = string.Empty, Font = new Font("Segoe UI", 18f, FontStyle.Bold), ForeColor = ColorTranslator.FromHtml("#FBBF24"), Location = new Point(40, 350), AutoSize = true };

        Controls.AddRange(new Control[] { _storeLbl, _lastItemLbl, _totalLbl, _savingsLbl });
    }

    public void SetStoreName(string storeName) => _storeLbl.Text = storeName;

    public void UpdateDisplay(string lastItemText, long totalMinor, long savingsMinor)
    {
        _lastItemLbl.Text = lastItemText;
        _totalLbl.Text = $"TOTAL: {Money.Format(totalMinor)}";
        _savingsLbl.Text = savingsMinor > 0 ? $"You saved {Money.Format(savingsMinor)} today!" : string.Empty;
    }

    public void MoveToSecondaryScreenIfAvailable()
    {
        var secondary = Screen.AllScreens.FirstOrDefault(s => !s.Primary);
        if (secondary is not null)
        {
            Location = secondary.Bounds.Location;
            Size = secondary.Bounds.Size;
        }
    }
}

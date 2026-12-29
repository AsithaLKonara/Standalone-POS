using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Net;
using System.Text;
using RetailPOS.Application.Authorization;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Desktop.Forms;

public sealed record DaySummaryLine(string Label, string Value, bool Bold = false, bool Separator = false);

public sealed record DaySummaryReport(
    string StoreName,
    string StoreAddress,
    string StorePhone,
    string TerminalId,
    string CashierName,
    string BusinessDate,
    string ReportNumber,
    long? CashSessionId,
    DateTime? OpenedAtUtc,
    DateTime? ClosedAtUtc,
    int Transactions,
    long OpeningFloatMinor,
    long GrossSalesMinor,
    long DiscountsMinor,
    long ReturnsMinor,
    long VatTotalMinor,
    long NetSalesMinor,
    int VoidCount,
    long VoidTotalMinor,
    long ExpectedCashMinor,
    long ActualCashMinor,
    long VarianceMinor,
    IReadOnlyList<(string Method, int Count, long TotalMinor)> Payments,
    PaperWidth PaperWidth)
{
    public IReadOnlyList<DaySummaryLine> ToLines()
    {
        var list = new List<DaySummaryLine>
        {
            new("Report #", ReportNumber, Bold: true),
            new("Date", BusinessDate),
            new("Terminal", TerminalId),
            new("Cashier", CashierName),
        };
        if (CashSessionId.HasValue)
            list.Add(new("Shift #", CashSessionId.Value.ToString()));
        if (OpenedAtUtc.HasValue)
            list.Add(new("Opened", OpenedAtUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")));
        if (ClosedAtUtc.HasValue)
            list.Add(new("Closed", ClosedAtUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")));

        list.Add(new("", "", Separator: true));
        list.Add(new("Bills / Transactions", Transactions.ToString(), Bold: true));
        list.Add(new("Gross Sales", Money.Format(GrossSalesMinor)));
        list.Add(new("Discounts", $"-{Money.Format(DiscountsMinor)}"));
        list.Add(new("Returns / Refunds", $"-{Money.Format(ReturnsMinor)}"));
        list.Add(new("VAT Included", Money.Format(VatTotalMinor)));
        list.Add(new("NET SALES", Money.Format(NetSalesMinor), Bold: true));
        list.Add(new($"Voids ({VoidCount})", Money.Format(VoidTotalMinor)));

        if (Payments.Count > 0)
        {
            list.Add(new("", "", Separator: true));
            list.Add(new("PAYMENT BREAKDOWN", "", Bold: true));
            foreach (var (method, count, total) in Payments)
                list.Add(new($"{method} ({count})", Money.Format(total)));
        }

        list.Add(new("", "", Separator: true));
        list.Add(new("CASH DRAWER", "", Bold: true));
        list.Add(new("Opening Float", Money.Format(OpeningFloatMinor)));
        list.Add(new("Expected Cash", Money.Format(ExpectedCashMinor)));
        list.Add(new("Counted Cash", Money.Format(ActualCashMinor), Bold: true));
        list.Add(new("Variance (Over/Short)", Money.Format(VarianceMinor), Bold: true));
        return list;
    }
}

public static class ShiftWorkflow
{
    /// <summary>
    /// Ensures an active shift is open before the user can enter the POS dashboard.
    /// Returns true if a shift is open; false if the user cancelled back to login.
    /// </summary>
    public static async Task<bool> EnsureShiftOpenAsync(AppServices services, User user, IWin32Window? owner = null)
    {
        var existing = await services.CashSessionService.GetOpenSessionAsync(services.ActiveTerminalId);
        if (existing is not null)
            return true;

        using var dlg = new ShiftOpenDialog(services, user);
        return owner is null ? dlg.ShowDialog() == DialogResult.OK : dlg.ShowDialog(owner) == DialogResult.OK;
    }

    public static async Task<DaySummaryReport> BuildDaySummaryAsync(
        AppServices services,
        User cashier,
        string businessDateLocal,
        string reportNumber,
        CashSession? session,
        long expectedCashMinor,
        long actualCashMinor,
        long varianceMinor)
    {
        var storeName = await services.Settings.GetValueAsync("store.name") ?? "XONIT Retail POS";
        var storeAddress = await services.Settings.GetValueAsync("store.address") ?? string.Empty;
        var storePhone = await services.Settings.GetValueAsync("store.phone") ?? string.Empty;
        var widthStr = await services.Settings.GetValueAsync("printer.width") ?? "80mm";
        var paperWidth = widthStr.Contains("58") ? PaperWidth.Mm58 : PaperWidth.Mm80;

        var effectiveDate = session?.OpenedAtUtc.ToLocalTime().ToString("yyyy-MM-dd") ?? businessDateLocal;
        var endDate = session is not null
            ? (session.ClosedAtUtc ?? DateTime.UtcNow).ToLocalTime().ToString("yyyy-MM-dd")
            : effectiveDate;
        if (string.CompareOrdinal(endDate, effectiveDate) < 0)
            endDate = effectiveDate;

        var z = await services.ZReports.BuildXReportAsync(effectiveDate, session?.CashSessionId);
        var dailyRows = await services.Reports.GetDailySalesReportAsync(effectiveDate, endDate);
        var totalTransactions = dailyRows.Sum(d => d.Transactions);
        var payments = (await services.Reports.GetPaymentReportAsync(effectiveDate, endDate))
            .Select(p => (p.Method.ToString(), p.Count, p.TotalMinor))
            .ToList();

        return new DaySummaryReport(
            StoreName: storeName,
            StoreAddress: storeAddress,
            StorePhone: storePhone,
            TerminalId: services.ActiveTerminalId,
            CashierName: session?.CashierName ?? cashier.DisplayName,
            BusinessDate: effectiveDate,
            ReportNumber: reportNumber,
            CashSessionId: session?.CashSessionId,
            OpenedAtUtc: session?.OpenedAtUtc,
            ClosedAtUtc: session?.ClosedAtUtc ?? DateTime.UtcNow,
            Transactions: totalTransactions,
            OpeningFloatMinor: session?.OpeningCashMinor ?? 0,
            GrossSalesMinor: z.GrossSalesMinor,
            DiscountsMinor: z.DiscountsMinor,
            ReturnsMinor: z.ReturnsMinor,
            VatTotalMinor: z.VatTotalMinor,
            NetSalesMinor: z.NetSalesMinor,
            VoidCount: z.VoidCount,
            VoidTotalMinor: z.VoidTotalMinor,
            ExpectedCashMinor: expectedCashMinor,
            ActualCashMinor: actualCashMinor,
            VarianceMinor: varianceMinor,
            Payments: payments,
            PaperWidth: paperWidth);
    }

    public static Bitmap RenderDaySummaryBitmap(DaySummaryReport report, int paperWidthPx = 380)
    {
        var lines = report.ToLines();
        const float padX = 18f;
        const float padY = 16f;
        var lineH = 21f;
        var headerH = 92f;
        var footerH = 44f;
        var totalH = Math.Max(340, (int)Math.Ceiling(padY * 2 + headerH + lines.Count * lineH + footerH));

        var bmp = new Bitmap(paperWidthPx, totalH);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.White);

        DrawDaySummary(g, report, paperWidthPx - padX * 2, padX, padY);
        return bmp;
    }

    public static void DrawDaySummary(Graphics g, DaySummaryReport report, float width, float startX, float startY)
    {
        var is58 = report.PaperWidth == PaperWidth.Mm58 || width < 245;
        using var brush = new SolidBrush(Color.FromArgb(20, 20, 24));
        using var muted = new SolidBrush(Color.FromArgb(82, 82, 91));
        using var dash = new Pen(Color.FromArgb(140, 140, 148), 1f) { DashStyle = DashStyle.Dash };
        using var titleFont = new Font("Nirmala UI", is58 ? 10.5f : 12.5f, FontStyle.Bold);
        using var badgeFont = new Font("Nirmala UI", is58 ? 8.5f : 9.5f, FontStyle.Bold);
        using var bodyFont = new Font("Nirmala UI", is58 ? 7.5f : 8.5f, FontStyle.Regular);
        using var boldFont = new Font("Nirmala UI", is58 ? 7.5f : 8.5f, FontStyle.Bold);
        using var center = new StringFormat { Alignment = StringAlignment.Center };
        using var left = new StringFormat { Alignment = StringAlignment.Near };
        using var right = new StringFormat { Alignment = StringAlignment.Far };

        float y = startY;
        g.DrawString(report.StoreName, titleFont, brush, new RectangleF(startX, y, width, 24), center);
        y += 24;
        if (!string.IsNullOrWhiteSpace(report.StoreAddress))
        {
            g.DrawString(report.StoreAddress, bodyFont, muted, new RectangleF(startX, y, width, 16), center);
            y += 16;
        }
        if (!string.IsNullOrWhiteSpace(report.StorePhone))
        {
            g.DrawString($"Tel: {report.StorePhone}", bodyFont, muted, new RectangleF(startX, y, width, 16), center);
            y += 16;
        }
        g.DrawString("DAY SALE SUMMARY / Z-REPORT", badgeFont, brush, new RectangleF(startX, y + 2, width, 20), center);
        y += 24;
        g.DrawLine(dash, startX, y, startX + width, y);
        y += 8;

        foreach (var line in report.ToLines())
        {
            if (line.Separator)
            {
                y += 4;
                g.DrawLine(dash, startX, y, startX + width, y);
                y += 7;
                continue;
            }
            var font = line.Bold ? boldFont : bodyFont;
            g.DrawString(line.Label, font, brush, new RectangleF(startX, y, width * 0.6f, 19), left);
            if (!string.IsNullOrEmpty(line.Value))
                g.DrawString(line.Value, font, brush, new RectangleF(startX + width * 0.45f, y, width * 0.55f, 19), right);
            y += 19;
        }

        y += 6;
        g.DrawLine(dash, startX, y, startX + width, y);
        y += 8;
        g.DrawString($"Printed: {DateTime.Now:yyyy-MM-dd HH:mm:ss}", bodyFont, muted, new RectangleF(startX, y, width, 16), center);
    }

    public static async Task PrintDaySummaryAsync(AppServices services, DaySummaryReport report, CancellationToken cancellationToken = default)
    {
        var target = (await services.Settings.GetValueAsync("printer.target") ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(target))
            throw new InvalidOperationException("Configure a Printer Target in Settings first (use 'win:Printer Name' for Windows printers or COM/USB/IP for thermal printers).");

        if (target.StartsWith("win:", StringComparison.OrdinalIgnoreCase))
        {
            var printerName = target[4..].Trim();
            var cfg = await services.LoadPrinterPrintSettingsAsync(cancellationToken);
            await Task.Run(() =>
            {
                using var doc = new PrintDocument();
                if (!string.IsNullOrWhiteSpace(printerName))
                    doc.PrinterSettings.PrinterName = printerName;
                if (!doc.PrinterSettings.IsValid)
                    throw new InvalidOperationException($"Windows printer '{printerName}' is not available or invalid.");

                doc.PrinterSettings.Copies = (short)cfg.GetEffectiveCopies();
                doc.DefaultPageSettings.Landscape = cfg.Landscape;
                var widthHundredths = cfg.GetPaperWidthHundredthsInch();
                var mLeft = cfg.GetMarginLeftHundredthsInch();
                var mRight = cfg.GetMarginRightHundredthsInch();
                var mTop = cfg.GetMarginTopHundredthsInch();
                var mBottom = cfg.GetMarginBottomHundredthsInch();
                var printableW = cfg.GetPrintableWidthHundredthsInch();
                var estHeight = cfg.AutoHeight
                    ? Math.Max(320, 140 + report.ToLines().Count * 20 + mTop + mBottom + cfg.GetBottomFeedHundredthsInch())
                    : cfg.GetFixedPaperHeightHundredthsInch();
                doc.DefaultPageSettings.Margins = new Margins(mLeft, mRight, mTop, mBottom);
                doc.DefaultPageSettings.PaperSize = new PaperSize(cfg.PaperPreset, widthHundredths, estHeight);
                doc.PrintPage += (_, e) =>
                {
                    DrawDaySummary(e.Graphics!, report, printableW, Math.Max(0f, cfg.GetOffsetXHundredthsInch()), 0f);
                    e.HasMorePages = false;
                };
                doc.Print();
            }, cancellationToken);
            return;
        }

        // Raw ESC/POS thermal text printing
        var widthCols = report.PaperWidth == PaperWidth.Mm58 ? 32 : 42;
        var sb = new StringBuilder();
        var sep = new string('-', widthCols);
        sb.AppendLine(CenterText(report.StoreName, widthCols));
        if (!string.IsNullOrWhiteSpace(report.StoreAddress))
            sb.AppendLine(CenterText(report.StoreAddress, widthCols));
        if (!string.IsNullOrWhiteSpace(report.StorePhone))
            sb.AppendLine(CenterText($"Tel: {report.StorePhone}", widthCols));
        sb.AppendLine(CenterText("DAY SALE SUMMARY", widthCols));
        sb.AppendLine(sep);
        foreach (var line in report.ToLines())
        {
            if (line.Separator) { sb.AppendLine(sep); continue; }
            if (string.IsNullOrEmpty(line.Value)) { sb.AppendLine(line.Label); continue; }
            var pad = Math.Max(1, widthCols - line.Label.Length - line.Value.Length);
            sb.AppendLine(line.Label + new string(' ', pad) + line.Value);
        }
        sb.AppendLine(sep);
        sb.AppendLine(CenterText($"Printed: {DateTime.Now:yyyy-MM-dd HH:mm}", widthCols));
        sb.AppendLine("\n\n\n");

        var raw = Encoding.UTF8.GetBytes(sb.ToString());
        await RawReceiptTransport.SendAsync(target, raw, cancellationToken);
    }

    public static string BuildDaySummaryHtml(DaySummaryReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>Day Sale Summary</title>");
        sb.AppendLine("<style>body{font-family:'Segoe UI',sans-serif;max-width:340px;margin:20px auto;padding:16px;border:1px solid #ddd;}h2,h4,p{text-align:center;margin:4px 0;}hr{border:none;border-top:1px dashed #888;margin:10px 0;}table{width:100%;border-collapse:collapse;font-size:13px;}td{padding:3px 0;}td:last-child{text-align:right;}.b{font-weight:700;}</style></head><body>");
        sb.AppendLine($"<h2>{WebUtility.HtmlEncode(report.StoreName)}</h2>");
        if (!string.IsNullOrWhiteSpace(report.StoreAddress))
            sb.AppendLine($"<p>{WebUtility.HtmlEncode(report.StoreAddress)}</p>");
        if (!string.IsNullOrWhiteSpace(report.StorePhone))
            sb.AppendLine($"<p>Tel: {WebUtility.HtmlEncode(report.StorePhone)}</p>");
        sb.AppendLine("<h4>DAY SALE SUMMARY / Z-REPORT</h4><hr><table>");
        foreach (var line in report.ToLines())
        {
            if (line.Separator)
            {
                sb.AppendLine("</table><hr><table>");
                continue;
            }
            var cls = line.Bold ? " class='b'" : "";
            sb.AppendLine($"<tr{cls}><td>{WebUtility.HtmlEncode(line.Label)}</td><td>{WebUtility.HtmlEncode(line.Value)}</td></tr>");
        }
        sb.AppendLine($"</table><hr><p style='font-size:11px;color:#666'>Printed: {DateTime.Now:yyyy-MM-dd HH:mm:ss}</p></body></html>");
        return sb.ToString();
    }

    private static string CenterText(string text, int width)
    {
        if (text.Length >= width) return text[..width];
        var leftPad = (width - text.Length) / 2;
        return new string(' ', leftPad) + text;
    }
}

/// <summary>
/// Mandatory morning Shift Opening dialog shown before entering the POS dashboard.
/// </summary>
public sealed class ShiftOpenDialog : Form
{
    public ShiftOpenDialog(AppServices services, User user)
    {
        Text = "Open Shift — Start of Day";
        XonitTheme.ApplyAppIcon(this);
        ClientSize = new Size(420, 520);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var header = XonitTheme.CreateCard(new Padding(14));
        header.Location = new Point(18, 16);
        header.Size = new Size(384, 72);
        header.BackColor = XonitTheme.PrimarySoft;
        header.Controls.Add(new Label
        {
            Text = "Open Morning Shift",
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            ForeColor = XonitTheme.DarkNavy,
            Location = new Point(14, 10),
            AutoSize = true
        });
        header.Controls.Add(new Label
        {
            Text = $"{user.DisplayName}  ·  {services.ActiveTerminalId}  ·  {DateTime.Today:yyyy-MM-dd}",
            Font = XonitTheme.SmallBoldFont,
            ForeColor = XonitTheme.TextSecondary,
            Location = new Point(14, 38),
            AutoSize = true
        });

        var floatLbl = XonitTheme.CreateFieldLabel("OPENING CASH FLOAT (Rs.)", 20, 98);
        var display = new TextBox
        {
            Text = "0.00",
            Location = new Point(18, 118),
            Size = new Size(384, 48),
            Font = new Font("Segoe UI", 22f, FontStyle.Bold),
            TextAlign = HorizontalAlignment.Right,
            BackColor = XonitTheme.Surface,
            ForeColor = XonitTheme.Primary
        };

        var pad = new TouchNumericPad(allowDecimal: true)
        {
            Location = new Point(14, 174),
            Size = new Size(392, 260)
        };
        var replaceOnNext = true;
        pad.DigitPressed += d =>
        {
            if (replaceOnNext) { display.Clear(); replaceOnNext = false; }
            if (d == "." && display.Text.Contains('.')) return;
            display.Text += d;
        };
        pad.BackspacePressed += () =>
        {
            replaceOnNext = false;
            if (display.TextLength > 0) display.Text = display.Text[..^1];
        };
        pad.ClearPressed += () => { replaceOnNext = false; display.Clear(); };

        var openBtn = TouchButton.Success("OPEN SHIFT & ENTER POS", 56);
        openBtn.Location = new Point(18, 446);
        openBtn.Size = new Size(256, 56);
        openBtn.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        openBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(display.Text.Trim(), out var floatAmount);
                var minor = Money.ToMinorUnits(Math.Max(0m, floatAmount));
                await services.CashSessionService.OpenShiftAsync(services.ActiveTerminalId, user.UserId, minor);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Open Shift Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        var cancelBtn = TouchButton.Secondary("Back to Login", 56);
        cancelBtn.Location = new Point(284, 446);
        cancelBtn.Size = new Size(118, 56);
        cancelBtn.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[] { header, floatLbl, display, pad, openBtn, cancelBtn });
        CancelButton = cancelBtn;
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                openBtn.PerformClick();
                return;
            }
            if (TouchNumericPad.TryMapKeyboardKey(e, out var digit, out var isBack, out var isClear))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (isClear) { replaceOnNext = false; display.Clear(); }
                else if (isBack) { replaceOnNext = false; if (display.TextLength > 0) display.Text = display.Text[..^1]; }
                else if (digit is not null)
                {
                    if (replaceOnNext) { display.Clear(); replaceOnNext = false; }
                    if (digit == "." && display.Text.Contains('.')) return;
                    display.Text += digit;
                }
                display.SelectionStart = display.TextLength;
            }
        };
    }
}

/// <summary>
/// Day-End Close Shift dialog with blind/expected count, Cash In/Out, Z-Report saving,
/// and automatic Day Sale Summary preview + printing.
/// </summary>
public sealed class ShiftCloseDialog : Form
{
    public bool ShiftClosed { get; private set; }

    public ShiftCloseDialog(AppServices services, User user, CashSession session, bool isBlindCount, long initialExpectedMinor)
    {
        Text = $"Close Shift #{session.CashSessionId} — Day End";
        XonitTheme.ApplyAppIcon(this);
        ClientSize = new Size(468, 372);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var expected = initialExpectedMinor;

        var infoLbl = new Label
        {
            Text = $"Shift #{session.CashSessionId}  ·  Opened {session.OpenedAtUtc.ToLocalTime():HH:mm}  ·  Float: {Money.Format(session.OpeningCashMinor)}",
            Location = new Point(22, 16),
            Size = new Size(424, 22),
            Font = XonitTheme.SmallBoldFont,
            ForeColor = XonitTheme.TextSecondary
        };

        var expLabel = new Label
        {
            Text = isBlindCount ? "Blind Count Mode: Count drawer cash" : $"Expected Cash: {Money.Format(expected)}",
            Location = new Point(22, 44),
            AutoSize = true,
            Font = new Font("Segoe UI", isBlindCount ? 11.5f : 14f, FontStyle.Bold),
            ForeColor = isBlindCount ? XonitTheme.TextSecondary : XonitTheme.Primary
        };

        var actualBox = new TouchTextBox("Counted actual cash", showKeyboardButton: true, isNumericKeyboard: true)
        {
            Location = new Point(22, 108),
            Width = 424,
            Text = isBlindCount ? string.Empty : Money.FromMinorUnits(expected).ToString("0.00")
        };

        var notesBox = new TouchTextBox("Optional day-end close notes", showKeyboardButton: true)
        {
            Location = new Point(22, 192),
            Width = 424
        };

        var canCashSession = services.PermissionService
            .HasPermissionAsync(user.UserId, PermissionKeys.FinanceCashSession)
            .GetAwaiter()
            .GetResult();

        var cashInBtn = TouchButton.Secondary("Cash In / Out", TouchMetrics.DialogButtonHeight);
        cashInBtn.Location = new Point(22, 276);
        cashInBtn.Size = new Size(166, TouchMetrics.DialogButtonHeight);
        cashInBtn.Enabled = canCashSession;
        cashInBtn.Visible = canCashSession;
        cashInBtn.Click += async (_, _) =>
        {
            if (!await services.PermissionService.HasPermissionAsync(user.UserId, PermissionKeys.FinanceCashSession))
            {
                MessageBox.Show("Permission denied: 'finance.cash_session' is required.", "Access Denied", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            using var adj = new TouchNumericDialog("Cash In / Out Amount (Rs.)", "0.00", allowDecimal: true);
            if (adj.ShowDialog(this) != DialogResult.OK) return;
            decimal.TryParse(adj.ValueText, out var amt);
            if (amt <= 0) return;
            var result = MessageBox.Show(
                $"Record {Money.Format(Money.ToMinorUnits(amt))} as CASH IN or CASH OUT?\n\nYes = Cash In\nNo = Cash Out\nCancel = Abort",
                "Cash Movement",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question);
            if (result != DialogResult.Yes && result != DialogResult.No) return;
            var isIn = result == DialogResult.Yes;
            await services.CashSessionService.RecordCashInOutAsync(session.CashSessionId, isIn, Money.ToMinorUnits(amt), isIn ? "Shift cash in" : "Shift cash out", user.UserId);
            expected = await services.CashSessionService.GetExpectedCashAsync(session.CashSessionId);
            if (!isBlindCount)
            {
                expLabel.Text = $"Expected Cash: {Money.Format(expected)}";
                actualBox.Text = Money.FromMinorUnits(expected).ToString("0.00");
            }
        };

        var closeBtn = TouchButton.Danger("Close Shift & Summary", TouchMetrics.DialogButtonHeight);
        closeBtn.Location = new Point(200, 276);
        closeBtn.Size = new Size(246, TouchMetrics.DialogButtonHeight);
        closeBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(actualBox.Text, out var counted);
                var countedMinor = Money.ToMinorUnits(Math.Max(0m, counted));
                var closed = await services.CashSessionService.CloseShiftAsync(session.CashSessionId, countedMinor, notesBox.Text.Trim());
                var businessDateLocal = session.OpenedAtUtc.ToLocalTime().ToString("yyyy-MM-dd");
                var zSummary = await services.ZReports.CloseAndSaveZReportAsync(
                    businessDateLocal,
                    services.ActiveTerminalId,
                    closed.CashSessionId,
                    user.UserId,
                    countedMinor,
                    closed.ExpectedCashMinor);

                var report = await ShiftWorkflow.BuildDaySummaryAsync(
                    services,
                    user,
                    businessDateLocal,
                    zSummary.ZReportNumber,
                    closed,
                    closed.ExpectedCashMinor,
                    countedMinor,
                    closed.VarianceMinor ?? 0);

                ShiftClosed = true;
                Hide();
                using var summaryDlg = new DaySummaryDialog(report, services);
                summaryDlg.ShowDialog(Owner ?? this);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Close Shift Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        Controls.AddRange(new Control[]
        {
            infoLbl,
            expLabel,
            XonitTheme.CreateFieldLabel("COUNTED ACTUAL CASH (Rs.)", 22, 86), actualBox,
            XonitTheme.CreateFieldLabel("NOTES", 22, 170), notesBox,
            cashInBtn, closeBtn
        });
    }
}

/// <summary>
/// Graphical preview & print dialog for the Day Sale Summary / Z-Report.
/// </summary>
public sealed class DaySummaryDialog : Form
{
    public DaySummaryDialog(DaySummaryReport report, AppServices services)
    {
        Text = $"Day Sale Summary — {report.ReportNumber}";
        XonitTheme.ApplyAppIcon(this);
        ClientSize = new Size(496, 650);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var scrollHost = new Panel
        {
            Location = new Point(16, 14),
            Size = new Size(464, 548),
            AutoScroll = true,
            BackColor = Color.FromArgb(228, 228, 231),
            Padding = new Padding(24, 14, 24, 14)
        };

        var bmp = ShiftWorkflow.RenderDaySummaryBitmap(report, report.PaperWidth == PaperWidth.Mm58 ? 300 : 388);
        var pic = new PictureBox
        {
            Image = bmp,
            Size = bmp.Size,
            Location = new Point(Math.Max(12, (scrollHost.ClientSize.Width - bmp.Width - 20) / 2), 14),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.White
        };
        scrollHost.Controls.Add(pic);

        var printBtn = TouchButton.Primary("PRINT DAY SUMMARY", TouchMetrics.DialogButtonHeight);
        printBtn.Location = new Point(16, 578);
        printBtn.Size = new Size(194, TouchMetrics.DialogButtonHeight);
        printBtn.Click += async (_, _) =>
        {
            try
            {
                await ShiftWorkflow.PrintDaySummaryAsync(services, report);
                MessageBox.Show("Day sale summary sent to printer.", "Printed", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Print failed: {ex.Message}", "Print Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        var htmlBtn = TouchButton.Secondary("SAVE HTML / PDF", TouchMetrics.DialogButtonHeight);
        htmlBtn.Location = new Point(220, 578);
        htmlBtn.Size = new Size(154, TouchMetrics.DialogButtonHeight);
        htmlBtn.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog
            {
                Filter = "HTML Day Summary (*.html)|*.html",
                FileName = $"DaySummary_{report.ReportNumber.Replace("/", "-")}.html"
            };
            if (sfd.ShowDialog(this) != DialogResult.OK) return;
            File.WriteAllText(sfd.FileName, ShiftWorkflow.BuildDaySummaryHtml(report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            MessageBox.Show($"Day sale summary saved to:\n{sfd.FileName}", "Exported", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        var closeBtn = TouchButton.Secondary("CLOSE", TouchMetrics.DialogButtonHeight);
        closeBtn.Location = new Point(384, 578);
        closeBtn.Size = new Size(96, TouchMetrics.DialogButtonHeight);
        closeBtn.DialogResult = DialogResult.OK;

        Controls.AddRange(new Control[] { scrollHost, printBtn, htmlBtn, closeBtn });
        Disposed += (_, _) => bmp.Dispose();
        CancelButton = closeBtn;
    }
}

using System.Drawing;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

/// <summary>
/// V2 Module 07 & 10 — Financial Management:
/// Overview & Profit/Loss, Expenses, Cashbook Ledger, and Shift Reconciliation.
/// </summary>
public sealed class FinanceView : UserControl
{
    private readonly AppServices _services;
    private readonly User _currentUser;
    private readonly DateRangePresetBar _rangeBar;

    private readonly Label _cashBalLbl = new();
    private readonly Label _bankBalLbl = new();
    private readonly Label _recvLbl = new();
    private readonly Label _payLbl = new();
    private readonly Label _gpLbl = new();
    private readonly Label _expLbl = new();
    private readonly Label _netProfitLbl = new();

    private readonly DataGridView _plGrid;
    private readonly DataGridView _expenseGrid;
    private readonly DataGridView _cashbookGrid;
    private readonly DataGridView _shiftGrid;
    private IReadOnlyList<CashSession> _sessions = Array.Empty<CashSession>();

    public FinanceView(AppServices services, User currentUser)
    {
        _services = services;
        _currentUser = currentUser;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        _rangeBar = new DateRangePresetBar(initialPresetIndex: 3); // Default: This Month
        _rangeBar.RangeChanged += async (f, t) => await LoadAllAsync(f, t);

        var kpiStrip = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 94,
            BackColor = XonitTheme.Background,
            Padding = new Padding(0, 8, 0, 0),
            WrapContents = true
        };
        kpiStrip.Controls.Add(XonitTheme.CreateKpiCard("Cash Balance", _cashBalLbl, XonitTheme.SuccessText, XonitTheme.SuccessSoft, 148, 76));
        kpiStrip.Controls.Add(XonitTheme.CreateKpiCard("Bank / Card", _bankBalLbl, XonitTheme.Primary, XonitTheme.PrimarySoft, 148, 76));
        kpiStrip.Controls.Add(XonitTheme.CreateKpiCard("Receivables", _recvLbl, XonitTheme.Warning, XonitTheme.WarningSoft, 140, 76));
        kpiStrip.Controls.Add(XonitTheme.CreateKpiCard("Payables", _payLbl, XonitTheme.Danger, XonitTheme.DangerSoft, 140, 76));
        kpiStrip.Controls.Add(XonitTheme.CreateKpiCard("Gross Profit", _gpLbl, XonitTheme.SuccessText, XonitTheme.SuccessSoft, 148, 76));
        kpiStrip.Controls.Add(XonitTheme.CreateKpiCard("Expenses", _expLbl, XonitTheme.Danger, XonitTheme.DangerSoft, 138, 76));
        kpiStrip.Controls.Add(XonitTheme.CreateKpiCard("Net Profit", _netProfitLbl, XonitTheme.DarkNavy, XonitTheme.SurfaceMuted, 148, 76));

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = XonitTheme.BodyFont };

        // Tab 1: Profit & Loss
        var plTab = new TabPage("Profit & Loss") { BackColor = XonitTheme.Surface, Padding = new Padding(6) };
        _plGrid = XonitTheme.CreateStyledGrid();
        _plGrid.Columns.Add("Line", "LINE ITEM");
        _plGrid.Columns.Add("Amount", "AMOUNT");
        plTab.Controls.Add(_plGrid);

        // Tab 2: Expenses
        var expTab = new TabPage("Expenses") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var expBar = XonitTheme.CreateCard(new Padding(10));
        expBar.Dock = DockStyle.Top;
        expBar.Height = 52;
        var addExpBtn = XonitTheme.CreatePrimaryButton("+ Record Expense", 30);
        addExpBtn.Location = new Point(10, 10);
        addExpBtn.Width = 148;
        addExpBtn.Click += async (_, _) => await OpenRecordExpenseDialogAsync();
        expBar.Controls.Add(addExpBtn);
        var expCard = XonitTheme.CreateCard(new Padding(1));
        expCard.Dock = DockStyle.Fill;
        _expenseGrid = XonitTheme.CreateStyledGrid();
        _expenseGrid.Columns.Add("Date", "DATE");
        _expenseGrid.Columns.Add("Category", "CATEGORY");
        _expenseGrid.Columns.Add("Description", "DESCRIPTION");
        _expenseGrid.Columns.Add("Method", "PAYMENT");
        _expenseGrid.Columns.Add("Ref", "REF #");
        _expenseGrid.Columns.Add("Recurring", "RECURRING");
        _expenseGrid.Columns.Add("Amount", "AMOUNT");
        expCard.Controls.Add(_expenseGrid);
        expTab.Controls.Add(expCard);
        expTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        expTab.Controls.Add(expBar);

        // Tab 3: Cashbook
        var cbTab = new TabPage("Cashbook") { BackColor = XonitTheme.Surface, Padding = new Padding(6) };
        _cashbookGrid = XonitTheme.CreateStyledGrid();
        _cashbookGrid.Columns.Add("Date", "DATE (LOCAL)");
        _cashbookGrid.Columns.Add("Account", "ACCOUNT");
        _cashbookGrid.Columns.Add("Type", "MOVEMENT");
        _cashbookGrid.Columns.Add("Ref", "REFERENCE");
        _cashbookGrid.Columns.Add("Reason", "DETAILS");
        _cashbookGrid.Columns.Add("Amount", "AMOUNT");
        cbTab.Controls.Add(_cashbookGrid);

        // Tab 4: Shift Reconciliation
        var shTab = new TabPage("Shift Reconciliation") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var shBar = XonitTheme.CreateCard(new Padding(10));
        shBar.Dock = DockStyle.Top;
        shBar.Height = 52;
        var reviewBtn = XonitTheme.CreatePrimaryButton("Mark Selected Shift Reviewed", 30);
        reviewBtn.Location = new Point(10, 10);
        reviewBtn.Width = 216;
        reviewBtn.Click += async (_, _) => await ReviewSelectedShiftAsync();
        shBar.Controls.Add(reviewBtn);
        var shCard = XonitTheme.CreateCard(new Padding(1));
        shCard.Dock = DockStyle.Fill;
        _shiftGrid = XonitTheme.CreateStyledGrid();
        _shiftGrid.Columns.Add("Shift", "SHIFT #");
        _shiftGrid.Columns.Add("Cashier", "CASHIER");
        _shiftGrid.Columns.Add("Opened", "OPENED");
        _shiftGrid.Columns.Add("Opening", "OPENING FLOAT");
        _shiftGrid.Columns.Add("Expected", "EXPECTED CASH");
        _shiftGrid.Columns.Add("Actual", "ACTUAL COUNT");
        _shiftGrid.Columns.Add("Variance", "VARIANCE");
        _shiftGrid.Columns.Add("Status", "STATUS");
        shCard.Controls.Add(_shiftGrid);
        shTab.Controls.Add(shCard);
        shTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        shTab.Controls.Add(shBar);

        tabs.TabPages.AddRange(new[] { plTab, expTab, cbTab, shTab });

        Controls.Add(tabs);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        Controls.Add(kpiStrip);
        Controls.Add(_rangeBar);

        Load += async (_, _) => await LoadAllAsync(_rangeBar.FromDate, _rangeBar.ToDate);
    }

    private async Task LoadAllAsync(DateTime fromDate, DateTime toDate)
    {
        var fromStr = fromDate.Date.ToString("yyyy-MM-dd");
        var toStr = toDate.Date.ToString("yyyy-MM-dd");
        var fromUtc = fromDate.Date.ToUniversalTime();
        var toUtc = toDate.Date.AddDays(1).AddTicks(-1).ToUniversalTime();

        var overview = await _services.FinanceService.GetFinanceOverviewAsync();
        var pl = await _services.FinanceService.GetProfitAndLossAsync(fromStr, toStr);
        var expenses = await _services.FinanceService.GetExpensesAsync(fromStr, toStr);
        var cashbook = await _services.FinanceService.GetCashbookAsync(fromUtc, toUtc);
        _sessions = await _services.FinanceService.GetCashSessionsAsync();

        _cashBalLbl.Text = Money.Format(overview.CashBalanceMinor);
        _bankBalLbl.Text = Money.Format(overview.BankBalanceMinor);
        _recvLbl.Text = Money.Format(overview.TotalReceivablesMinor);
        _payLbl.Text = Money.Format(overview.TotalPayablesMinor);
        _gpLbl.Text = Money.Format(pl.GrossProfitMinor);
        _expLbl.Text = Money.Format(pl.OperatingExpensesMinor);
        _netProfitLbl.Text = Money.Format(pl.NetOperatingProfitMinor);
        _netProfitLbl.ForeColor = pl.NetOperatingProfitMinor >= 0 ? XonitTheme.SuccessText : XonitTheme.Danger;

        _plGrid.SuspendLayout();
        _plGrid.Rows.Clear();
        _plGrid.Rows.Add("Gross Sales (Subtotal)", Money.Format(pl.GrossSalesMinor));
        _plGrid.Rows.Add("Less: Discounts", $"-{Money.Format(pl.DiscountsMinor)}");
        _plGrid.Rows.Add("Less: Customer Returns", $"-{Money.Format(pl.ReturnsMinor)}");
        _plGrid.Rows.Add("Net Sales", Money.Format(pl.NetSalesMinor));
        _plGrid.Rows.Add("Less: Cost of Goods Sold (Actual FEFO COGS)", $"-{Money.Format(pl.CogsMinor)}");
        _plGrid.Rows.Add("Gross Profit", Money.Format(pl.GrossProfitMinor));
        _plGrid.Rows.Add("Less: Operating Expenses", $"-{Money.Format(pl.OperatingExpensesMinor)}");
        _plGrid.Rows.Add("NET OPERATING PROFIT", Money.Format(pl.NetOperatingProfitMinor));
        _plGrid.ResumeLayout();

        _expenseGrid.SuspendLayout();
        _expenseGrid.Rows.Clear();
        foreach (var e in expenses)
        {
            _expenseGrid.Rows.Add(
                e.ExpenseDateLocal,
                e.Category,
                e.Description ?? "-",
                e.PaymentMethod.ToString(),
                e.ReferenceNumber ?? "-",
                e.IsRecurring ? "Yes" : "No",
                Money.Format(e.AmountMinor));
        }
        _expenseGrid.ResumeLayout();

        _cashbookGrid.SuspendLayout();
        _cashbookGrid.Rows.Clear();
        foreach (var cb in cashbook)
        {
            _cashbookGrid.Rows.Add(
                cb.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                cb.AccountName,
                cb.MovementType.ToString(),
                cb.ReferenceId ?? "-",
                cb.Reason ?? "-",
                Money.Format(cb.AmountMinor));
        }
        _cashbookGrid.ResumeLayout();

        _shiftGrid.SuspendLayout();
        _shiftGrid.Rows.Clear();
        foreach (var s in _sessions)
        {
            _shiftGrid.Rows.Add(
                $"#{s.CashSessionId}",
                s.CashierName ?? s.CashierUserId.ToString(),
                s.OpenedAtUtc.ToLocalTime().ToString("MM-dd HH:mm"),
                Money.Format(s.OpeningCashMinor),
                Money.Format(s.ExpectedCashMinor),
                s.ActualCashMinor.HasValue ? Money.Format(s.ActualCashMinor.Value) : "-",
                s.VarianceMinor.HasValue ? Money.Format(s.VarianceMinor.Value) : "-",
                s.Status.ToString());
        }
        _shiftGrid.ResumeLayout();
    }

    private async Task OpenRecordExpenseDialogAsync()
    {
        var cats = await _services.FinanceService.GetExpenseCategoriesAsync();
        using var dlg = XonitTheme.CreateModalDialog("Record Business Expense", 440, 360);
        var catCombo = new ComboBox { Location = new Point(155, 22), Width = 250, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = cats.ToList(), DisplayMember = "Name", ValueMember = "ExpenseCategoryId" };
        var descBox = new TextBox { Location = new Point(155, 58), Width = 250, PlaceholderText = "e.g. Monthly electricity bill" };
        var amtBox = new TextBox { Location = new Point(155, 94), Width = 250, Text = "0.00" };
        var methodCombo = new ComboBox { Location = new Point(155, 130), Width = 250, DropDownStyle = ComboBoxStyle.DropDownList };
        methodCombo.Items.AddRange(new object[] { "Cash", "Bank Transfer", "Card" });
        methodCombo.SelectedIndex = 0;
        var refBox = new TextBox { Location = new Point(155, 166), Width = 250, PlaceholderText = "Receipt / bill reference" };
        var datePicker = new DateTimePicker { Location = new Point(155, 202), Width = 250, Format = DateTimePickerFormat.Short, Value = DateTime.Today };
        var recurringChk = new CheckBox { Text = "Recurring expense", Location = new Point(155, 234), AutoSize = true };

        var saveBtn = XonitTheme.CreatePrimaryButton("Save Expense", 38);
        saveBtn.Location = new Point(155, 266);
        saveBtn.Width = 250;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                if (!decimal.TryParse(amtBox.Text, out var amt) || amt <= 0)
                    throw new InvalidOperationException("Enter a valid positive expense amount.");
                var cat = cats.FirstOrDefault(c => c.ExpenseCategoryId == (long)catCombo.SelectedValue!);
                var method = methodCombo.SelectedIndex switch { 1 => PaymentMethod.BankTransfer, 2 => PaymentMethod.Card, _ => PaymentMethod.Cash };
                long? cashSessionId = null;
                if (method == PaymentMethod.Cash && datePicker.Value.Date == DateTime.Today)
                {
                    var openSession = await _services.CashSessionService.GetOpenSessionAsync(_services.ActiveTerminalId);
                    cashSessionId = openSession?.CashSessionId;
                }

                await _services.FinanceService.RecordExpenseAsync(new Expense
                {
                    CategoryId = cat?.ExpenseCategoryId,
                    Category = cat?.Name ?? "Miscellaneous",
                    Description = descBox.Text.Trim(),
                    AmountMinor = Money.ToMinorUnits(amt),
                    ExpenseDateLocal = datePicker.Value.Date.ToString("yyyy-MM-dd"),
                    PaymentMethod = method,
                    ReferenceNumber = refBox.Text.Trim(),
                    IsRecurring = recurringChk.Checked,
                    CreatedByUserId = _currentUser.UserId
                }, cashSessionId);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Expense Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Category", 24, 26), catCombo,
            XonitTheme.CreateFieldLabel("Description", 24, 62), descBox,
            XonitTheme.CreateFieldLabel("Amount (Rs.)", 24, 98), amtBox,
            XonitTheme.CreateFieldLabel("Payment Method", 24, 134), methodCombo,
            XonitTheme.CreateFieldLabel("Reference #", 24, 170), refBox,
            XonitTheme.CreateFieldLabel("Expense Date", 24, 206), datePicker,
            recurringChk,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAllAsync(_rangeBar.FromDate, _rangeBar.ToDate);
    }

    private async Task ReviewSelectedShiftAsync()
    {
        if (_shiftGrid.SelectedRows.Count == 0) return;
        var idx = _shiftGrid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _sessions.Count) return;
        var session = _sessions[idx];
        try
        {
            await _services.FinanceService.ReviewCashSessionAsync(session.CashSessionId, _currentUser.UserId, "Reviewed by manager");
            await LoadAllAsync(_rangeBar.FromDate, _rangeBar.ToDate);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Review Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
}

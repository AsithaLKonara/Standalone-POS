using System.Drawing;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

/// <summary>
/// V2 Module 06 — Customers, Credit Accounts & Ledger Statements.
/// </summary>
public sealed class CustomersView : UserControl
{
    private readonly AppServices _services;
    private readonly User _currentUser;
    private readonly TextBox _searchBox;
    private readonly DataGridView _grid;
    private IReadOnlyList<Customer> _customers = Array.Empty<Customer>();

    public CustomersView(AppServices services, User currentUser)
    {
        _services = services;
        _currentUser = currentUser;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var toolbar = XonitTheme.CreateCard(new Padding(10, 8, 10, 8));
        toolbar.Dock = DockStyle.Top;
        toolbar.AutoSize = true;
        toolbar.AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            BackColor = XonitTheme.Surface,
            Margin = Padding.Empty
        };

        _searchBox = new TextBox { Width = 256, Margin = new Padding(0, 9, 6, 4), PlaceholderText = "Search by name, code, phone, or TIN..." };
        _searchBox.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await LoadAsync(); } };

        var kbBtn = XonitTheme.CreateSecondaryButton("⌨", 34);
        kbBtn.Width = 40;
        kbBtn.Margin = new Padding(0, 4, 8, 4);
        kbBtn.Click += (_, _) =>
        {
            using var kb = new TouchKeyboardDialog("Search Customer", _searchBox.Text);
            if (kb.ShowDialog(this) == DialogResult.OK)
            {
                _searchBox.Text = kb.ValueText;
                _ = LoadAsync();
            }
        };

        var searchBtn = XonitTheme.CreateSecondaryButton("Search", 42);
        searchBtn.Width = 90;
        searchBtn.Margin = new Padding(0, 0, 8, 4);
        searchBtn.Click += async (_, _) => await LoadAsync();

        var addBtn = XonitTheme.CreatePrimaryButton("+ New Customer", 42);
        addBtn.Width = 142;
        addBtn.Margin = new Padding(0, 0, 8, 4);
        addBtn.Click += async (_, _) => await OpenNewCustomerDialogAsync();

        var collectBtn = XonitTheme.CreateSecondaryButton("Collect Credit Payment", 42);
        collectBtn.Width = 178;
        collectBtn.Margin = new Padding(0, 0, 8, 4);
        collectBtn.Click += async (_, _) => await OpenCollectPaymentDialogAsync();

        var ledgerBtn = XonitTheme.CreateSecondaryButton("View Statement", 42);
        ledgerBtn.Width = 136;
        ledgerBtn.Margin = new Padding(0, 0, 0, 4);
        ledgerBtn.Click += async (_, _) => await OpenLedgerDialogAsync();

        flow.Controls.AddRange(new Control[] { _searchBox, kbBtn, searchBtn, addBtn, collectBtn, ledgerBtn });
        toolbar.Controls.Add(flow);

        var card = XonitTheme.CreateCard(new Padding(1));
        card.Dock = DockStyle.Fill;
        _grid = XonitTheme.CreateStyledGrid();
        _grid.Columns.Add("Code", "CODE");
        _grid.Columns.Add("Name", "CUSTOMER NAME");
        _grid.Columns.Add("Phone", "PHONE");
        _grid.Columns.Add("TIN", "TIN (VAT)");
        _grid.Columns.Add("Group", "GROUP");
        _grid.Columns.Add("Limit", "CREDIT LIMIT");
        _grid.Columns.Add("Owed", "OUTSTANDING");
        _grid.Columns.Add("StoreCredit", "STORE CREDIT");
        card.Controls.Add(_grid);

        Controls.Add(card);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        Controls.Add(toolbar);

        Load += async (_, _) => await LoadAsync();
    }

    private Customer? GetSelected()
    {
        if (_grid.SelectedRows.Count == 0) return null;
        var idx = _grid.SelectedRows[0].Index;
        return idx >= 0 && idx < _customers.Count ? _customers[idx] : null;
    }

    private async Task LoadAsync()
    {
        _customers = await _services.CustomerService.SearchAsync(_searchBox.Text.Trim());
        _grid.SuspendLayout();
        _grid.Rows.Clear();
        foreach (var c in _customers)
        {
            _grid.Rows.Add(
                c.CustomerCode,
                c.FullName,
                c.Phone ?? "-",
                c.TinNumber ?? "-",
                c.GroupName ?? "-",
                Money.Format(c.CreditLimitMinor),
                Money.Format(c.OutstandingBalanceMinor),
                Money.Format(c.StoreCreditBalanceMinor));
        }
        _grid.ResumeLayout();
    }

    private async Task OpenNewCustomerDialogAsync()
    {
        var groups = await _services.CustomerService.GetGroupsAsync();
        using var dlg = XonitTheme.CreateModalDialog("New Customer", 440, 410);
        var nameBox = new TextBox { Location = new Point(155, 22), Width = 250 };
        var phoneBox = new TextBox { Location = new Point(155, 58), Width = 250 };
        var emailBox = new TextBox { Location = new Point(155, 94), Width = 250 };
        var addrBox = new TextBox { Location = new Point(155, 130), Width = 250 };
        var groupCombo = new ComboBox { Location = new Point(155, 166), Width = 250, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = groups.ToList(), DisplayMember = "Name", ValueMember = "CustomerGroupId" };
        var tinBox = new TextBox { Location = new Point(155, 202), Width = 250, PlaceholderText = "Optional 9-digit VAT TIN" };
        var limitBox = new TextBox { Location = new Point(155, 238), Width = 250, Text = "0.00" };

        var saveBtn = XonitTheme.CreatePrimaryButton("Create Customer", 42);
        saveBtn.Location = new Point(155, 294);
        saveBtn.Width = 250;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                var tin = tinBox.Text.Trim();
                if (!string.IsNullOrEmpty(tin) && !RetailPOS.Application.Services.TaxCalculator.IsValidSriLankaTin(tin))
                {
                    MessageBox.Show("Customer TIN must be exactly 9 numeric digits (or leave blank).", "Invalid TIN", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                decimal.TryParse(limitBox.Text, out var limit);
                await _services.CustomerService.CreateCustomerAsync(new Customer
                {
                    FullName = nameBox.Text,
                    Phone = phoneBox.Text,
                    Email = emailBox.Text,
                    Address = addrBox.Text,
                    CustomerGroupId = groupCombo.SelectedValue is long gid ? gid : null,
                    TinNumber = string.IsNullOrEmpty(tin) ? null : tin,
                    IsVatRegistered = !string.IsNullOrEmpty(tin),
                    CreditLimitMinor = Money.ToMinorUnits(Math.Max(0m, limit))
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
            XonitTheme.CreateFieldLabel("Full Name", 24, 26), nameBox,
            XonitTheme.CreateFieldLabel("Phone", 24, 62), phoneBox,
            XonitTheme.CreateFieldLabel("Email", 24, 98), emailBox,
            XonitTheme.CreateFieldLabel("Address", 24, 134), addrBox,
            XonitTheme.CreateFieldLabel("Group", 24, 170), groupCombo,
            XonitTheme.CreateFieldLabel("TIN (VAT)", 24, 206), tinBox,
            XonitTheme.CreateFieldLabel("Credit Limit (Rs.)", 24, 242), limitBox,
            saveBtn
        });
        dlg.AcceptButton = saveBtn;
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAsync();
    }

    private async Task OpenCollectPaymentDialogAsync()
    {
        var c = GetSelected();
        if (c is null) { MessageBox.Show("Select a customer first.", "Collect Payment", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        if (c.OutstandingBalanceMinor <= 0) { MessageBox.Show("This customer has no outstanding credit balance.", "Collect Payment", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }

        using var dlg = XonitTheme.CreateModalDialog($"Collect Payment — {c.FullName}", 400, 270);
        var amtBox = new TextBox { Location = new Point(20, 44), Width = 356, Text = Money.FromMinorUnits(c.OutstandingBalanceMinor).ToString("0.00") };
        var methodCombo = new ComboBox { Location = new Point(20, 98), Width = 172, DropDownStyle = ComboBoxStyle.DropDownList };
        methodCombo.Items.AddRange(new object[] { "Cash", "Card", "Bank Transfer" });
        methodCombo.SelectedIndex = 0;
        var refBox = new TextBox { Location = new Point(204, 98), Width = 172, PlaceholderText = "Optional ref" };
        var noteBox = new TextBox { Location = new Point(20, 150), Width = 356, Text = "Credit balance payment" };
        var saveBtn = XonitTheme.CreatePrimaryButton("Record Payment", 38);
        saveBtn.Location = new Point(20, 200);
        saveBtn.Width = 356;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(amtBox.Text, out var amt);
                var method = methodCombo.SelectedIndex switch { 1 => PaymentMethod.Card, 2 => PaymentMethod.BankTransfer, _ => PaymentMethod.Cash };
                var openSession = await _services.CashSessionService.GetOpenSessionAsync(_services.ActiveTerminalId);
                await _services.CustomerService.CollectCreditPaymentAsync(
                    c.CustomerId, Money.ToMinorUnits(amt), method, refBox.Text.Trim(), noteBox.Text.Trim(), _currentUser.UserId, openSession?.CashSessionId);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Payment Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel($"PAYMENT AMOUNT (OWED: {Money.Format(c.OutstandingBalanceMinor)})", 20, 24), amtBox,
            XonitTheme.CreateFieldLabel("METHOD", 20, 78), methodCombo,
            XonitTheme.CreateFieldLabel("REFERENCE", 204, 78), refBox,
            XonitTheme.CreateFieldLabel("NOTES", 20, 130), noteBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAsync();
    }

    private async Task OpenLedgerDialogAsync()
    {
        var c = GetSelected();
        if (c is null) return;
        var entries = await _services.CustomerService.GetLedgerAsync(c.CustomerId, 100);

        using var dlg = XonitTheme.CreateModalDialog($"Customer Statement — {c.FullName}", 680, 440);
        var grid = XonitTheme.CreateStyledGrid();
        grid.Columns.Add("Date", "DATE (UTC)");
        grid.Columns.Add("Type", "ENTRY");
        grid.Columns.Add("Ref", "REFERENCE");
        grid.Columns.Add("Amount", "AMOUNT");
        grid.Columns.Add("Balance", "BALANCE AFTER");
        grid.Columns.Add("Notes", "NOTES");
        foreach (var e in entries)
        {
            grid.Rows.Add(
                e.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm"),
                e.EntryType.ToString(),
                e.ReferenceId ?? "-",
                Money.Format(e.AmountMinor),
                Money.Format(e.BalanceAfterMinor),
                e.Notes ?? "-");
        }
        var card = XonitTheme.CreateCard(new Padding(1));
        card.Dock = DockStyle.Fill;
        card.Controls.Add(grid);
        dlg.Controls.Add(card);
        dlg.ShowDialog(this);
    }
}

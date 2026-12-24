using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

/// <summary>
/// V4 Module B — Advanced Promotions, Coupons & Live Promotion Simulator.
/// </summary>
public sealed class PromotionsView : UserControl
{
    private readonly AppServices _services;
    private readonly User _currentUser;
    private readonly DataGridView _promoGrid;
    private readonly DataGridView _couponGrid;
    private readonly TextBox _simQtyBox;
    private readonly TextBox _simPriceBox;
    private readonly TextBox _simCouponBox;
    private readonly TextBox _simOutput;
    private IReadOnlyList<AdvancedPromotion> _promotions = Array.Empty<AdvancedPromotion>();

    public PromotionsView(AppServices services, User currentUser)
    {
        _services = services;
        _currentUser = currentUser;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = XonitTheme.BodyFont };

        // Tab 1: Promotions
        var promoTab = new TabPage("Promotions") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var promoBar = XonitTheme.CreateCard(new Padding(10));
        promoBar.Dock = DockStyle.Top;
        promoBar.Height = 52;
        var newBtn = XonitTheme.CreatePrimaryButton("+ New Promotion", 30);
        newBtn.Location = new Point(10, 10);
        newBtn.Width = 142;
        newBtn.Click += async (_, _) => await OpenNewPromotionDialogAsync();
        var toggleBtn = XonitTheme.CreateSecondaryButton("Activate / Deactivate", 30);
        toggleBtn.Location = new Point(160, 10);
        toggleBtn.Width = 156;
        toggleBtn.Click += async (_, _) => await ToggleSelectedPromotionAsync();
        promoBar.Controls.AddRange(new Control[] { newBtn, toggleBtn });

        var promoCard = XonitTheme.CreateCard(new Padding(1));
        promoCard.Dock = DockStyle.Fill;
        _promoGrid = XonitTheme.CreateStyledGrid();
        _promoGrid.Columns.Add("Name", "NAME");
        _promoGrid.Columns.Add("Type", "RULE / REWARD");
        _promoGrid.Columns.Add("Window", "TIME WINDOW");
        _promoGrid.Columns.Add("Priority", "PRIORITY");
        _promoGrid.Columns.Add("Stack", "STACKABLE");
        _promoGrid.Columns.Add("Used", "USED");
        _promoGrid.Columns.Add("Active", "STATUS");
        promoCard.Controls.Add(_promoGrid);
        promoTab.Controls.Add(promoCard);
        promoTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        promoTab.Controls.Add(promoBar);

        // Tab 2: Coupons
        var cpnTab = new TabPage("Coupons") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var cpnBar = XonitTheme.CreateCard(new Padding(10));
        cpnBar.Dock = DockStyle.Top;
        cpnBar.Height = 52;
        var newCpnBtn = XonitTheme.CreatePrimaryButton("+ New Coupon", 30);
        newCpnBtn.Location = new Point(10, 10);
        newCpnBtn.Width = 132;
        newCpnBtn.Click += async (_, _) => await OpenNewCouponDialogAsync();
        cpnBar.Controls.Add(newCpnBtn);

        var cpnCard = XonitTheme.CreateCard(new Padding(1));
        cpnCard.Dock = DockStyle.Fill;
        _couponGrid = XonitTheme.CreateStyledGrid();
        _couponGrid.Columns.Add("Code", "COUPON CODE");
        _couponGrid.Columns.Add("PromoId", "PROMOTION ID");
        _couponGrid.Columns.Add("Limit", "USAGE LIMIT");
        _couponGrid.Columns.Add("Used", "USED COUNT");
        _couponGrid.Columns.Add("Expiry", "EXPIRY DATE");
        _couponGrid.Columns.Add("Active", "STATUS");
        cpnCard.Controls.Add(_couponGrid);
        cpnTab.Controls.Add(cpnCard);
        cpnTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        cpnTab.Controls.Add(cpnBar);

        // Tab 3: Promotion Simulator
        var simTab = new TabPage("Promotion Simulator") { BackColor = XonitTheme.Background, Padding = new Padding(10) };
        var simCard = XonitTheme.CreateCard(new Padding(20));
        simCard.Dock = DockStyle.Fill;
        _simQtyBox = new TextBox { Location = new Point(20, 44), Width = 140, Text = "3" };
        _simPriceBox = new TextBox { Location = new Point(176, 44), Width = 160, Text = "500.00" };
        _simCouponBox = new TextBox { Location = new Point(352, 44), Width = 180, PlaceholderText = "Optional coupon code" };
        var simBtn = XonitTheme.CreatePrimaryButton("Run Simulation", 30);
        simBtn.Location = new Point(548, 41);
        simBtn.Width = 148;
        simBtn.Click += async (_, _) => await RunSimulationAsync();
        _simOutput = new TextBox
        {
            Location = new Point(20, 92),
            Size = new Size(800, 320),
            Multiline = true,
            ReadOnly = true,
            Font = XonitTheme.MonoFont,
            ScrollBars = ScrollBars.Vertical,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = XonitTheme.SurfaceMuted
        };
        simCard.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("SAMPLE QUANTITY", 20, 24), _simQtyBox,
            XonitTheme.CreateFieldLabel("UNIT PRICE (Rs.)", 176, 24), _simPriceBox,
            XonitTheme.CreateFieldLabel("COUPON CODE", 352, 24), _simCouponBox,
            simBtn, _simOutput
        });
        simTab.Controls.Add(simCard);

        tabs.TabPages.AddRange(new[] { promoTab, cpnTab, simTab });
        Controls.Add(tabs);

        Load += async (_, _) => await LoadAllAsync();
    }

    private async Task LoadAllAsync()
    {
        _promotions = await _services.Promotions.GetAllAsync();
        _promoGrid.SuspendLayout();
        _promoGrid.Rows.Clear();
        foreach (var p in _promotions)
        {
            var ruleSummary = p.Rewards.Count > 0
                ? p.Rewards[0].RewardType.ToString()
                : $"{p.PromotionType} ({p.DiscountValue:0.##})";
            var window = string.IsNullOrEmpty(p.StartTime) ? "All Day" : $"{p.StartTime} - {p.EndTime}";
            _promoGrid.Rows.Add(p.Name, ruleSummary, window, p.Priority, p.Stackable ? "Yes" : "No", p.UsedCount, p.IsActive ? "Active" : "Inactive");
        }
        _promoGrid.ResumeLayout();

        var coupons = await _services.Promotions.GetCouponsAsync();
        _couponGrid.SuspendLayout();
        _couponGrid.Rows.Clear();
        foreach (var c in coupons)
            _couponGrid.Rows.Add(c.CouponCode, c.PromotionId, c.UsageLimit?.ToString() ?? "Unlimited", c.UsedCount, c.ExpiryDate ?? "None", c.IsActive ? "Active" : "Inactive");
        _couponGrid.ResumeLayout();
    }

    private async Task ToggleSelectedPromotionAsync()
    {
        if (_promoGrid.SelectedRows.Count == 0) return;
        var idx = _promoGrid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _promotions.Count) return;
        var p = _promotions[idx];
        await _services.Promotions.SetActiveAsync(p.PromotionId, !p.IsActive);
        await LoadAllAsync();
    }

    private async Task OpenNewPromotionDialogAsync()
    {
        using var dlg = XonitTheme.CreateModalDialog("New Promotion Rule", 460, 400);
        var nameBox = new TextBox { Location = new Point(165, 22), Width = 260 };
        var rewardCombo = new ComboBox { Location = new Point(165, 58), Width = 260, DropDownStyle = ComboBoxStyle.DropDownList };
        rewardCombo.Items.AddRange(new object[] { "Percentage Off (%)", "Fixed Off (Rs.)", "Buy X Get Y", "Bundle Fixed Price (Rs.)", "Special Unit Price (Rs.)" });
        rewardCombo.SelectedIndex = 0;
        var valBox = new TextBox { Location = new Point(165, 94), Width = 260, Text = "10" };
        var buyBox = new TextBox { Location = new Point(165, 130), Width = 122, Text = "2", PlaceholderText = "Buy X" };
        var getBox = new TextBox { Location = new Point(303, 130), Width = 122, Text = "1", PlaceholderText = "Get Y" };
        var minBillBox = new TextBox { Location = new Point(165, 166), Width = 260, Text = "0" };
        var startTimeBox = new TextBox { Location = new Point(165, 202), Width = 122, PlaceholderText = "HH:mm (opt)" };
        var endTimeBox = new TextBox { Location = new Point(303, 202), Width = 122, PlaceholderText = "HH:mm (opt)" };
        var prioBox = new TextBox { Location = new Point(165, 238), Width = 122, Text = "10" };
        var stackChk = new CheckBox { Text = "Stackable", Location = new Point(306, 240), AutoSize = true };

        var saveBtn = XonitTheme.CreatePrimaryButton("Create Promotion", 38);
        saveBtn.Location = new Point(165, 294);
        saveBtn.Width = 260;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(valBox.Text, out var val);
                decimal.TryParse(minBillBox.Text, out var minBill);
                decimal.TryParse(buyBox.Text, out var buyQty);
                decimal.TryParse(getBox.Text, out var getQty);
                int.TryParse(prioBox.Text, out var prio);

                var rwType = (PromotionRewardType)(rewardCombo.SelectedIndex + 1);
                var promo = new AdvancedPromotion
                {
                    Name = nameBox.Text.Trim(),
                    PromotionType = rwType == PromotionRewardType.PercentageOff ? DiscountType.Percentage : DiscountType.FixedAmount,
                    DiscountValue = val,
                    MinBillMinor = Money.ToMinorUnits(Math.Max(0m, minBill)),
                    StartTime = string.IsNullOrWhiteSpace(startTimeBox.Text) ? null : startTimeBox.Text.Trim(),
                    EndTime = string.IsNullOrWhiteSpace(endTimeBox.Text) ? null : endTimeBox.Text.Trim(),
                    Priority = prio,
                    Stackable = stackChk.Checked,
                    IsActive = true,
                    CreatedByUserId = _currentUser.UserId,
                    Rewards = new List<PromotionReward>
                    {
                        new()
                        {
                            RewardType = rwType,
                            DiscountValue = val,
                            BuyQuantityMilli = Quantity.ToMilliUnits(Math.Max(0m, buyQty)),
                            GetQuantityMilli = Quantity.ToMilliUnits(Math.Max(0m, getQty))
                        }
                    }
                };
                await _services.Promotions.CreateAsync(promo);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Promotion Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Promotion Name", 24, 26), nameBox,
            XonitTheme.CreateFieldLabel("Reward Type", 24, 62), rewardCombo,
            XonitTheme.CreateFieldLabel("Discount / Price", 24, 98), valBox,
            XonitTheme.CreateFieldLabel("Buy X / Get Y", 24, 134), buyBox, getBox,
            XonitTheme.CreateFieldLabel("Min Bill (Rs.)", 24, 170), minBillBox,
            XonitTheme.CreateFieldLabel("Time Window", 24, 206), startTimeBox, endTimeBox,
            XonitTheme.CreateFieldLabel("Priority", 24, 242), prioBox, stackChk,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAllAsync();
    }

    private async Task OpenNewCouponDialogAsync()
    {
        if (_promotions.Count == 0) { MessageBox.Show("Create a promotion first.", "Coupon", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        using var dlg = XonitTheme.CreateModalDialog("Create Coupon Code", 420, 260);
        var promoCombo = new ComboBox { Location = new Point(150, 22), Width = 240, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = _promotions.ToList(), DisplayMember = "Name", ValueMember = "PromotionId" };
        var codeBox = new TextBox { Location = new Point(150, 58), Width = 240, PlaceholderText = "e.g. SAVE10" };
        var limitBox = new TextBox { Location = new Point(150, 94), Width = 240, PlaceholderText = "Blank = unlimited" };
        var expPicker = new DateTimePicker { Location = new Point(150, 130), Width = 240, ShowCheckBox = true, Checked = true, Value = DateTime.Today.AddDays(30) };
        var saveBtn = XonitTheme.CreatePrimaryButton("Create Coupon", 38);
        saveBtn.Location = new Point(150, 182);
        saveBtn.Width = 240;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                int? limit = int.TryParse(limitBox.Text, out var l) && l > 0 ? l : null;
                var exp = expPicker.Checked ? expPicker.Value.Date.ToString("yyyy-MM-dd") : null;
                await _services.Promotions.CreateCouponAsync((long)promoCombo.SelectedValue!, codeBox.Text, limit, exp);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Coupon Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Promotion", 24, 26), promoCombo,
            XonitTheme.CreateFieldLabel("Coupon Code", 24, 62), codeBox,
            XonitTheme.CreateFieldLabel("Usage Limit", 24, 98), limitBox,
            XonitTheme.CreateFieldLabel("Expiry Date", 24, 134), expPicker,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAllAsync();
    }

    private async Task RunSimulationAsync()
    {
        decimal.TryParse(_simQtyBox.Text, out var qty);
        decimal.TryParse(_simPriceBox.Text, out var price);
        var promos = await _services.Promotions.GetAllAsync(activeOnly: true);
        var coupons = await _services.Promotions.GetCouponsAsync();

        var lines = new[] { new PromoCartLineInput(1, 1, "Sample Item", Money.ToMinorUnits(Math.Max(0m, price)), Quantity.ToMilliUnits(Math.Max(0m, qty))) };
        var res = PromotionEngine.Evaluate(lines, promos, DateTime.Now, enteredCouponCode: _simCouponBox.Text.Trim(), coupons: coupons);

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Simulation Time: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Subtotal:        {Money.Format(res.SubtotalMinor)}");
        sb.AppendLine($"Total Discount:  -{Money.Format(res.TotalDiscountMinor)}");
        sb.AppendLine($"Final Payable:   {Money.Format(res.FinalTotalMinor)}");
        sb.AppendLine(new string('-', 52));
        if (res.AppliedPromotions.Count == 0)
            sb.AppendLine("No active promotions matched this sample cart.");
        else
            foreach (var a in res.AppliedPromotions)
                sb.AppendLine($"• {a.Reason}  =>  -{Money.Format(a.DiscountMinor)}");

        _simOutput.Text = sb.ToString();
    }
}

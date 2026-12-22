using System.Drawing;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

public sealed class ReportsView : UserControl
{
    private readonly AppServices _services;
    private readonly Label _revenueValue = new();
    private readonly Label _txValue = new();
    private readonly Label _profitValue = new();
    private readonly Label _lowStockValue = new();
    private readonly DataGridView _dailyGrid;

    public ReportsView(AppServices services)
    {
        _services = services;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var kpiPanel = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 104, BackColor = XonitTheme.Background, Padding = new Padding(0, 0, 0, 12) };
        kpiPanel.Controls.Add(MakeKpiCard("Today's Revenue", _revenueValue, XonitTheme.Primary));
        kpiPanel.Controls.Add(MakeKpiCard("Transactions", _txValue, XonitTheme.DarkNavy));
        kpiPanel.Controls.Add(MakeKpiCard("Gross Profit", _profitValue, XonitTheme.Success));
        kpiPanel.Controls.Add(MakeKpiCard("Low Stock Items", _lowStockValue, XonitTheme.Warning));

        _dailyGrid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = XonitTheme.Surface,
            BorderStyle = BorderStyle.FixedSingle,
            AllowUserToAddRows = false,
            ReadOnly = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false
        };
        _dailyGrid.Columns.Add("Date", "Date");
        _dailyGrid.Columns.Add("Tx", "Transactions");
        _dailyGrid.Columns.Add("Gross", "Gross Sales");
        _dailyGrid.Columns.Add("Discounts", "Discounts");
        _dailyGrid.Columns.Add("Net", "Net Sales");
        _dailyGrid.Columns.Add("COGS", "Actual COGS");
        _dailyGrid.Columns.Add("Profit", "Gross Profit");

        Controls.Add(_dailyGrid);
        Controls.Add(kpiPanel);

        Load += async (_, _) => await LoadReportsAsync();
    }

    private static Panel MakeKpiCard(string title, Label valueLabel, Color accent)
    {
        var card = new Panel
        {
            Width = 220,
            Height = 84,
            BackColor = XonitTheme.Surface,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 12, 0),
            Padding = new Padding(12)
        };
        valueLabel.Font = XonitTheme.HeadingFont;
        valueLabel.ForeColor = accent;
        valueLabel.Location = new Point(12, 34);
        valueLabel.AutoSize = true;
        valueLabel.Text = "-";
        card.Controls.Add(new Label { Text = title, Location = new Point(12, 12), AutoSize = true, ForeColor = XonitTheme.TextSecondary, Font = XonitTheme.SmallFont });
        card.Controls.Add(valueLabel);
        return card;
    }

    private async Task LoadReportsAsync()
    {
        var today = DateTime.Today;
        var kpis = await _services.Reports.GetDashboardKpisAsync(today.ToString("yyyy-MM-dd"), today);
        _revenueValue.Text = Money.Format(kpis.RevenueMinor);
        _txValue.Text = kpis.TransactionCount.ToString();
        _profitValue.Text = Money.Format(kpis.GrossProfitMinor);
        _lowStockValue.Text = kpis.LowStockCount.ToString();

        var rows = await _services.Reports.GetDailySalesReportAsync(today.AddDays(-30).ToString("yyyy-MM-dd"), today.ToString("yyyy-MM-dd"));
        _dailyGrid.Rows.Clear();
        foreach (var r in rows)
        {
            _dailyGrid.Rows.Add(
                r.SaleDate, r.Transactions,
                Money.Format(r.GrossSalesMinor), Money.Format(r.DiscountsMinor),
                Money.Format(r.NetSalesMinor), Money.Format(r.CogsMinor), Money.Format(r.GrossProfitMinor));
        }
    }
}

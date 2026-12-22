using System.Drawing;
using RetailPOS.Core.Entities;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Controls;

namespace RetailPOS.Desktop.Forms;

public sealed class MainForm : Form
{
    private readonly AppServices _services;
    private readonly User _currentUser;
    private readonly Panel _contentPanel;
    private readonly Label _headerTitle;
    private readonly Dictionary<string, Button> _navButtons = new();
    private PosView? _activePosView;

    public MainForm(AppServices services, User currentUser)
    {
        _services = services;
        _currentUser = currentUser;

        Text = "XONIT Retail POS";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1024, 680);
        Size = new Size(1280, 760);
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Left navigation rail
        var sidebar = new Panel
        {
            Dock = DockStyle.Left,
            Width = 220,
            BackColor = XonitTheme.DarkNavy
        };

        var brand = new Label
        {
            Text = "XONIT Retail POS",
            ForeColor = Color.White,
            Font = XonitTheme.SubheadingFont,
            Location = new Point(18, 20),
            AutoSize = true
        };
        var modeBadge = new Label
        {
            Text = "Offline-first · v1.0",
            ForeColor = Color.FromArgb(180, 200, 230),
            Font = XonitTheme.SmallFont,
            Location = new Point(18, 46),
            AutoSize = true
        };
        sidebar.Controls.Add(brand);
        sidebar.Controls.Add(modeBadge);

        var items = new[]
        {
            ("pos", "Point of Sale"),
            ("products", "Products"),
            ("inventory", "Inventory"),
            ("restocking", "Restocking"),
            ("reports", "Reports"),
            ("settings", "Settings")
        };

        var y = 88;
        foreach (var (key, label) in items)
        {
            var btn = new Button
            {
                Text = "  " + label,
                TextAlign = ContentAlignment.MiddleLeft,
                Location = new Point(12, y),
                Size = new Size(196, 40),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                BackColor = XonitTheme.DarkNavy,
                Font = XonitTheme.BodyFont,
                Cursor = Cursors.Hand,
                Tag = key
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.Click += (_, _) => Navigate(key, label);
            sidebar.Controls.Add(btn);
            _navButtons[key] = btn;
            y += 46;
        }

        // Top header bar
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 56,
            BackColor = XonitTheme.Surface,
            Padding = new Padding(20, 0, 20, 0)
        };
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(XonitTheme.Border);
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        _headerTitle = new Label
        {
            Text = "Point of Sale",
            Font = XonitTheme.HeadingFont,
            ForeColor = XonitTheme.TextPrimary,
            Dock = DockStyle.Left,
            Width = 320,
            TextAlign = ContentAlignment.MiddleLeft
        };

        var userLabel = new Label
        {
            Text = $"Cashier: {_currentUser.DisplayName}",
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont,
            Dock = DockStyle.Right,
            Width = 240,
            TextAlign = ContentAlignment.MiddleRight
        };

        header.Controls.Add(_headerTitle);
        header.Controls.Add(userLabel);

        _contentPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = XonitTheme.Background,
            Padding = new Padding(16)
        };

        Controls.Add(_contentPanel);
        Controls.Add(header);
        Controls.Add(sidebar);

        KeyPreview = true;
        KeyDown += async (_, e) =>
        {
            if (_activePosView is not null && await _activePosView.HandleShortcutKeyAsync(e.KeyCode))
            {
                e.Handled = true;
            }
        };

        Navigate("pos", "Point of Sale");
    }

    private void Navigate(string key, string title)
    {
        _headerTitle.Text = title;
        foreach (var (k, btn) in _navButtons)
        {
            btn.BackColor = k == key ? XonitTheme.Primary : XonitTheme.DarkNavy;
        }

        _contentPanel.Controls.Clear();
        _activePosView = null;

        Control view = key switch
        {
            "pos" => _activePosView = new PosView(_services, _currentUser),
            "products" => new ProductsView(_services),
            "inventory" or "restocking" => new InventoryView(_services, _currentUser),
            "reports" => new ReportsView(_services),
            "settings" => new SettingsView(_services),
            _ => new PosView(_services, _currentUser)
        };
        _contentPanel.Controls.Add(view);
    }
}

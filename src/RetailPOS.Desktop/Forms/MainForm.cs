using System.Drawing;
using RetailPOS.Core.Entities;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Controls;

namespace RetailPOS.Desktop.Forms;

public sealed class MainForm : Form, IMessageFilter
{
    private readonly AppServices _services;
    private User _currentUser;
    private readonly Panel _contentPanel;
    private readonly Label _headerTitle;
    private readonly Label _userLabel;
    private readonly Dictionary<string, Button> _navButtons = new();
    private readonly System.Windows.Forms.Timer _inactivityTimer;
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private PosView? _activePosView;
    private string _activeKey = "pos";
    private string _activeTitle = "Point of Sale";

    public MainForm(AppServices services, User currentUser)
    {
        _services = services;
        _currentUser = currentUser;

        Text = "XONIT Retail POS";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1060, 700);
        Size = new Size(1320, 780);
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // Left navigation rail
        var sidebar = new Panel { Dock = DockStyle.Left, Width = 228, BackColor = XonitTheme.DarkNavy };

        sidebar.Controls.Add(new Label
        {
            Text = "XONIT Retail POS",
            ForeColor = Color.White,
            Font = XonitTheme.HeadingFont,
            Location = new Point(20, 20),
            AutoSize = true
        });
        sidebar.Controls.Add(new Label
        {
            Text = "Offline-first · v1.0",
            ForeColor = Color.FromArgb(180, 202, 234),
            Font = XonitTheme.SmallFont,
            Location = new Point(20, 48),
            AutoSize = true
        });

        var items = new[]
        {
            ("pos", "Point of Sale"),
            ("products", "Products"),
            ("inventory", "Inventory & Expiry"),
            ("restocking", "Restocking & Suppliers"),
            ("reports", "Reports & Analytics"),
            ("settings", "Settings & Backup")
        };

        var y = 92;
        foreach (var (key, label) in items)
        {
            var btn = new Button
            {
                Text = "   " + label,
                TextAlign = ContentAlignment.MiddleLeft,
                Location = new Point(12, y),
                Size = new Size(204, 42),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                BackColor = XonitTheme.DarkNavy,
                Font = XonitTheme.BodyBoldFont,
                Cursor = Cursors.Hand,
                Tag = key
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = XonitTheme.NavHover;
            btn.Click += (_, _) => Navigate(key, label);
            sidebar.Controls.Add(btn);
            _navButtons[key] = btn;
            y += 48;
        }

        var lockBtn = XonitTheme.CreateSecondaryButton("Lock Session", 36);
        lockBtn.Dock = DockStyle.Bottom;
        lockBtn.BackColor = XonitTheme.NavHover;
        lockBtn.ForeColor = Color.White;
        lockBtn.FlatAppearance.BorderSize = 0;
        lockBtn.Click += (_, _) => LockSession();
        sidebar.Controls.Add(lockBtn);

        // Top header bar
        var header = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = XonitTheme.Surface, Padding = new Padding(20, 0, 20, 0) };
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
            Width = 360,
            TextAlign = ContentAlignment.MiddleLeft
        };

        _userLabel = new Label
        {
            Text = $"Cashier: {_currentUser.DisplayName}",
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallBoldFont,
            Dock = DockStyle.Right,
            Width = 260,
            TextAlign = ContentAlignment.MiddleRight
        };

        header.Controls.Add(_headerTitle);
        header.Controls.Add(_userLabel);

        _contentPanel = new Panel { Dock = DockStyle.Fill, BackColor = XonitTheme.Background, Padding = new Padding(14) };

        Controls.Add(_contentPanel);
        Controls.Add(header);
        Controls.Add(sidebar);

        KeyPreview = true;
        KeyDown += async (_, e) =>
        {
            _lastActivityUtc = DateTime.UtcNow;
            if (_activePosView is not null && await _activePosView.HandleShortcutKeyAsync(e.KeyCode))
                e.Handled = true;
        };
        MouseMove += (_, _) => _lastActivityUtc = DateTime.UtcNow;
        System.Windows.Forms.Application.AddMessageFilter(this);
        _inactivityTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        _inactivityTimer.Tick += (_, _) =>
        {
            if (DateTime.UtcNow - _lastActivityUtc > TimeSpan.FromMinutes(15))
                LockSession();
        };
        _inactivityTimer.Start();

        FormClosed += (_, _) =>
        {
            _inactivityTimer.Stop();
            System.Windows.Forms.Application.RemoveMessageFilter(this);
        };

        Navigate("pos", "Point of Sale");
    }

    public bool PreFilterMessage(ref Message m)
    {
        const int WM_KEYDOWN = 0x0100;
        const int WM_LBUTTONDOWN = 0x0201;
        const int WM_RBUTTONDOWN = 0x0204;
        const int WM_MOUSEMOVE = 0x0200;
        if (m.Msg is WM_KEYDOWN or WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MOUSEMOVE)
            _lastActivityUtc = DateTime.UtcNow;
        return false;
    }

    private void LockSession()
    {
        _inactivityTimer.Stop();
        using var login = new LoginForm(_services.Auth);
        if (login.ShowDialog(this) != DialogResult.OK || login.AuthenticatedUser is null)
        {
            Close();
            return;
        }

        var userChanged = _currentUser.UserId != login.AuthenticatedUser.UserId;
        _currentUser = login.AuthenticatedUser;
        _userLabel.Text = $"Cashier: {_currentUser.DisplayName}";
        if (userChanged)
            Navigate(_activeKey, _activeTitle);

        _lastActivityUtc = DateTime.UtcNow;
        _inactivityTimer.Start();
    }

    private void Navigate(string key, string title)
    {
        _activeKey = key;
        _activeTitle = title;
        _headerTitle.Text = title;
        foreach (var (k, btn) in _navButtons)
            btn.BackColor = k == key ? XonitTheme.Primary : XonitTheme.DarkNavy;

        _contentPanel.Controls.Clear();
        _activePosView = null;

        Control view = key switch
        {
            "pos" => _activePosView = new PosView(_services, _currentUser),
            "products" => new ProductsView(_services),
            "inventory" => new InventoryView(_services, _currentUser),
            "restocking" => new RestockingView(_services, _currentUser),
            "reports" => new ReportsView(_services, mode => OpenInventoryWithMode(mode)),
            "settings" => new SettingsView(_services, _currentUser),
            _ => _activePosView = new PosView(_services, _currentUser)
        };
        _contentPanel.Controls.Add(view);
    }

    private void OpenInventoryWithMode(InventoryInitialMode mode)
    {
        _activeKey = "inventory";
        _activeTitle = "Inventory & Expiry";
        _headerTitle.Text = _activeTitle;
        foreach (var (k, btn) in _navButtons)
            btn.BackColor = k == "inventory" ? XonitTheme.Primary : XonitTheme.DarkNavy;

        _contentPanel.Controls.Clear();
        _activePosView = null;
        _contentPanel.Controls.Add(new InventoryView(_services, _currentUser, mode));
    }
}

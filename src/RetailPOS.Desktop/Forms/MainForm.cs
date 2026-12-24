using System.Drawing;
using RetailPOS.Core.Entities;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Controls;

namespace RetailPOS.Desktop.Forms;

public sealed class MainForm : Form, IMessageFilter
{
    private readonly AppServices _services;
    private User _currentUser;
    private readonly AppSidebar _sidebar;
    private readonly Panel _contentPanel;
    private readonly Label _headerTitle;
    private readonly Label _userLabel;
    private readonly ToastNotification _toast;
    private readonly System.Windows.Forms.Timer _inactivityTimer;
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private PosView? _activePosView;
    private string _activeKey = "dashboard";
    private string _activeTitle = "Dashboard";

    public MainForm(AppServices services, User currentUser)
    {
        _services = services;
        _currentUser = currentUser;

        Text = "XONIT POS 2.0 — Supermarket Management";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1080, 720);
        Size = new Size(1360, 800);
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // V2 12-module collapsible navigation sidebar
        var navItems = new NavItem[]
        {
            new("dashboard", "Dashboard", "⌂"),
            new("pos", "Point of Sale", "🛒"),
            new("products", "Products", "◫"),
            new("inventory", "Inventory", "▤"),
            new("purchasing", "Purchasing", "⇄"),
            new("customers", "Customers", "☺"),
            new("suppliers", "Suppliers", "◈"),
            new("finance", "Finance", "¤"),
            new("employees", "Employees", "◎"),
            new("reports", "Reports", "▥"),
            new("settings", "Settings", "⚙"),
            new("admin", "Administration", "⛨")
        };

        _sidebar = new AppSidebar(navItems);
        _sidebar.NavigationRequested += Navigate;
        _sidebar.LockRequested += LockSession;

        // Clean top header bar with quick New Sale button & user badge
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 56,
            BackColor = XonitTheme.Surface,
            Padding = new Padding(18, 0, 18, 0)
        };
        XonitTheme.EnableDoubleBuffering(header);
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(XonitTheme.Border);
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        _headerTitle = new Label
        {
            Text = "Dashboard",
            Font = XonitTheme.HeadingFont,
            ForeColor = XonitTheme.TextPrimary,
            Dock = DockStyle.Left,
            Width = 300,
            TextAlign = ContentAlignment.MiddleLeft
        };

        var rightBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 420,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 11, 0, 0),
            BackColor = XonitTheme.Surface
        };

        var quickSaleBtn = XonitTheme.CreatePrimaryButton("+ New Sale (POS)", 32);
        quickSaleBtn.Width = 142;
        quickSaleBtn.Margin = new Padding(8, 0, 0, 0);
        quickSaleBtn.Click += (_, _) => Navigate("pos", "Point of Sale");

        _userLabel = new Label
        {
            Text = $"{_currentUser.DisplayName}",
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallBoldFont,
            AutoSize = true,
            Margin = new Padding(8, 8, 8, 0)
        };

        var versionBadge = XonitTheme.CreateStatusBadge("v2.0 OFFLINE", XonitTheme.SuccessText, XonitTheme.SuccessSoft);
        versionBadge.Margin = new Padding(0, 5, 6, 0);

        rightBar.Controls.Add(quickSaleBtn);
        rightBar.Controls.Add(_userLabel);
        rightBar.Controls.Add(versionBadge);

        header.Controls.Add(_headerTitle);
        header.Controls.Add(rightBar);

        // Non-blocking toast notification bar
        _toast = new ToastNotification();

        _contentPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = XonitTheme.Background,
            Padding = new Padding(14)
        };
        XonitTheme.EnableDoubleBuffering(_contentPanel);

        Controls.Add(_contentPanel);
        Controls.Add(_toast);
        Controls.Add(header);
        Controls.Add(_sidebar);

        KeyPreview = true;
        KeyDown += async (_, e) =>
        {
            _lastActivityUtc = DateTime.UtcNow;
            if (_activePosView is not null && await _activePosView.HandleShortcutKeyAsync(e.KeyCode))
                e.Handled = true;
        };
        MouseMove += (_, _) => _lastActivityUtc = DateTime.UtcNow;
        System.Windows.Forms.Application.AddMessageFilter(this);

        // 15-minute inactivity auto-lock (Plan.md §8)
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

        Navigate("dashboard", "Dashboard");
    }

    public void Notify(string message, bool isError = false, bool isSuccess = false) =>
        _toast.ShowMessage(message, isError, isSuccess);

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
        _userLabel.Text = _currentUser.DisplayName;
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
        _sidebar.SetActive(key);

        _contentPanel.SuspendLayout();
        _contentPanel.Controls.Clear();
        _activePosView = null;

        Control view = key switch
        {
            "dashboard" => new DashboardView(_services, OpenInventoryWithMode),
            "pos" => _activePosView = new PosView(_services, _currentUser),
            "products" => new ProductsView(_services),
            "inventory" => new InventoryView(_services, _currentUser),
            "purchasing" => new RestockingView(_services, _currentUser),
            "suppliers" => new RestockingView(_services, _currentUser),
            "reports" => new ReportsView(_services, OpenInventoryWithMode),
            "settings" => new SettingsView(_services, _currentUser),
            "customers" => new EmptyState(
                "Customers & Credit Accounts",
                "Customer registration, credit limits, ledger statements, and loyalty accounts are scheduled for XONIT 2.0 Milestone 2 & 5 (Migration 004).",
                "Go to Point of Sale",
                () => Navigate("pos", "Point of Sale")),
            "finance" => new EmptyState(
                "Cashbook, Shifts & Expenses",
                "Cash sessions, drawer reconciliation, expenses, accounts receivable/payable, and P&L are scheduled for XONIT 2.0 Milestone 4 (Migrations 003 & 006).",
                "View Current Reports",
                () => Navigate("reports", "Reports")),
            "employees" => new EmptyState(
                "Employees, Roles & Permissions",
                "Multi-user employee management, 6-role RBAC permission matrix, and PIN-based manager approvals are scheduled for XONIT 2.0 Milestone 5 (Migration 002).",
                "Open Settings",
                () => Navigate("settings", "Settings")),
            "admin" => new EmptyState(
                "System Administration",
                "Database health diagnostics, audit log viewer, license status, and signed updater controls will be consolidated here in Milestone 5–7. Use Settings for backups and licensing today.",
                "Open Settings & Backup",
                () => Navigate("settings", "Settings")),
            _ => new DashboardView(_services, OpenInventoryWithMode)
        };
        _contentPanel.Controls.Add(view);
        _contentPanel.ResumeLayout();
    }

    private void OpenInventoryWithMode(InventoryInitialMode mode)
    {
        _activeKey = "inventory";
        _activeTitle = "Inventory";
        _headerTitle.Text = _activeTitle;
        _sidebar.SetActive("inventory");

        _contentPanel.SuspendLayout();
        _contentPanel.Controls.Clear();
        _activePosView = null;
        _contentPanel.Controls.Add(new InventoryView(_services, _currentUser, mode));
        _contentPanel.ResumeLayout();
    }
}

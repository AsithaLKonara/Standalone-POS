using System.Drawing;
using RetailPOS.Core.Entities;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Controls;

namespace RetailPOS.Desktop.Forms;

public sealed class MainForm : Form, IMessageFilter
{
    private static readonly HashSet<string> CashierAllowedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "pos",
        "dashboard"
    };

    private static bool IsCashierOnly(User user) =>
        string.Equals(user.RoleName?.Trim(), "Cashier", StringComparison.OrdinalIgnoreCase);

    private readonly AppServices _services;
    private User _currentUser;
    private readonly AppSidebar _sidebar;
    private readonly Panel _contentPanel;
    private readonly Label _headerTitle;
    private readonly Label _userLabel;
    private readonly ToastNotification _toast;
    private readonly System.Windows.Forms.Timer _inactivityTimer;
    private readonly System.Windows.Forms.Timer _dailyBackupTimer;
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private PosView? _activePosView;
    private ProductsView? _activeProductsView;
    private InventoryView? _activeInventoryView;
    private string _activeKey = "dashboard";
    private string _activeTitle = "Dashboard";
    private bool _isFullscreen;
    private FormWindowState _prevWindowState = FormWindowState.Normal;
    private FormBorderStyle _prevBorderStyle = FormBorderStyle.Sizable;
    private readonly TouchButton _fullscreenBtn;

    public MainForm(AppServices services, User currentUser, bool kioskMode = false)
    {
        _services = services;
        _currentUser = currentUser;

        Text = $"XONIT {XonitTheme.AppVersion} — Enterprise Supermarket Management";
        XonitTheme.ApplyAppIcon(this);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1080, 720);
        Size = new Size(1380, 820);
        if (kioskMode)
        {
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
        }
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        // V5 Touch-First 15-module collapsible navigation sidebar (monochrome geometric glyphs)
        var navItems = new NavItem[]
        {
            new("pos", "Point of Sale", "⊞"),
            new("dashboard", "Dashboard", "⌂"),
            new("products", "Products", "◫"),
            new("inventory", "Inventory", "▤"),
            new("purchasing", "Purchasing", "⇄"),
            new("suppliers", "Suppliers", "◈"),
            new("customers", "Customers", "◎"),
            new("promotions", "Promotions", "%"),
            new("finance", "Finance", "¤"),
            new("reports", "Reports", "▥"),
            new("lossprevention", "Security", "⚑"),
            new("employees", "Employees", "◈"),
            new("hardware", "Hardware", "▣"),
            new("settings", "Settings", "≡"),
            new("admin", "Admin", "⛨")
        };

        _sidebar = new AppSidebar(navItems);
        _sidebar.NavigationRequested += Navigate;
        _sidebar.LockRequested += async () => await LockSessionAsync();

        // Clean desktop top header bar
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 56,
            BackColor = XonitTheme.Surface,
            Padding = new Padding(16, 0, 16, 0)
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
            Width = 260,
            TextAlign = ContentAlignment.MiddleLeft
        };

        var rightBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 9, 0, 0),
            BackColor = XonitTheme.Surface
        };

        var quickSaleBtn = TouchButton.Success("+ NEW SALE", 36);
        quickSaleBtn.Width = 128;
        quickSaleBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        quickSaleBtn.Margin = new Padding(6, 0, 0, 0);
        quickSaleBtn.AccessibleName = "New Sale";
        quickSaleBtn.Click += (_, _) => Navigate("pos", "Point of Sale");

        var closeShiftBtn = TouchButton.Danger("CLOSE SHIFT", 36);
        closeShiftBtn.Width = 116;
        closeShiftBtn.Font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
        closeShiftBtn.Margin = new Padding(6, 0, 0, 0);
        closeShiftBtn.AccessibleName = "Close Shift";
        closeShiftBtn.Click += async (_, _) => await CloseShiftFromHeaderAsync();

        _fullscreenBtn = TouchButton.Secondary("FULL", 36);
        _fullscreenBtn.Width = 68;
        _fullscreenBtn.Font = XonitTheme.SmallBoldFont;
        _fullscreenBtn.Margin = new Padding(6, 0, 0, 0);
        _fullscreenBtn.AccessibleName = "Toggle Fullscreen";
        _fullscreenBtn.Click += (_, _) => ToggleFullscreen();
        new ToolTip().SetToolTip(_fullscreenBtn, "Toggle Fullscreen Mode (F11)");

        _userLabel = new Label
        {
            Text = $"{_currentUser.DisplayName}",
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.BodyBoldFont,
            AutoSize = true,
            Margin = new Padding(8, 9, 8, 0)
        };

        var versionBadge = XonitTheme.CreateStatusBadge($"v{XonitTheme.AppVersion}", XonitTheme.SuccessText, XonitTheme.SuccessSoft);
        versionBadge.Margin = new Padding(0, 8, 6, 0);

        rightBar.Controls.Add(quickSaleBtn);
        rightBar.Controls.Add(closeShiftBtn);
        rightBar.Controls.Add(_fullscreenBtn);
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
            Padding = new Padding(16)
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
            if (e.KeyCode == Keys.F11)
            {
                ToggleFullscreen();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.Control && e.KeyCode == Keys.F)
            {
                if (_activePosView is not null) _activePosView.FocusScanBox();
                else if (_activeProductsView is not null) _activeProductsView.FocusSearchBox();
                else if (_activeInventoryView is not null) _activeInventoryView.FocusSearchBox();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (_activePosView is not null && await _activePosView.HandleShortcutKeyAsync(e.KeyCode))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        MouseMove += (_, _) => _lastActivityUtc = DateTime.UtcNow;
        System.Windows.Forms.Application.AddMessageFilter(this);

        // 15-minute inactivity auto-lock (Plan.md §8) + hourly check for midnight daily auto-backup
        var lastBackupCheckDate = DateTime.UtcNow.Date;
        _inactivityTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        _inactivityTimer.Tick += async (_, _) =>
        {
            if (DateTime.UtcNow.Date > lastBackupCheckDate)
            {
                lastBackupCheckDate = DateTime.UtcNow.Date;
                await _services.EnsureDailyBackupAsync();
            }
            if (DateTime.UtcNow - _lastActivityUtc > TimeSpan.FromMinutes(15))
                await LockSessionAsync();
        };
        _inactivityTimer.Start();

        // Check every hour so 24/7 terminals always create a daily auto-backup across midnight
        _dailyBackupTimer = new System.Windows.Forms.Timer { Interval = 3_600_000 };
        _dailyBackupTimer.Tick += async (_, _) =>
        {
            var rec = await _services.EnsureDailyBackupAsync();
            if (rec is not null)
                Notify($"Daily auto-backup saved: {rec.FilePath}", isSuccess: true);
        };
        _dailyBackupTimer.Start();

        FormClosed += (_, _) =>
        {
            _inactivityTimer.Stop();
            _dailyBackupTimer.Stop();
            System.Windows.Forms.Application.RemoveMessageFilter(this);
        };

        _sidebar.ApplyAllowedKeys(IsCashierOnly(_currentUser) ? CashierAllowedKeys : null);
        Navigate("pos", "Point of Sale");

        var backupHealth = _services.CheckBackupHealth(24.0);
        if (!backupHealth.IsHealthy)
            Notify($"Backup Alert: {backupHealth.Message}", isError: true);
    }

    public void Notify(string message, bool isError = false, bool isSuccess = false) =>
        _toast.ShowMessage(message, isError, isSuccess);

    public bool PreFilterMessage(ref Message m)
    {
        const int WM_KEYDOWN = 0x0100;
        const int WM_CHAR = 0x0102;
        const int WM_LBUTTONDOWN = 0x0201;
        const int WM_RBUTTONDOWN = 0x0204;
        const int WM_MOUSEMOVE = 0x0200;
        if (m.Msg is WM_KEYDOWN or WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MOUSEMOVE)
            _lastActivityUtc = DateTime.UtcNow;

        // Always-ready barcode scanner forwarding on POS and Products screens (never interferes with modal dialogs or text inputs)
        if (m.Msg == WM_CHAR && (_activePosView is not null || _activeProductsView is not null) && ActiveForm == this && (ModifierKeys & (Keys.Control | Keys.Alt)) == 0)
        {
            var ch = (char)m.WParam.ToInt32();
            if (ch >= 33 && ch <= 126) // Printable non-space ASCII (leaves Space for buttons)
            {
                var target = Control.FromHandle(m.HWnd);
                if (target is not TextBoxBase and not ComboBox and not UpDownBase and not DataGridViewTextBoxEditingControl)
                {
                    if (_activePosView is not null)
                        _activePosView.ForwardScanChar(ch);
                    else
                        _activeProductsView?.ForwardScanChar(ch);
                    return true;
                }
            }
        }
        return false;
    }

    private void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _prevWindowState = WindowState;
            _prevBorderStyle = FormBorderStyle;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            WindowState = FormWindowState.Maximized;
            _isFullscreen = true;
            _fullscreenBtn.Text = "EXIT";
        }
        else
        {
            FormBorderStyle = _prevBorderStyle;
            WindowState = _prevWindowState;
            _isFullscreen = false;
            _fullscreenBtn.Text = "FULL";
        }
        _fullscreenBtn.Invalidate();
    }

    private async Task CloseShiftFromHeaderAsync()
    {
        var session = await _services.CashSessionService.GetOpenSessionAsync(_services.ActiveTerminalId);
        if (session is null)
        {
            using var openDlg = new ShiftOpenDialog(_services, _currentUser);
            if (openDlg.ShowDialog(this) == DialogResult.OK)
                Notify("Shift opened successfully.", isSuccess: true);
            return;
        }

        var isBlind = await _services.IsBlindCashCountEnabledAsync();
        var expected = await _services.CashSessionService.GetExpectedCashAsync(session.CashSessionId);
        using var closeDlg = new ShiftCloseDialog(_services, _currentUser, session, isBlind, expected);
        if (closeDlg.ShowDialog(this) == DialogResult.OK && closeDlg.ShiftClosed)
        {
            Notify($"Shift #{session.CashSessionId} closed and Day Sale Summary generated.", isSuccess: true);
            // Offer immediate re-open or lock at day end
            if (MessageBox.Show("Shift closed! Do you want to lock the terminal for day-end?", "Day End Complete", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                await LockSessionAsync();
            else if (_activePosView is not null)
                Navigate("pos", "Point of Sale");
        }
    }

    private async Task LockSessionAsync()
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
        _sidebar.ApplyAllowedKeys(IsCashierOnly(_currentUser) ? CashierAllowedKeys : null);

        var shiftReady = await ShiftWorkflow.EnsureShiftOpenAsync(_services, _currentUser, this);
        if (!shiftReady)
        {
            Close();
            return;
        }

        if (userChanged || (IsCashierOnly(_currentUser) && !CashierAllowedKeys.Contains(_activeKey)))
            Navigate(IsCashierOnly(_currentUser) ? "pos" : _activeKey, IsCashierOnly(_currentUser) ? "Point of Sale" : _activeTitle);

        _lastActivityUtc = DateTime.UtcNow;
        _inactivityTimer.Start();
    }

    private void Navigate(string key, string title)
    {
        if (IsCashierOnly(_currentUser) && !CashierAllowedKeys.Contains(key))
        {
            Notify("Access restricted: Cashier role can only access Point of Sale and Dashboard.", isError: true);
            key = "pos";
            title = "Point of Sale";
        }

        _activeKey = key;
        _activeTitle = title;
        _headerTitle.Text = title;
        _sidebar.SetActive(key);

        _contentPanel.SuspendLayout();
        _contentPanel.Controls.Clear();
        _activePosView = null;
        _activeProductsView = null;
        _activeInventoryView = null;

        Control view = key switch
        {
            "dashboard" => new DashboardView(_services, OpenInventoryWithMode),
            "pos" => _activePosView = new PosView(_services, _currentUser),
            "products" => _activeProductsView = new ProductsView(_services, currentUserId: _currentUser.UserId),
            "inventory" => _activeInventoryView = new InventoryView(_services, _currentUser),
            "purchasing" => new RestockingView(_services, _currentUser),
            "suppliers" => new RestockingView(_services, _currentUser),
            "reports" => new ReportsView(_services, OpenInventoryWithMode),
            "settings" => new SettingsView(_services, _currentUser),
            "customers" => new CustomersView(_services, _currentUser),
            "promotions" => new PromotionsView(_services, _currentUser),
            "finance" => new FinanceView(_services, _currentUser),
            "lossprevention" => new LossPreventionView(_services, _currentUser),
            "employees" => new EmployeesView(_services, _currentUser),
            "hardware" => new HardwareView(_services),
            "admin" => new AdminView(_services),
            _ => new DashboardView(_services, OpenInventoryWithMode)
        };
        _contentPanel.Controls.Add(view);
        _contentPanel.ResumeLayout();
        _activePosView?.FocusScanBox();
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

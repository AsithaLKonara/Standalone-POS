using System.Drawing;
using RetailPOS.Application.Authorization;
using RetailPOS.Core.Entities;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Controls;

namespace RetailPOS.Desktop.Forms;

public sealed class MainForm : Form, IMessageFilter
{
    private static readonly IReadOnlyDictionary<string, string[]> NavPermissions =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["pos"] = new[] { PermissionKeys.PosSell },
            ["dashboard"] = new[] { PermissionKeys.PosSell, PermissionKeys.ReportsView },
            ["products"] = new[] { PermissionKeys.InventoryView },
            ["inventory"] = new[] { PermissionKeys.InventoryView },
            ["purchasing"] = new[] { PermissionKeys.InventoryPurchase },
            ["suppliers"] = new[] { PermissionKeys.InventoryPurchase },
            ["customers"] = new[] { PermissionKeys.CustomersManage },
            ["promotions"] = new[] { PermissionKeys.SettingsManage },
            ["finance"] = new[] { PermissionKeys.FinanceExpenses, PermissionKeys.FinanceCashSession, PermissionKeys.FinanceViewProfit },
            ["reports"] = new[] { PermissionKeys.ReportsView },
            ["lossprevention"] = new[] { PermissionKeys.UsersManage, PermissionKeys.SettingsManage },
            ["employees"] = new[] { PermissionKeys.UsersManage },
            ["hardware"] = new[] { PermissionKeys.SettingsManage },
            ["settings"] = new[] { PermissionKeys.SettingsManage },
            ["admin"] = new[] { PermissionKeys.UsersManage, PermissionKeys.SettingsManage }
        };

    private static readonly IReadOnlyDictionary<string, string> NavTitles =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["pos"] = "Point of Sale",
            ["dashboard"] = "Dashboard",
            ["products"] = "Products",
            ["inventory"] = "Inventory",
            ["purchasing"] = "Purchasing",
            ["suppliers"] = "Suppliers",
            ["customers"] = "Customers",
            ["promotions"] = "Promotions",
            ["finance"] = "Finance",
            ["reports"] = "Reports",
            ["lossprevention"] = "Security",
            ["employees"] = "Employees",
            ["hardware"] = "Hardware",
            ["settings"] = "Settings",
            ["admin"] = "Admin"
        };

    private readonly AppServices _services;
    private User _currentUser;
    private readonly AppSidebar _sidebar;
    private readonly Panel _contentPanel;
    private readonly Label _headerTitle;
    private readonly Label _userLabel;
    private readonly ToastNotification _toast;
    private readonly System.Windows.Forms.Timer _inactivityTimer;
    private readonly System.Windows.Forms.Timer _dailyBackupTimer;
    private readonly ToolTip _toolTip;
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private PosView? _activePosView;
    private ProductsView? _activeProductsView;
    private InventoryView? _activeInventoryView;
    private string _activeKey = "dashboard";
    private string _activeTitle = "Dashboard";
    private bool _isFullscreen;
    private FormWindowState _prevWindowState = FormWindowState.Normal;
    private FormBorderStyle _prevBorderStyle = FormBorderStyle.Sizable;
    private readonly TouchButton _quickSaleBtn;
    private readonly TouchButton _closeShiftBtn;
    private readonly TouchButton _fullscreenBtn;
    private readonly TouchButton _notifBtn;
    private int _notifCount;
    private HashSet<string> _allowedKeys = new(StringComparer.OrdinalIgnoreCase);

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

        // Categorized desktop navigation sidebar (all 15 modules grouped logically)
        var navItems = new NavItem[]
        {
            new("pos", "Point of Sale", "⊞", "Sales"),
            new("dashboard", "Dashboard", "⌂", "Sales"),
            new("products", "Products", "◫", "Catalog & Stock"),
            new("inventory", "Inventory", "▤", "Catalog & Stock"),
            new("purchasing", "Purchasing", "⇄", "Catalog & Stock"),
            new("suppliers", "Suppliers", "◈", "Catalog & Stock"),
            new("customers", "Customers", "◎", "Customers"),
            new("promotions", "Promotions", "%", "Customers"),
            new("finance", "Finance", "¤", "Finance & Reports"),
            new("reports", "Reports", "▥", "Finance & Reports"),
            new("lossprevention", "Security", "⚑", "System"),
            new("employees", "Employees", "◈", "System"),
            new("hardware", "Hardware", "▣", "System"),
            new("settings", "Settings", "≡", "System"),
            new("admin", "Admin", "⛨", "System")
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

        _quickSaleBtn = TouchButton.Success("+ NEW SALE", 36);
        _quickSaleBtn.Width = 128;
        _quickSaleBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        _quickSaleBtn.Margin = new Padding(6, 0, 0, 0);
        _quickSaleBtn.AccessibleName = "New Sale";
        _quickSaleBtn.Click += (_, _) => Navigate("pos", "Point of Sale");

        _closeShiftBtn = TouchButton.Danger("CLOSE SHIFT", 36);
        _closeShiftBtn.Width = 116;
        _closeShiftBtn.Font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
        _closeShiftBtn.Margin = new Padding(6, 0, 0, 0);
        _closeShiftBtn.AccessibleName = "Close Shift";
        _closeShiftBtn.Click += async (_, _) => await CloseShiftFromHeaderAsync();

        _toolTip = new ToolTip();

        _fullscreenBtn = TouchButton.Secondary("FULL", 36);
        _fullscreenBtn.Width = 68;
        _fullscreenBtn.Font = XonitTheme.SmallBoldFont;
        _fullscreenBtn.Margin = new Padding(6, 0, 0, 0);
        _fullscreenBtn.AccessibleName = "Toggle Fullscreen";
        _fullscreenBtn.Click += (_, _) => ToggleFullscreen();
        _toolTip.SetToolTip(_fullscreenBtn, "Toggle Fullscreen Mode (F11)");

        _notifBtn = TouchButton.Secondary("🔔 0", 36);
        _notifBtn.Width = 74;
        _notifBtn.Font = XonitTheme.SmallBoldFont;
        _notifBtn.Margin = new Padding(6, 0, 0, 0);
        _notifBtn.AccessibleName = "Notifications and Alerts";
        _notifBtn.Click += async (_, _) => await OpenNotificationsDropdownAsync();
        _toolTip.SetToolTip(_notifBtn, "View Low Stock, Expiry, Backup & Shift Alerts");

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

        rightBar.Controls.Add(_quickSaleBtn);
        rightBar.Controls.Add(_closeShiftBtn);
        rightBar.Controls.Add(_fullscreenBtn);
        rightBar.Controls.Add(_notifBtn);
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

        // 15-minute inactivity auto-lock (Plan.md §8)
        _inactivityTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        _inactivityTimer.Tick += async (_, _) =>
        {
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
            _inactivityTimer.Dispose();
            _dailyBackupTimer.Stop();
            _dailyBackupTimer.Dispose();
            _toolTip.Dispose();
            System.Windows.Forms.Application.RemoveMessageFilter(this);
        };

        var initialPerms = _services.PermissionService.GetPermissionsForUserAsync(_currentUser.UserId).GetAwaiter().GetResult();
        ApplyUserPermissions(initialPerms);
        NavigateToDefaultView();

        var backupHealth = _services.CheckBackupHealth(24.0);
        if (!backupHealth.IsHealthy)
            Notify($"Backup Alert: {backupHealth.Message}", isError: true);

        Shown += async (_, _) => await RefreshNotificationBadgeAsync();
    }

    private async Task<List<(string Severity, string Title, string Detail, Func<Task> OnOpen)>> CollectNotificationsAsync()
    {
        var items = new List<(string Severity, string Title, string Detail, Func<Task> OnOpen)>();
        try
        {
            var today = DateTime.Today;
            var kpis = await _services.Reports.GetKpisForRangeAsync(
                today.ToString("yyyy-MM-dd"),
                today.ToString("yyyy-MM-dd"),
                today);

            if (kpis.LowStockCount > 0)
                items.Add(("WARN", $"{kpis.LowStockCount} Low Stock Product(s)", "Items are at or below their reorder level.", () => { OpenInventoryWithMode(InventoryInitialMode.LowStockAlerts); return Task.CompletedTask; }));

            var expiryTotal = kpis.ExpiredBatchCount + kpis.CriticalExpiryCount;
            if (expiryTotal > 0)
                items.Add(("ERR", $"{expiryTotal} Expiry Alert(s)", $"{kpis.ExpiredBatchCount} expired, {kpis.CriticalExpiryCount} critical (<= 7 days).", () => { OpenInventoryWithMode(InventoryInitialMode.ExpiryAlerts); return Task.CompletedTask; }));
        }
        catch (Exception ex)
        {
            _services.Logger.Warning(ex, "Failed to collect stock and expiry notifications.");
        }

        try
        {
            var backup = _services.CheckBackupHealth(24.0);
            if (!backup.IsHealthy)
                items.Add(("ERR", "Backup Reminder", backup.Message, () => { Navigate("settings", "Settings"); return Task.CompletedTask; }));
        }
        catch (Exception ex)
        {
            _services.Logger.Warning(ex, "Failed to collect backup health notification.");
        }

        try
        {
            var shift = await _services.CashSessionService.GetOpenSessionAsync(_services.ActiveTerminalId);
            if (shift is null)
                items.Add(("WARN", "No Active Shift Open", "Open a morning shift before completing daily sales.", () => CloseShiftFromHeaderAsync()));
        }
        catch (Exception ex)
        {
            _services.Logger.Warning(ex, "Failed to collect open shift notification.");
        }

        try
        {
            var lic = await _services.ValidateStoredLicenseAsync();
            if (!lic.IsValid)
                items.Add(("ERR", "License Attention Needed", lic.Error ?? "Activate your terminal license.", () => { Navigate("settings", "Settings"); return Task.CompletedTask; }));
        }
        catch (Exception ex)
        {
            _services.Logger.Warning(ex, "Failed to collect license validation notification.");
        }

        return items;
    }

    private void UpdateNotificationBadge(IReadOnlyList<(string Severity, string Title, string Detail, Func<Task> OnOpen)> list)
    {
        _notifCount = list.Count;
        var hasErr = list.Any(i => i.Severity == "ERR");
        if (_notifCount > 0)
        {
            _notifBtn.Text = $"🔔 {_notifCount}";
            _notifBtn.FillColor = hasErr ? XonitTheme.DangerSoft : XonitTheme.WarningSoft;
            _notifBtn.TextColor = hasErr ? XonitTheme.Danger : XonitTheme.Warning;
            _notifBtn.BorderColor = hasErr ? XonitTheme.Danger : ColorTranslator.FromHtml("#F59E0B");
        }
        else
        {
            _notifBtn.Text = "🔔 0";
            _notifBtn.FillColor = XonitTheme.Surface;
            _notifBtn.TextColor = XonitTheme.TextSecondary;
            _notifBtn.BorderColor = XonitTheme.BorderStrong;
        }
        _notifBtn.Invalidate();
    }

    private async Task RefreshNotificationBadgeAsync()
    {
        var list = await CollectNotificationsAsync();
        UpdateNotificationBadge(list);
    }

    private async Task OpenNotificationsDropdownAsync()
    {
        var list = await CollectNotificationsAsync();
        UpdateNotificationBadge(list);

        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Font = XonitTheme.BodyFont,
            AutoSize = true
        };

        var header = new ToolStripLabel($"Notifications ({list.Count})")
        {
            Font = XonitTheme.BodyBoldFont,
            ForeColor = XonitTheme.DarkNavy,
            Padding = new Padding(6, 6, 6, 4)
        };
        menu.Items.Add(header);
        menu.Items.Add(new ToolStripSeparator());

        if (list.Count == 0)
        {
            var okItem = new ToolStripMenuItem("✓  All caught up — no active alerts") { Enabled = false };
            menu.Items.Add(okItem);
        }
        else
        {
            foreach (var n in list)
            {
                var prefix = n.Severity == "ERR" ? "● " : "▲ ";
                var item = new ToolStripMenuItem($"{prefix}{n.Title} — {n.Detail}")
                {
                    ForeColor = n.Severity == "ERR" ? XonitTheme.Danger : XonitTheme.Warning,
                    Padding = new Padding(4, 4, 8, 4)
                };
                var action = n.OnOpen;
                var title = n.Title;
                item.Click += async (_, _) =>
                {
                    try
                    {
                        await action();
                    }
                    catch (Exception ex)
                    {
                        _services.Logger.Warning(ex, "Failed to handle notification action for {Title}.", title);
                        Notify($"Unable to open alert: {ex.Message}", isError: true);
                    }
                };
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(new ToolStripSeparator());
        var refreshItem = new ToolStripMenuItem("↻  Refresh Alerts");
        refreshItem.Click += async (_, _) => await RefreshNotificationBadgeAsync();
        menu.Items.Add(refreshItem);

        var screenPt = _notifBtn.PointToScreen(new Point(_notifBtn.Width, _notifBtn.Height + 2));
        menu.Show(screenPt, ToolStripDropDownDirection.BelowLeft);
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
        if (!await _services.PermissionService.HasPermissionAsync(_currentUser.UserId, PermissionKeys.FinanceCashSession))
        {
            Notify("Access denied: you do not have permission to manage cash shifts.", isError: true);
            return;
        }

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
        var perms = await _services.PermissionService.GetPermissionsForUserAsync(_currentUser.UserId);
        ApplyUserPermissions(perms);

        var shiftReady = await ShiftWorkflow.EnsureShiftOpenAsync(_services, _currentUser, this);
        if (!shiftReady)
        {
            Close();
            return;
        }

        if (userChanged || !_allowedKeys.Contains(_activeKey))
            NavigateToDefaultView();

        _lastActivityUtc = DateTime.UtcNow;
        _inactivityTimer.Start();
    }

    private void ApplyUserPermissions(IReadOnlySet<string> perms)
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (navKey, requiredPerms) in NavPermissions)
        {
            if (requiredPerms.Any(perms.Contains))
                allowed.Add(navKey);
        }

        _allowedKeys = allowed;
        _sidebar.ApplyAllowedKeys(_allowedKeys);
        _quickSaleBtn.Visible = _allowedKeys.Contains("pos");
        _closeShiftBtn.Visible = perms.Contains(PermissionKeys.FinanceCashSession);
    }

    private void NavigateToDefaultView()
    {
        var preferredOrder = new[] { "pos", "dashboard", "inventory", "products", "finance", "reports" };
        var targetKey = preferredOrder.FirstOrDefault(k => _allowedKeys.Contains(k))
            ?? _allowedKeys.FirstOrDefault();

        if (targetKey is not null)
        {
            var title = NavTitles.GetValueOrDefault(targetKey, targetKey);
            Navigate(targetKey, title);
            return;
        }

        _activeKey = string.Empty;
        _activeTitle = "Access Restricted";
        _headerTitle.Text = _activeTitle;
        _contentPanel.SuspendLayout();
        ClearContentPanel();
        _contentPanel.Controls.Add(new EmptyState(
            "No Modules Assigned",
            "Your current role does not have access to any navigation modules. Contact an administrator."));
        _contentPanel.ResumeLayout();
    }

    private void ClearContentPanel()
    {
        var oldControls = _contentPanel.Controls.Cast<Control>().ToArray();
        _contentPanel.Controls.Clear();
        _activePosView = null;
        _activeProductsView = null;
        _activeInventoryView = null;

        foreach (var ctrl in oldControls)
        {
            if (!ctrl.IsDisposed)
                ctrl.Dispose();
        }
    }

    private void Navigate(string key, string title)
    {
        if (!_allowedKeys.Contains(key))
        {
            Notify($"Access restricted: your role does not have permission to open {title}.", isError: true);
            if (_allowedKeys.Contains(_activeKey))
                return;
            NavigateToDefaultView();
            return;
        }

        _activeKey = key;
        _activeTitle = title;
        _headerTitle.Text = title;
        _sidebar.SetActive(key);

        _contentPanel.SuspendLayout();
        ClearContentPanel();

        Control view = key switch
        {
            "dashboard" => new DashboardView(_services, OpenInventoryWithMode),
            "pos" => _activePosView = new PosView(_services, _currentUser),
            "products" => _activeProductsView = new ProductsView(_services, currentUserId: _currentUser.UserId),
            "inventory" => _activeInventoryView = new InventoryView(_services, _currentUser),
            "purchasing" => new RestockingView(_services, _currentUser),
            "suppliers" => new RestockingView(_services, _currentUser),
            "reports" => new ReportsView(_services, mode => OpenInventoryWithMode(mode), _currentUser.UserId),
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
        if (!_services.PermissionService.HasPermissionAsync(_currentUser.UserId, PermissionKeys.InventoryView).GetAwaiter().GetResult())
        {
            Notify("Access restricted: your role does not have permission to view Inventory.", isError: true);
            return;
        }

        _activeKey = "inventory";
        _activeTitle = "Inventory";
        _headerTitle.Text = _activeTitle;
        _sidebar.SetActive("inventory");

        _contentPanel.SuspendLayout();
        ClearContentPanel();
        _activeInventoryView = new InventoryView(_services, _currentUser, mode);
        _contentPanel.Controls.Add(_activeInventoryView);
        _contentPanel.ResumeLayout();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inactivityTimer.Stop();
            _inactivityTimer.Dispose();
            _dailyBackupTimer.Stop();
            _dailyBackupTimer.Dispose();
            _toolTip.Dispose();
            System.Windows.Forms.Application.RemoveMessageFilter(this);
        }
        base.Dispose(disposing);
    }
}

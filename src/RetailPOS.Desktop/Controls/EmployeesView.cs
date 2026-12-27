using System.Drawing;
using RetailPOS.Core.Entities;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

/// <summary>
/// V2 Module 08 — Employees, 6-Role RBAC & Granular Permission Matrix.
/// </summary>
public sealed class EmployeesView : UserControl
{
    private readonly AppServices _services;
    private readonly User _currentUser;
    private readonly DataGridView _empGrid;
    private readonly ComboBox _roleCombo;
    private readonly CheckedListBox _permList;
    private IReadOnlyList<User> _employees = Array.Empty<User>();
    private IReadOnlyList<Role> _roles = Array.Empty<Role>();
    private IReadOnlyList<Permission> _permissions = Array.Empty<Permission>();

    public EmployeesView(AppServices services, User currentUser)
    {
        _services = services;
        _currentUser = currentUser;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = XonitTheme.BodyFont };

        // Tab 1: Employees
        var empTab = new TabPage("Employees") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var bar = XonitTheme.CreateCard(new Padding(10));
        bar.Dock = DockStyle.Top;
        bar.Height = 52;

        var addBtn = XonitTheme.CreatePrimaryButton("+ New Employee", 30);
        addBtn.Location = new Point(10, 10);
        addBtn.Width = 132;
        addBtn.Click += async (_, _) => await OpenEmployeeDialogAsync(null);

        var editBtn = XonitTheme.CreateSecondaryButton("Edit", 30);
        editBtn.Location = new Point(150, 10);
        editBtn.Width = 76;
        editBtn.Click += async (_, _) => { var u = GetSelectedEmployee(); if (u is not null) await OpenEmployeeDialogAsync(u); };

        var resetPwdBtn = XonitTheme.CreateSecondaryButton("Reset Password", 30);
        resetPwdBtn.Location = new Point(234, 10);
        resetPwdBtn.Width = 122;
        resetPwdBtn.Click += (_, _) => OpenResetPassword();

        var toggleBtn = XonitTheme.CreateDangerButton("Activate / Deactivate", 30);
        toggleBtn.Location = new Point(364, 10);
        toggleBtn.Width = 156;
        toggleBtn.Click += async (_, _) => await ToggleSelectedEmployeeAsync();

        bar.Controls.AddRange(new Control[] { addBtn, editBtn, resetPwdBtn, toggleBtn });

        var card = XonitTheme.CreateCard(new Padding(1));
        card.Dock = DockStyle.Fill;
        _empGrid = XonitTheme.CreateStyledGrid();
        _empGrid.Columns.Add("Username", "USERNAME");
        _empGrid.Columns.Add("Name", "DISPLAY NAME");
        _empGrid.Columns.Add("Role", "ROLE");
        _empGrid.Columns.Add("Code", "EMP CODE");
        _empGrid.Columns.Add("Phone", "PHONE");
        _empGrid.Columns.Add("MaxDisc", "MAX DISC %");
        _empGrid.Columns.Add("Status", "STATUS");
        _empGrid.Columns.Add("LastLogin", "LAST LOGIN");
        card.Controls.Add(_empGrid);
        empTab.Controls.Add(card);
        empTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        empTab.Controls.Add(bar);

        // Tab 2: Roles & Permissions Matrix
        var rpTab = new TabPage("Roles & Permissions") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var rpBar = XonitTheme.CreateCard(new Padding(10));
        rpBar.Dock = DockStyle.Top;
        rpBar.Height = 52;
        _roleCombo = new ComboBox { Location = new Point(74, 13), Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
        _roleCombo.SelectedIndexChanged += async (_, _) => await LoadRolePermissionsAsync();
        var savePermBtn = XonitTheme.CreatePrimaryButton("Save Role Permissions", 30);
        savePermBtn.Location = new Point(308, 10);
        savePermBtn.Width = 176;
        savePermBtn.Click += async (_, _) => await SaveRolePermissionsAsync();
        rpBar.Controls.AddRange(new Control[] { XonitTheme.CreateFieldLabel("ROLE", 16, 17), _roleCombo, savePermBtn });

        var rpCard = XonitTheme.CreateCard(new Padding(12));
        rpCard.Dock = DockStyle.Fill;
        _permList = new CheckedListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, CheckOnClick = true, Font = XonitTheme.BodyFont };
        rpCard.Controls.Add(_permList);
        rpTab.Controls.Add(rpCard);
        rpTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        rpTab.Controls.Add(rpBar);

        tabs.TabPages.AddRange(new[] { empTab, rpTab });
        Controls.Add(tabs);

        Load += async (_, _) => await LoadAllAsync();
    }

    private User? GetSelectedEmployee()
    {
        if (_empGrid.SelectedRows.Count == 0) return null;
        var idx = _empGrid.SelectedRows[0].Index;
        return idx >= 0 && idx < _employees.Count ? _employees[idx] : null;
    }

    private async Task LoadAllAsync()
    {
        _employees = await _services.EmployeeService.GetEmployeesAsync();
        _empGrid.SuspendLayout();
        _empGrid.Rows.Clear();
        foreach (var e in _employees)
        {
            _empGrid.Rows.Add(
                e.Username,
                e.DisplayName,
                e.RoleName ?? "-",
                e.EmployeeCode ?? "-",
                e.Phone ?? "-",
                $"{e.MaxDiscountPercent:0.##}%",
                e.IsActive ? "Active" : "Inactive",
                e.LastLoginAtUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "Never");
        }
        _empGrid.ResumeLayout();

        if (_roles.Count == 0)
        {
            _roles = await _services.EmployeeService.GetRolesAsync();
            _permissions = await _services.EmployeeService.GetPermissionsAsync();
            _roleCombo.DataSource = _roles.ToList();
            _roleCombo.DisplayMember = "Name";
            _roleCombo.ValueMember = "RoleId";
            await LoadRolePermissionsAsync();
        }
    }

    private async Task LoadRolePermissionsAsync()
    {
        if (_roleCombo.SelectedValue is not long roleId || _permissions.Count == 0) return;
        var assigned = (await _services.EmployeeService.GetRolePermissionsAsync(roleId))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        _permList.Items.Clear();
        foreach (var p in _permissions)
        {
            _permList.Items.Add($"[{p.Category}] {p.Key} — {p.Description}", assigned.Contains(p.Key));
        }
    }

    private async Task SaveRolePermissionsAsync()
    {
        if (_roleCombo.SelectedValue is not long roleId) return;
        var keys = new List<string>();
        for (var i = 0; i < _permissions.Count; i++)
        {
            if (_permList.GetItemChecked(i))
                keys.Add(_permissions[i].Key);
        }
        await _services.EmployeeService.SaveRolePermissionsAsync(roleId, keys, _currentUser.UserId);
        MessageBox.Show("Role permissions updated.", "Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task OpenEmployeeDialogAsync(User? existing)
    {
        var roles = await _services.EmployeeService.GetRolesAsync();
        using var dlg = XonitTheme.CreateModalDialog(existing is null ? "New Employee" : $"Edit Employee — {existing.Username}", 440, existing is null ? 410 : 350);
        var userBox = new TextBox { Location = new Point(155, 22), Width = 250, Text = existing?.Username ?? "", Enabled = existing is null };
        var nameBox = new TextBox { Location = new Point(155, 58), Width = 250, Text = existing?.DisplayName ?? "" };
        var roleCombo = new ComboBox { Location = new Point(155, 94), Width = 250, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = roles.ToList(), DisplayMember = "Name", ValueMember = "RoleId" };
        if (existing?.RoleId is long rid) roleCombo.SelectedValue = rid;
        var codeBox = new TextBox { Location = new Point(155, 130), Width = 250, Text = existing?.EmployeeCode ?? "" };
        var phoneBox = new TextBox { Location = new Point(155, 166), Width = 250, Text = existing?.Phone ?? "" };
        var discBox = new TextBox { Location = new Point(155, 202), Width = 250, Text = (existing?.MaxDiscountPercent ?? 10m).ToString("0.##") };

        TextBox? pwdBox = null;
        var saveY = 258;
        if (existing is null)
        {
            pwdBox = new TextBox { Location = new Point(155, 238), Width = 192, UseSystemPasswordChar = true };
            var showPwd = new CheckBox { Text = "Show", Location = new Point(353, 240), AutoSize = true, Font = XonitTheme.SmallFont };
            showPwd.CheckedChanged += (_, _) => pwdBox.UseSystemPasswordChar = !showPwd.Checked;
            dlg.Controls.Add(XonitTheme.CreateFieldLabel("Password (min 6)", 24, 242));
            dlg.Controls.Add(pwdBox);
            dlg.Controls.Add(showPwd);
            saveY = 296;
        }

        var saveBtn = XonitTheme.CreatePrimaryButton(existing is null ? "Create Employee" : "Save Changes", 38);
        saveBtn.Location = new Point(155, saveY);
        saveBtn.Width = 250;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                decimal.TryParse(discBox.Text, out var maxDisc);
                if (existing is null)
                {
                    var selectedRoleName = (roleCombo.SelectedItem as Role)?.Name ?? "User";
                    await _services.EmployeeService.CreateEmployeeAsync(
                        userBox.Text, nameBox.Text, pwdBox!.Text, (long)roleCombo.SelectedValue!,
                        codeBox.Text, phoneBox.Text, null, maxDisc, _currentUser.UserId);
                    MessageBox.Show($"User '{userBox.Text.Trim()}' created with role '{selectedRoleName}'.\nThey can now sign in from the Login screen.", "Employee Created", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    existing.DisplayName = nameBox.Text.Trim();
                    existing.RoleId = (long)roleCombo.SelectedValue!;
                    existing.EmployeeCode = string.IsNullOrWhiteSpace(codeBox.Text) ? null : codeBox.Text.Trim();
                    existing.Phone = string.IsNullOrWhiteSpace(phoneBox.Text) ? null : phoneBox.Text.Trim();
                    existing.MaxDiscountPercent = maxDisc;
                    await _services.EmployeeService.UpdateEmployeeAsync(existing, _currentUser.UserId);
                }
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Username", 24, 26), userBox,
            XonitTheme.CreateFieldLabel("Display Name", 24, 62), nameBox,
            XonitTheme.CreateFieldLabel("Role", 24, 98), roleCombo,
            XonitTheme.CreateFieldLabel("Emp Code", 24, 134), codeBox,
            XonitTheme.CreateFieldLabel("Phone", 24, 170), phoneBox,
            XonitTheme.CreateFieldLabel("Max Discount %", 24, 206), discBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAllAsync();
    }

    private void OpenResetPassword()
    {
        var u = GetSelectedEmployee();
        if (u is null) return;
        using var dlg = XonitTheme.CreateModalDialog($"Reset Password — {u.Username}", 360, 175);
        var pwdBox = new TextBox { Location = new Point(20, 44), Width = 252, UseSystemPasswordChar = true };
        var showResetPwd = new CheckBox { Text = "Show", Location = new Point(280, 46), AutoSize = true, Font = XonitTheme.SmallFont };
        showResetPwd.CheckedChanged += (_, _) => pwdBox.UseSystemPasswordChar = !showResetPwd.Checked;
        var btn = XonitTheme.CreatePrimaryButton("Set New Password", 36);
        btn.Location = new Point(20, 96);
        btn.Width = 316;
        btn.Click += async (_, _) =>
        {
            try
            {
                await _services.EmployeeService.ResetPasswordByAdminAsync(u.UserId, pwdBox.Text, _currentUser.UserId);
                MessageBox.Show("Password reset successfully.", "Security", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        dlg.Controls.AddRange(new Control[] { XonitTheme.CreateFieldLabel("NEW PASSWORD (MIN 6 CHARS)", 20, 22), pwdBox, showResetPwd, btn });
        dlg.ShowDialog(this);
    }

    private async Task ToggleSelectedEmployeeAsync()
    {
        var u = GetSelectedEmployee();
        if (u is null) return;
        try
        {
            await _services.EmployeeService.SetEmployeeActiveAsync(u.UserId, !u.IsActive, _currentUser.UserId);
            await LoadAllAsync();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Action Blocked", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
}

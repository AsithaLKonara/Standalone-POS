using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Desktop.Components;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Desktop.Controls;

public sealed class SettingsView : UserControl
{
    private readonly AppServices _services;
    private readonly User _currentUser;
    private readonly TextBox _storeNameBox;
    private readonly TextBox _storeTinBox;
    private readonly TextBox _storeCodeBox;
    private readonly ComboBox _paperWidthCombo;
    private readonly TextBox _printerBox;
    private readonly TextBox _scalePortBox;
    private readonly TextBox _backupDirBox;
    private readonly Label _installIdLabel;
    private readonly Label _licenseStatusLabel;
    private readonly DataGridView _backupGrid;

    public SettingsView(AppServices services, User currentUser)
    {
        _services = services;
        _currentUser = currentUser;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var topCard = XonitTheme.CreateCard(new Padding(18));
        topCard.Dock = DockStyle.Top;
        topCard.Height = 312;

        _storeNameBox = new TextBox { Location = new Point(165, 22), Width = 280 };
        _storeTinBox = new TextBox { Location = new Point(165, 58), Width = 140, PlaceholderText = "9-digit TIN" };
        _storeCodeBox = new TextBox { Location = new Point(365, 58), Width = 80, PlaceholderText = "SMRT" };
        _paperWidthCombo = new ComboBox { Location = new Point(165, 94), Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
        _paperWidthCombo.Items.AddRange(new object[] { "80mm", "58mm" });
        _paperWidthCombo.SelectedIndex = 0;
        _printerBox = new TextBox { Location = new Point(165, 130), Width = 280, PlaceholderText = @"e.g. \\.\USB001 or C:\temp\receipt.bin" };
        _scalePortBox = new TextBox { Location = new Point(165, 166), Width = 140, Text = "COM3" };
        _backupDirBox = new TextBox { Location = new Point(165, 202), Width = 280 };

        var browseBtn = XonitTheme.CreateSecondaryButton("Browse...", 26);
        browseBtn.Location = new Point(454, 200);
        browseBtn.Width = 90;
        browseBtn.Click += (_, _) =>
        {
            using var folder = new FolderBrowserDialog { Description = "Select Backup Folder (or USB drive)" };
            if (folder.ShowDialog(this) == DialogResult.OK) _backupDirBox.Text = folder.SelectedPath;
        };

        var saveBtn = XonitTheme.CreatePrimaryButton("Save Settings", 44);
        saveBtn.Location = new Point(165, 248);
        saveBtn.Width = 128;
        saveBtn.Click += async (_, _) => await SaveSettingsAsync();

        var testPrintBtn = XonitTheme.CreateSecondaryButton("Test Print", 44);
        testPrintBtn.Location = new Point(301, 248);
        testPrintBtn.Width = 104;
        testPrintBtn.Click += async (_, _) => await TestPrintAsync();

        var backupBtn = XonitTheme.CreateSecondaryButton("Backup Now", 44);
        backupBtn.Location = new Point(413, 248);
        backupBtn.Width = 110;
        backupBtn.Click += async (_, _) => await CreateBackupAsync();

        var restoreBtn = XonitTheme.CreateDangerButton("Restore Backup", 44);
        restoreBtn.Location = new Point(531, 248);
        restoreBtn.Width = 128;
        restoreBtn.Click += async (_, _) => await RestoreBackupAsync();

        // Right column: Account, Licensing & Encrypted Backup
        _installIdLabel = new Label { Text = "Loading...", Font = XonitTheme.MonoFont, ForeColor = XonitTheme.DarkNavy, Location = new Point(575, 42), AutoSize = true };
        var changePwdBtn = XonitTheme.CreateSecondaryButton("Change Password", 34);
        changePwdBtn.Location = new Point(575, 86);
        changePwdBtn.Width = 180;
        changePwdBtn.Click += async (_, _) => await OpenChangePasswordDialogAsync();

        var licenseBtn = XonitTheme.CreateSecondaryButton("Activate License File", 34);
        licenseBtn.Location = new Point(575, 130);
        licenseBtn.Width = 180;
        licenseBtn.Click += async (_, _) => await ActivateLicenseAsync();

        var encBackupBtn = XonitTheme.CreateSecondaryButton("Encrypted Backup (AES-256)", 34);
        encBackupBtn.Location = new Point(575, 174);
        encBackupBtn.Width = 220;
        encBackupBtn.Click += async (_, _) => await CreateEncryptedBackupAsync();

        _licenseStatusLabel = new Label
        {
            Text = "Checking license...",
            Font = XonitTheme.SmallFont,
            ForeColor = XonitTheme.TextSecondary,
            Location = new Point(575, 214),
            Size = new Size(340, 34)
        };

        topCard.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("STORE NAME", 20, 26), _storeNameBox,
            XonitTheme.CreateFieldLabel("STORE 9-DIGIT TIN", 20, 62), _storeTinBox,
            XonitTheme.CreateFieldLabel("CODE", 318, 62), _storeCodeBox,
            XonitTheme.CreateFieldLabel("RECEIPT PAPER", 20, 98), _paperWidthCombo,
            XonitTheme.CreateFieldLabel("PRINTER TARGET", 20, 134), _printerBox,
            XonitTheme.CreateFieldLabel("SCALE COM PORT", 20, 170), _scalePortBox,
            XonitTheme.CreateFieldLabel("BACKUP FOLDER", 20, 206), _backupDirBox, browseBtn,
            saveBtn, testPrintBtn, backupBtn, restoreBtn,
            XonitTheme.CreateFieldLabel("INSTALLATION ID (LIFETIME LICENSE)", 575, 22),
            _installIdLabel,
            changePwdBtn, licenseBtn, encBackupBtn, _licenseStatusLabel
        });

        var gridCard = XonitTheme.CreateCard(new Padding(1));
        gridCard.Dock = DockStyle.Fill;
        _backupGrid = XonitTheme.CreateStyledGrid();
        _backupGrid.Columns.Add("Type", "TYPE");
        _backupGrid.Columns.Add("File", "BACKUP FILE");
        _backupGrid.Columns.Add("Size", "SIZE (BYTES)");
        _backupGrid.Columns.Add("Integrity", "INTEGRITY");
        _backupGrid.Columns.Add("Created", "CREATED (UTC)");
        gridCard.Controls.Add(_backupGrid);

        Controls.Add(gridCard);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        Controls.Add(topCard);

        Load += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _storeNameBox.Text = await _services.Settings.GetValueAsync("store.name") ?? "XONIT Retail Store";
        _storeTinBox.Text = await _services.Settings.GetValueAsync("store.tin") ?? string.Empty;
        _storeCodeBox.Text = await _services.Settings.GetValueAsync("store.code") ?? "XONT";
        _paperWidthCombo.SelectedItem = await _services.Settings.GetValueAsync("printer.width") ?? "80mm";
        _printerBox.Text = await _services.Settings.GetValueAsync("printer.target") ?? string.Empty;
        _scalePortBox.Text = await _services.Settings.GetValueAsync("scale.port") ?? "COM3";
        _backupDirBox.Text = await _services.Settings.GetValueAsync("backup.directory") ?? _services.Paths.ManualBackupsDirectory;
        _installIdLabel.Text = await _services.GetOrCreateInstallationIdAsync();
        await RefreshLicenseStatusAsync();
        await RefreshBackupHistoryAsync();
    }

    private async Task RefreshLicenseStatusAsync()
    {
        var status = await _services.GetLicenseStatusAsync();
        _licenseStatusLabel.Text = status.Summary;
        _licenseStatusLabel.ForeColor = status.IsVerified
            ? XonitTheme.Success
            : (status.IsActivated ? XonitTheme.Warning : XonitTheme.TextSecondary);
    }

    private async Task SaveSettingsAsync()
    {
        var tin = _storeTinBox.Text.Trim();
        if (!string.IsNullOrEmpty(tin) && !TaxCalculator.IsValidSriLankaTin(tin))
        {
            MessageBox.Show("Store TIN must be exactly 9 numeric digits (or leave blank).", "Invalid TIN", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        await _services.Settings.SetValueAsync("store.name", _storeNameBox.Text.Trim());
        await _services.Settings.SetValueAsync("store.tin", tin);
        await _services.Settings.SetValueAsync("store.code", string.IsNullOrWhiteSpace(_storeCodeBox.Text) ? "XONT" : _storeCodeBox.Text.Trim().ToUpperInvariant());
        await _services.Settings.SetValueAsync("printer.width", _paperWidthCombo.SelectedItem?.ToString() ?? "80mm");
        await _services.Settings.SetValueAsync("printer.target", _printerBox.Text.Trim());
        await _services.Settings.SetValueAsync("scale.port", _scalePortBox.Text.Trim());
        await _services.Settings.SetValueAsync("backup.directory", _backupDirBox.Text.Trim());
        await _services.RefreshCheckoutServiceAsync();
        MessageBox.Show("Settings saved.", "Settings", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task TestPrintAsync()
    {
        try
        {
            await SaveSettingsAsync();
            var printer = await _services.CreateReceiptPrinterAsync();
            if (printer is null) { MessageBox.Show("Enter a Printer Target first.", "Test Print", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            await printer.PrintReceiptAsync(new Receipt
            {
                StoreName = _storeNameBox.Text.Trim(),
                ReceiptNumber = "TEST-PRINT",
                CashierName = _currentUser.DisplayName,
                SaleTimeLocal = DateTime.Now,
                PaperWidth = _paperWidthCombo.SelectedItem?.ToString() == "58mm" ? PaperWidth.Mm58 : PaperWidth.Mm80,
                FooterMessage = "Printer test successful!"
            });
            MessageBox.Show("Test print sent successfully.", "Test Print", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { MessageBox.Show($"Test print failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private async Task CreateBackupAsync()
    {
        try
        {
            var dir = string.IsNullOrWhiteSpace(_backupDirBox.Text) ? _services.Paths.ManualBackupsDirectory : _backupDirBox.Text.Trim();
            var record = await _services.Backups.CreateBackupAsync(dir, "manual");
            MessageBox.Show($"Backup complete ({record.IntegrityStatus}).\n{record.FilePath}", "Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await RefreshBackupHistoryAsync();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Backup Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private async Task CreateEncryptedBackupAsync()
    {
        using var passDlg = XonitTheme.CreateModalDialog("AES-256 Encrypted Backup", 380, 175);
        var passBox = new TextBox { Location = new Point(20, 44), Width = 336, UseSystemPasswordChar = true, PlaceholderText = "Enter strong backup passphrase..." };
        var okBtn = XonitTheme.CreatePrimaryButton("Create Encrypted Backup", 36);
        okBtn.Location = new Point(20, 96);
        okBtn.Width = 220;
        okBtn.Click += (_, _) => { passDlg.DialogResult = DialogResult.OK; passDlg.Close(); };
        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 36);
        cancelBtn.Location = new Point(250, 96);
        cancelBtn.Width = 106;
        cancelBtn.DialogResult = DialogResult.Cancel;
        passDlg.Controls.AddRange(new Control[] { XonitTheme.CreateFieldLabel("ENCRYPTION PASSPHRASE", 20, 22), passBox, okBtn, cancelBtn });
        passDlg.AcceptButton = okBtn;
        if (passDlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(passBox.Text)) return;

        try
        {
            var dir = string.IsNullOrWhiteSpace(_backupDirBox.Text) ? _services.Paths.ManualBackupsDirectory : _backupDirBox.Text.Trim();
            var rawRecord = await _services.Backups.CreateBackupAsync(dir, "enc_stage");
            var encPath = rawRecord.FilePath + ".xnbk";
            EncryptedBackupService.EncryptFile(rawRecord.FilePath, encPath, passBox.Text);
            if (File.Exists(rawRecord.FilePath)) File.Delete(rawRecord.FilePath);
            MessageBox.Show($"AES-256-GCM encrypted backup saved:\n{encPath}", "Encrypted Backup Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await RefreshBackupHistoryAsync();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Encrypted Backup Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private async Task RestoreBackupAsync()
    {
        using var ofd = new OpenFileDialog { Filter = "SQLite Backup (*.db)|*.db|All files (*.*)|*.*", Title = "Select Backup File to Restore" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        if (MessageBox.Show("Restoring will overwrite the current database. Continue?", "Confirm Restore", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

        try
        {
            await _services.Backups.RestoreBackupAsync(ofd.FileName, _services.Paths.ManualBackupsDirectory);
            MessageBox.Show("Database restored successfully (a pre-restore safety backup was saved). Restart recommended.", "Restored", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Restore Failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private async Task OpenChangePasswordDialogAsync()
    {
        using var dlg = XonitTheme.CreateModalDialog("Change Administrator Password", 380, 230);
        var curBox = new TextBox { Location = new Point(20, 42), Width = 336, UseSystemPasswordChar = true };
        var newBox = new TextBox { Location = new Point(20, 96), Width = 336, UseSystemPasswordChar = true };
        var btn = XonitTheme.CreatePrimaryButton("Update Password", 38);
        btn.Location = new Point(20, 148);
        btn.Width = 336;
        btn.Click += async (_, _) =>
        {
            try
            {
                await _services.Auth.ChangePasswordAsync(_currentUser.UserId, curBox.Text, newBox.Text);
                MessageBox.Show("Password updated.", "Security", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("CURRENT PASSWORD", 20, 22), curBox,
            XonitTheme.CreateFieldLabel("NEW PASSWORD", 20, 76), newBox,
            btn
        });
        dlg.ShowDialog(this);
        await Task.CompletedTask;
    }

    private async Task ActivateLicenseAsync()
    {
        using var ofd = new OpenFileDialog { Filter = "License JSON (*.json;*.lic)|*.json;*.lic", Title = "Select Signed Offline License File" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        var json = await File.ReadAllTextAsync(ofd.FileName);
        var result = await _services.ValidateAndSaveLicenseAsync(json);
        await RefreshLicenseStatusAsync();
        var icon = result.IsVerified ? MessageBoxIcon.Information : (result.IsActivated ? MessageBoxIcon.Warning : MessageBoxIcon.Error);
        MessageBox.Show(result.Summary, result.IsActivated ? "License Activation" : "License Rejected", MessageBoxButtons.OK, icon);
    }

    private async Task RefreshBackupHistoryAsync()
    {
        var history = await _services.Backups.GetHistoryAsync(50);
        _backupGrid.Rows.Clear();
        foreach (var h in history)
            _backupGrid.Rows.Add(h.BackupType, h.FilePath, h.SizeBytes, h.IntegrityStatus, h.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm"));
    }
}

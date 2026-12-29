using System.Drawing;
using System.Drawing.Printing;
using System.IO.Ports;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Forms;
using RetailPOS.Desktop.Hardware;
using RetailPOS.Infrastructure.Hardware;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Desktop.Controls;

public sealed class SettingsView : UserControl
{
    private readonly AppServices _services;
    private readonly User _currentUser;

    // Business & Bill Template controls
    private readonly PictureBox _logoPreview;
    private readonly Label _logoPathLabel;
    private readonly TextBox _storeNameBox;
    private readonly TextBox _storeTaglineBox;
    private readonly TextBox _storeTinBox;
    private readonly TextBox _storeCodeBox;
    private readonly TextBox _storeBrnBox;
    private readonly TextBox _storePhoneBox;
    private readonly TextBox _storeEmailBox;
    private readonly TextBox _storeWebsiteBox;
    private readonly TextBox _storeAddressBox;
    private readonly TextBox _footerMsgBox;
    private readonly TextBox _returnPolicyBox;
    private string? _uploadedLogoPath;

    // System, Hardware & Licensing controls
    private readonly ComboBox _paperWidthCombo;
    private readonly ComboBox _printerCombo;
    private readonly ComboBox _scalePortCombo;
    private readonly ComboBox _drawerTargetCombo;
    private readonly CheckBox _autoOpenDisplayCheck;
    private readonly NumericUpDown _cardFeeBox;
    private readonly TextBox _backupDirBox;
    private readonly TextBox _dailyBackupPathBox;
    private readonly CheckBox _autoDailyBackupCheck;
    private readonly Label _lastBackupInfoLabel;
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

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = XonitTheme.BodyBoldFont };

        // ============================================================
        // TAB 1: BUSINESS DETAILS & BILL TEMPLATE
        // ============================================================
        var businessTab = new TabPage("Business & Bill Template") { BackColor = XonitTheme.Background, Padding = new Padding(12), AutoScroll = true };
        var businessCard = XonitTheme.CreateCard(new Padding(20));
        businessCard.Location = new Point(12, 12);
        businessCard.Size = new Size(960, 560);

        // Left: Logo Upload Panel
        var logoCard = XonitTheme.CreateCard(new Padding(14));
        logoCard.Location = new Point(20, 20);
        logoCard.Size = new Size(236, 360);

        _logoPreview = new PictureBox
        {
            Location = new Point(28, 38),
            Size = new Size(180, 140),
            SizeMode = PictureBoxSizeMode.Zoom,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = XonitTheme.Background
        };

        var uploadLogoBtn = XonitTheme.CreatePrimaryButton("Upload Logo...", 42);
        uploadLogoBtn.Location = new Point(20, 194);
        uploadLogoBtn.Size = new Size(196, 42);
        uploadLogoBtn.Click += async (_, _) => await UploadLogoAsync();

        var removeLogoBtn = XonitTheme.CreateSecondaryButton("Remove Logo", 38);
        removeLogoBtn.Location = new Point(20, 244);
        removeLogoBtn.Size = new Size(196, 38);
        removeLogoBtn.Click += async (_, _) => await RemoveLogoAsync();

        _logoPathLabel = new Label
        {
            Text = "PNG / JPG / BMP recommended\nShown at top of every bill",
            Location = new Point(20, 294),
            Size = new Size(196, 48),
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont,
            TextAlign = ContentAlignment.TopCenter
        };

        logoCard.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("BUSINESS LOGO", 20, 14),
            _logoPreview, uploadLogoBtn, removeLogoBtn, _logoPathLabel
        });

        // Right: Business Details Form
        const int lx = 282;
        const int ix = 442;
        const int fw = 480;

        _storeNameBox = new TextBox { Location = new Point(ix, 24), Width = fw, PlaceholderText = "Official business / supermarket name" };
        _storeTaglineBox = new TextBox { Location = new Point(ix, 62), Width = fw, PlaceholderText = "e.g. Freshness You Can Trust Every Day" };
        _storeTinBox = new TextBox { Location = new Point(ix, 100), Width = 148, PlaceholderText = "9-digit TIN" };
        _storeCodeBox = new TextBox { Location = new Point(ix + 216, 100), Width = 92, PlaceholderText = "SMRT" };
        _storeBrnBox = new TextBox { Location = new Point(ix + 362, 100), Width = 118, PlaceholderText = "BRN / Reg." };
        _storePhoneBox = new TextBox { Location = new Point(ix, 138), Width = fw, PlaceholderText = "e.g. 011-2345678 / 077-1234567" };
        _storeEmailBox = new TextBox { Location = new Point(ix, 176), Width = 232, PlaceholderText = "info@yourstore.lk" };
        _storeWebsiteBox = new TextBox { Location = new Point(ix + 248, 176), Width = 232, PlaceholderText = "www.yourstore.lk" };
        _storeAddressBox = new TextBox { Location = new Point(ix, 214), Size = new Size(fw, 66), Multiline = true, ScrollBars = ScrollBars.Vertical, PlaceholderText = "Street address, City, Postal Code (multi-line supported)" };
        _footerMsgBox = new TextBox { Location = new Point(ix, 294), Size = new Size(fw, 54), Multiline = true, ScrollBars = ScrollBars.Vertical, PlaceholderText = "Thank you for shopping with us!" };
        _returnPolicyBox = new TextBox { Location = new Point(ix, 362), Size = new Size(fw, 54), Multiline = true, ScrollBars = ScrollBars.Vertical, PlaceholderText = "Exchange within 7 days with original receipt." };

        var saveBizBtn = XonitTheme.CreatePrimaryButton("Save Business Details", 48);
        saveBizBtn.Location = new Point(ix, 438);
        saveBizBtn.Size = new Size(216, 48);
        saveBizBtn.Click += async (_, _) => await SaveSettingsAsync();

        var previewBillBtn = XonitTheme.CreateSecondaryButton("Preview Sample Bill", 48);
        previewBillBtn.Location = new Point(ix + 228, 438);
        previewBillBtn.Size = new Size(160, 48);
        previewBillBtn.Click += async (_, _) => await PreviewSampleBillAsync();

        var testPrintTopBtn = XonitTheme.CreateSecondaryButton("Test Print", 48);
        testPrintTopBtn.Location = new Point(ix + 398, 438);
        testPrintTopBtn.Size = new Size(82, 48);
        testPrintTopBtn.Click += async (_, _) => await TestPrintAsync();

        var tipLbl = new Label
        {
            Text = "Tip: For thermal printers to print your uploaded logo & Sinhala/Tamil Unicode names, set Printer Target to:  win:Your Printer Name",
            Location = new Point(20, 502),
            Size = new Size(902, 28),
            ForeColor = XonitTheme.Primary,
            Font = XonitTheme.SmallBoldFont
        };

        businessCard.Controls.AddRange(new Control[]
        {
            logoCard,
            XonitTheme.CreateFieldLabel("BUSINESS NAME", lx, 28), _storeNameBox,
            XonitTheme.CreateFieldLabel("TAGLINE / SUBTITLE", lx, 66), _storeTaglineBox,
            XonitTheme.CreateFieldLabel("9-DIGIT TIN", lx, 104), _storeTinBox,
            XonitTheme.CreateFieldLabel("CODE", ix + 162, 104), _storeCodeBox,
            XonitTheme.CreateFieldLabel("BRN", ix + 320, 104), _storeBrnBox,
            XonitTheme.CreateFieldLabel("PHONE NUMBER(S)", lx, 142), _storePhoneBox,
            XonitTheme.CreateFieldLabel("EMAIL / WEBSITE", lx, 180), _storeEmailBox, _storeWebsiteBox,
            XonitTheme.CreateFieldLabel("BUSINESS ADDRESS", lx, 218), _storeAddressBox,
            XonitTheme.CreateFieldLabel("BILL FOOTER NOTE", lx, 298), _footerMsgBox,
            XonitTheme.CreateFieldLabel("RETURN POLICY", lx, 366), _returnPolicyBox,
            saveBizBtn, previewBillBtn, testPrintTopBtn,
            tipLbl
        });
        businessTab.Controls.Add(businessCard);

        // ============================================================
        // TAB 2: PRINTER & PAGE LAYOUT (Dedicated, Easy-to-Find!)
        // ============================================================
        var printerTab = new TabPage("Printer & Page Layout") { BackColor = XonitTheme.Background, Padding = new Padding(12), AutoScroll = true };
        var printerCard = XonitTheme.CreateCard(new Padding(20));
        printerCard.Location = new Point(12, 12);
        printerCard.Size = new Size(760, 320);

        _paperWidthCombo = new ComboBox { Location = new Point(175, 24), Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
        _paperWidthCombo.Items.AddRange(new object[] { "80mm", "58mm" });
        _paperWidthCombo.SelectedIndex = 0;

        var refreshHwBtn = XonitTheme.CreateSecondaryButton("Refresh Printers", 30);
        refreshHwBtn.Location = new Point(328, 21);
        refreshHwBtn.Width = 140;
        refreshHwBtn.Click += (_, _) => PopulateHardwarePickers();

        _printerCombo = new ComboBox { Location = new Point(175, 66), Width = 440, DropDownStyle = ComboBoxStyle.DropDown };

        var pageLayoutBtn = XonitTheme.CreatePrimaryButton("Adjust Margins, Paper Size & Printable Area...", 42);
        pageLayoutBtn.Location = new Point(175, 114);
        pageLayoutBtn.Width = 440;
        pageLayoutBtn.Click += async (_, _) => await OpenPrinterLayoutDialogAsync();

        var printerHint = new Label
        {
            Text = "Tip: Select 'win:<Printer Name>' for uploaded store logo, Sinhala/Tamil Unicode receipts, and full margin control.\nUse 'Adjust Margins, Paper Size & Printable Area...' to configure Top/Bottom/Left/Right margins, A4/80mm/58mm/Custom paper, font scale, offset X, bottom feed, copies, and orientation.",
            Location = new Point(24, 174),
            Size = new Size(700, 56),
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont
        };

        var savePrinterBtn = XonitTheme.CreatePrimaryButton("Save Printer Settings", 44);
        savePrinterBtn.Location = new Point(24, 248);
        savePrinterBtn.Width = 210;
        savePrinterBtn.Click += async (_, _) => await SaveSettingsAsync();

        var testPrintBtn = XonitTheme.CreateSecondaryButton("Test Print Sample Bill", 44);
        testPrintBtn.Location = new Point(246, 248);
        testPrintBtn.Width = 210;
        testPrintBtn.Click += async (_, _) => { await SaveSettingsAsync(showConfirm: false); await TestPrintAsync(); };

        printerCard.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("RECEIPT PAPER", 24, 28), _paperWidthCombo, refreshHwBtn,
            XonitTheme.CreateFieldLabel("PRINTER TARGET", 24, 70), _printerCombo,
            XonitTheme.CreateFieldLabel("PAGE LAYOUT", 24, 126), pageLayoutBtn,
            printerHint,
            savePrinterBtn, testPrintBtn
        });
        printerTab.Controls.Add(printerCard);

        // ============================================================
        // TAB 3: HARDWARE & DISPLAY
        // ============================================================
        var hardwareTab = new TabPage("Hardware & Display") { BackColor = XonitTheme.Background, Padding = new Padding(12), AutoScroll = true };
        var hardwareCard = XonitTheme.CreateCard(new Padding(20));
        hardwareCard.Location = new Point(12, 12);
        hardwareCard.Size = new Size(760, 344);

        _scalePortCombo = new ComboBox { Location = new Point(175, 24), Width = 200, DropDownStyle = ComboBoxStyle.DropDown };
        var refreshPortsBtn = XonitTheme.CreateSecondaryButton("Refresh Ports", 30);
        refreshPortsBtn.Location = new Point(388, 21);
        refreshPortsBtn.Width = 130;
        refreshPortsBtn.Click += (_, _) => PopulateHardwarePickers();

        _drawerTargetCombo = new ComboBox { Location = new Point(175, 68), Width = 344, DropDownStyle = ComboBoxStyle.DropDown };
        var testDrawerBtn = XonitTheme.CreateSecondaryButton("Test Drawer", 30);
        testDrawerBtn.Location = new Point(530, 65);
        testDrawerBtn.Width = 110;
        testDrawerBtn.Click += async (_, _) => await TestCashDrawerAsync();

        _autoOpenDisplayCheck = new CheckBox
        {
            Text = "Auto-open Customer Display window when POS opens",
            Location = new Point(175, 114),
            AutoSize = true,
            Font = XonitTheme.BodyBoldFont,
            ForeColor = XonitTheme.DarkNavy
        };

        var barcodeApiBtn = XonitTheme.CreateSecondaryButton("Configure Barcode Lookup APIs...", 40);
        barcodeApiBtn.Location = new Point(175, 152);
        barcodeApiBtn.Width = 280;
        barcodeApiBtn.Click += async (_, _) => await OpenBarcodeApiSettingsDialogAsync();

        _cardFeeBox = new NumericUpDown
        {
            Location = new Point(175, 204),
            Width = 110,
            Minimum = 0m,
            Maximum = 20m,
            DecimalPlaces = 2,
            Increment = 0.25m,
            Value = 0m
        };
        var cardFeeHint = new Label
        {
            Text = "% added automatically when paying by Card (0 = no fee)",
            Location = new Point(296, 207),
            AutoSize = true,
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont
        };

        var hwHint = new Label
        {
            Text = "Drawer Target uses a raw port (e.g. COM3 or \\\\.\\USB001). Leave blank to share the Printer Target.\nBarcode APIs configure optional non-food (UPCitemdb), books (Open Library), and Verified by GS1 lookups.",
            Location = new Point(24, 246),
            Size = new Size(700, 38),
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont
        };

        var saveHwBtn = XonitTheme.CreatePrimaryButton("Save Hardware Settings", 42);
        saveHwBtn.Location = new Point(24, 290);
        saveHwBtn.Width = 210;
        saveHwBtn.Click += async (_, _) => await SaveSettingsAsync();

        hardwareCard.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("SCALE COM PORT", 24, 28), _scalePortCombo, refreshPortsBtn,
            XonitTheme.CreateFieldLabel("DRAWER TARGET", 24, 72), _drawerTargetCombo, testDrawerBtn,
            _autoOpenDisplayCheck,
            XonitTheme.CreateFieldLabel("BARCODE APIS", 24, 162), barcodeApiBtn,
            XonitTheme.CreateFieldLabel("CARD FEE / INTEREST", 24, 207), _cardFeeBox, cardFeeHint,
            hwHint,
            saveHwBtn
        });
        hardwareTab.Controls.Add(hardwareCard);

        // ============================================================
        // TAB 4: BACKUPS & GOOGLE DRIVE
        // ============================================================
        var backupsTab = new TabPage("Backups & Google Drive") { BackColor = XonitTheme.Background, Padding = new Padding(12), AutoScroll = true };
        var backupsCard = XonitTheme.CreateCard(new Padding(20));
        backupsCard.Location = new Point(12, 12);
        backupsCard.Size = new Size(920, 310);

        _backupDirBox = new TextBox { Location = new Point(185, 24), Width = 540 };
        var browseBtn = XonitTheme.CreateSecondaryButton("Browse...", 30);
        browseBtn.Location = new Point(736, 21);
        browseBtn.Width = 104;
        browseBtn.Click += (_, _) =>
        {
            using var folder = new FolderBrowserDialog { Description = "Select Backup Folder (or USB drive)" };
            if (folder.ShowDialog(this) == DialogResult.OK) _backupDirBox.Text = folder.SelectedPath;
        };

        _autoDailyBackupCheck = new CheckBox
        {
            Text = "Auto-Backup Daily (runs on startup + every day automatically, keeps 30 days)",
            Location = new Point(24, 68),
            AutoSize = true,
            Checked = true,
            Font = XonitTheme.BodyBoldFont,
            ForeColor = XonitTheme.DarkNavy
        };

        _dailyBackupPathBox = new TextBox
        {
            Location = new Point(185, 108),
            Width = 540,
            ReadOnly = true,
            BackColor = XonitTheme.SurfaceMuted,
            Font = XonitTheme.MonoFont,
            Text = _services.Paths.DailyBackupsDirectory
        };

        var openDailyDirBtn = XonitTheme.CreateSecondaryButton("Open Folder", 30);
        openDailyDirBtn.Location = new Point(736, 105);
        openDailyDirBtn.Width = 100;
        openDailyDirBtn.Click += (_, _) => OpenBackupFolder(_services.Paths.DailyBackupsDirectory);

        var runDailyNowBtn = XonitTheme.CreateSecondaryButton("Run Daily", 30);
        runDailyNowBtn.Location = new Point(842, 105);
        runDailyNowBtn.Width = 68;
        runDailyNowBtn.Click += async (_, _) =>
        {
            var rec = await _services.EnsureDailyBackupAsync(force: true);
            if (rec is not null)
            {
                MessageBox.Show($"Daily backup created ({rec.IntegrityStatus}):\n{rec.FilePath}", "Daily Backup Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                await RefreshBackupHistoryAsync();
            }
            else
            {
                MessageBox.Show("Daily backup failed. Check Logs folder for details.", "Backup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        _lastBackupInfoLabel = new Label
        {
            Text = "Last backup: checking...",
            Location = new Point(24, 150),
            Size = new Size(880, 22),
            ForeColor = XonitTheme.SuccessText,
            Font = XonitTheme.SmallBoldFont
        };

        var saveBackupSettingsBtn = XonitTheme.CreatePrimaryButton("Save Backup Folder", 44);
        saveBackupSettingsBtn.Location = new Point(24, 190);
        saveBackupSettingsBtn.Width = 180;
        saveBackupSettingsBtn.Click += async (_, _) => await SaveSettingsAsync();

        var backupBtn = XonitTheme.CreateSecondaryButton("Manual Backup Now", 44);
        backupBtn.Location = new Point(214, 190);
        backupBtn.Width = 172;
        backupBtn.Click += async (_, _) => await CreateBackupAsync();

        var encBackupBtn = XonitTheme.CreateSecondaryButton("Encrypted Backup", 44);
        encBackupBtn.Location = new Point(396, 190);
        encBackupBtn.Width = 164;
        encBackupBtn.Click += async (_, _) => await CreateEncryptedBackupAsync();

        var restoreBtn = XonitTheme.CreateDangerButton("Restore Backup", 44);
        restoreBtn.Location = new Point(570, 190);
        restoreBtn.Width = 152;
        restoreBtn.Click += async (_, _) => await RestoreBackupAsync();

        var gdriveBtn = XonitTheme.CreatePrimaryButton("Google Drive Cloud Backup & Restore...", 44);
        gdriveBtn.Location = new Point(24, 248);
        gdriveBtn.Width = 310;
        gdriveBtn.Click += async (_, _) => await OpenGoogleDriveBackupDialogAsync();

        backupsCard.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("MIRROR / MANUAL DIR", 24, 28), _backupDirBox, browseBtn,
            _autoDailyBackupCheck,
            XonitTheme.CreateFieldLabel("DAILY BACKUP FOLDER", 24, 112), _dailyBackupPathBox, openDailyDirBtn, runDailyNowBtn,
            _lastBackupInfoLabel,
            saveBackupSettingsBtn, backupBtn, encBackupBtn, restoreBtn,
            gdriveBtn
        });
        backupsTab.Controls.Add(backupsCard);

        // ============================================================
        // TAB 5: LICENSE, SECURITY & UPDATES
        // ============================================================
        var licenseTab = new TabPage("License & Updates") { BackColor = XonitTheme.Background, Padding = new Padding(12), AutoScroll = true };
        var licenseCard = XonitTheme.CreateCard(new Padding(20));
        licenseCard.Location = new Point(12, 12);
        licenseCard.Size = new Size(760, 290);

        _installIdLabel = new Label { Text = "Loading...", Font = XonitTheme.MonoFont, ForeColor = XonitTheme.DarkNavy, Location = new Point(24, 46), AutoSize = true };
        _licenseStatusLabel = new Label
        {
            Text = "Checking license...",
            Font = XonitTheme.BodyBoldFont,
            ForeColor = XonitTheme.TextSecondary,
            Location = new Point(24, 74),
            Size = new Size(700, 26)
        };

        var licenseBtn = XonitTheme.CreatePrimaryButton("Activate / Enter License", 42);
        licenseBtn.Location = new Point(24, 114);
        licenseBtn.Width = 220;
        licenseBtn.Click += async (_, _) => await ActivateLicenseAsync();

        var changePwdBtn = XonitTheme.CreateSecondaryButton("Change Password", 42);
        changePwdBtn.Location = new Point(256, 114);
        changePwdBtn.Width = 180;
        changePwdBtn.Click += async (_, _) => await OpenChangePasswordDialogAsync();

        var checkUpdateBtn = XonitTheme.CreatePrimaryButton("Check for Updates", 44);
        checkUpdateBtn.Location = new Point(24, 212);
        checkUpdateBtn.Width = 200;
        checkUpdateBtn.Click += async (_, _) => await CheckForUpdatesAsync();

        var channelCombo = new ComboBox
        {
            Location = new Point(238, 222),
            Width = 100,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        channelCombo.Items.AddRange(new object[] { "stable", "beta" });
        channelCombo.SelectedIndex = 0;
        channelCombo.SelectedIndexChanged += async (_, _) =>
        {
            if (channelCombo.SelectedItem is string ch)
                await _services.Settings.SetValueAsync("update.channel", ch);
        };
        _ = Task.Run(async () =>
        {
            var saved = await _services.Settings.GetValueAsync("update.channel") ?? "stable";
            if (!IsDisposed && IsHandleCreated)
                BeginInvoke(() => channelCombo.SelectedItem = saved == "beta" ? "beta" : "stable");
        });

        var updateHistBtn = XonitTheme.CreateSecondaryButton("Update History", 44);
        updateHistBtn.Location = new Point(352, 212);
        updateHistBtn.Width = 150;
        updateHistBtn.Click += async (_, _) => await OpenUpdateHistoryDialogAsync();

        licenseCard.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("DEVICE CODE (LIFETIME LICENSE)", 24, 22), _installIdLabel,
            _licenseStatusLabel,
            licenseBtn, changePwdBtn,
            XonitTheme.CreateFieldLabel($"SOFTWARE UPDATES (INSTALLED: v{XonitTheme.AppVersion})", 24, 186),
            checkUpdateBtn, channelCombo, updateHistBtn
        });
        licenseTab.Controls.Add(licenseCard);

        PopulateHardwarePickers();

        // ============================================================
        // TAB 6: BACKUP HISTORY
        // ============================================================
        var historyTab = new TabPage("Backup History") { BackColor = XonitTheme.Background, Padding = new Padding(8) };
        var historyHeader = XonitTheme.CreateCard(new Padding(12));
        historyHeader.Dock = DockStyle.Top;
        historyHeader.Height = 56;
        var locLbl = new Label
        {
            Text = $"Daily Auto-Backup Folder:  {_services.Paths.DailyBackupsDirectory}",
            Dock = DockStyle.Fill,
            Font = XonitTheme.MonoFont,
            ForeColor = XonitTheme.DarkNavy,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var openHistBtn = XonitTheme.CreateSecondaryButton("Open Daily Folder", 34);
        openHistBtn.Dock = DockStyle.Right;
        openHistBtn.Width = 152;
        openHistBtn.Click += (_, _) => OpenBackupFolder(_services.Paths.DailyBackupsDirectory);
        var openManualBtn = XonitTheme.CreateSecondaryButton("Open Manual Folder", 34);
        openManualBtn.Dock = DockStyle.Right;
        openManualBtn.Width = 160;
        openManualBtn.Click += (_, _) => OpenBackupFolder(_services.Paths.ManualBackupsDirectory);
        historyHeader.Controls.Add(locLbl);
        historyHeader.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        historyHeader.Controls.Add(openManualBtn);
        historyHeader.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        historyHeader.Controls.Add(openHistBtn);

        var gridCard = XonitTheme.CreateCard(new Padding(1));
        gridCard.Dock = DockStyle.Fill;
        _backupGrid = XonitTheme.CreateStyledGrid();
        _backupGrid.Columns.Add("Type", "TYPE");
        _backupGrid.Columns.Add("File", "BACKUP FILE");
        _backupGrid.Columns.Add("Size", "SIZE (BYTES)");
        _backupGrid.Columns.Add("Integrity", "INTEGRITY");
        _backupGrid.Columns.Add("Created", "CREATED (LOCAL)");
        gridCard.Controls.Add(_backupGrid);
        historyTab.Controls.Add(gridCard);
        historyTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        historyTab.Controls.Add(historyHeader);

        var stickerTab = new TabPage("Sticker & Barcode Printer") { BackColor = XonitTheme.Background, Padding = new Padding(8), AutoScroll = true };
        stickerTab.Controls.Add(new StickerPrinterSettingsPanel(_services));

        tabs.TabPages.AddRange(new[] { businessTab, printerTab, stickerTab, hardwareTab, backupsTab, licenseTab, historyTab });
        Controls.Add(tabs);

        Load += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var profile = await _services.GetStoreProfileAsync();
        _storeNameBox.Text = profile.StoreName;
        _storeTaglineBox.Text = profile.Tagline ?? string.Empty;
        _storeTinBox.Text = profile.Tin ?? string.Empty;
        _storeCodeBox.Text = await _services.Settings.GetValueAsync("store.code") ?? "XONT";
        _storeBrnBox.Text = profile.RegistrationNo ?? string.Empty;
        _storePhoneBox.Text = profile.Phone ?? string.Empty;
        _storeEmailBox.Text = profile.Email ?? string.Empty;
        _storeWebsiteBox.Text = profile.Website ?? string.Empty;
        _storeAddressBox.Text = profile.Address ?? string.Empty;
        _footerMsgBox.Text = profile.FooterMessage;
        _returnPolicyBox.Text = profile.ReturnPolicy ?? string.Empty;
        _uploadedLogoPath = profile.LogoPath;
        RefreshLogoPreview();

        _paperWidthCombo.SelectedItem = profile.PaperWidth == PaperWidth.Mm58 ? "58mm" : "80mm";
        _printerCombo.Text = await _services.Settings.GetValueAsync("printer.target") ?? string.Empty;
        _scalePortCombo.Text = await _services.Settings.GetValueAsync("scale.port") ?? "COM3";
        _drawerTargetCombo.Text = await _services.Settings.GetValueAsync("drawer.target") ?? string.Empty;
        _autoOpenDisplayCheck.Checked = string.Equals(await _services.Settings.GetValueAsync("display.auto_open"), "true", StringComparison.OrdinalIgnoreCase);
        _cardFeeBox.Value = await _services.GetCardSurchargePercentAsync();
        _backupDirBox.Text = await _services.Settings.GetValueAsync("backup.directory") ?? _services.Paths.ManualBackupsDirectory;
        _autoDailyBackupCheck.Checked = await _services.IsAutoDailyBackupEnabledAsync();
        _dailyBackupPathBox.Text = _services.Paths.DailyBackupsDirectory;
        _installIdLabel.Text = await _services.GetOrCreateInstallationIdAsync();
        await RefreshLicenseStatusAsync();
        await RefreshBackupHistoryAsync();
    }

    private void PopulateHardwarePickers()
    {
        var curPrinter = _printerCombo.Text;
        var curScale = _scalePortCombo.Text;
        var curDrawer = _drawerTargetCombo.Text;

        _printerCombo.Items.Clear();
        try
        {
            foreach (string name in PrinterSettings.InstalledPrinters)
                _printerCombo.Items.Add($"win:{name}");
        }
        catch { }
        _printerCombo.Items.Add(@"\\.\USB001");
        _printerCombo.Text = curPrinter;

        string[] ports;
        try { ports = RetailPOS.Infrastructure.Hardware.SerialWeighingScale.GetAvailablePorts().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray(); }
        catch { ports = Array.Empty<string>(); }

        _scalePortCombo.Items.Clear();
        foreach (var p in ports) _scalePortCombo.Items.Add(p);
        if (_scalePortCombo.Items.Count == 0) _scalePortCombo.Items.AddRange(new object[] { "COM1", "COM2", "COM3", "COM4" });
        _scalePortCombo.Text = curScale;

        _drawerTargetCombo.Items.Clear();
        _drawerTargetCombo.Items.Add(string.Empty);
        foreach (var p in ports) _drawerTargetCombo.Items.Add(p);
        _drawerTargetCombo.Items.Add(@"\\.\USB001");
        _drawerTargetCombo.Text = curDrawer;
    }

    private async Task TestCashDrawerAsync()
    {
        var target = _drawerTargetCombo.Text.Trim();
        if (string.IsNullOrWhiteSpace(target))
            target = _printerCombo.Text.Trim();

        if (string.IsNullOrWhiteSpace(target))
        {
            MessageBox.Show("Select or enter a Cash Drawer Target (or Printer Target) first.", "Test Drawer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (target.StartsWith("win:", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(
                "Cash drawer kick sends raw ESC/POS bytes (1B 70 00 19 FA).\n\nFor 'win:' GDI printers, specify a raw port in Drawer Target (e.g. COM3 or \\\\.\\USB001), or enable 'Open drawer on print' in your Windows printer driver preferences.",
                "Drawer Target Notice", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            await new EscPosCashDrawer(target).OpenDrawerAsync();
            MessageBox.Show($"Kick pulse sent to '{target}'.", "Test Drawer", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Drawer test failed: {ex.Message}", "Test Drawer Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RefreshLogoPreview()
    {
        _logoPreview.Image?.Dispose();
        _logoPreview.Image = null;

        if (!string.IsNullOrWhiteSpace(_uploadedLogoPath) && File.Exists(_uploadedLogoPath))
        {
            try
            {
                _logoPreview.Image = RetailPOS.Desktop.Hardware.WindowsUnicodeReceiptPrinter.LoadImageWithoutLock(_uploadedLogoPath);
                _logoPathLabel.Text = $"Uploaded:\n{Path.GetFileName(_uploadedLogoPath)}";
                return;
            }
            catch { }
        }

        _logoPreview.Image = XonitTheme.AppLogo is null ? null : new Bitmap(XonitTheme.AppLogo);
        _logoPathLabel.Text = "Using default XONIT logo\nClick Upload Logo to customize";
    }

    private async Task UploadLogoAsync()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Select Business Logo Image",
            Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            Directory.CreateDirectory(_services.Paths.ConfigDirectory);
            var ext = Path.GetExtension(ofd.FileName).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".bmp")) ext = ".png";
            var dest = Path.Combine(_services.Paths.ConfigDirectory, $"store_logo{ext}");

            // Remove any prior store_logo.* files with other extensions
            foreach (var old in Directory.EnumerateFiles(_services.Paths.ConfigDirectory, "store_logo.*"))
            {
                if (!string.Equals(old, dest, StringComparison.OrdinalIgnoreCase))
                    try { File.Delete(old); } catch { }
            }

            File.Copy(ofd.FileName, dest, overwrite: true);
            _uploadedLogoPath = dest;
            await _services.Settings.SetValueAsync("store.logo_path", dest);
            await _services.RefreshCheckoutServiceAsync();
            RefreshLogoPreview();
            MessageBox.Show("Business logo uploaded and saved for all printed & previewed bills.", "Logo Updated", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to upload logo: {ex.Message}", "Logo Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task RemoveLogoAsync()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_uploadedLogoPath) && File.Exists(_uploadedLogoPath))
                File.Delete(_uploadedLogoPath);
            _uploadedLogoPath = null;
            await _services.Settings.SetValueAsync("store.logo_path", string.Empty);
            await _services.RefreshCheckoutServiceAsync();
            RefreshLogoPreview();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not remove logo: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task RefreshLicenseStatusAsync()
    {
        var status = await _services.GetLicenseStatusAsync();
        _licenseStatusLabel.Text = status.Summary;
        _licenseStatusLabel.ForeColor = status.IsVerified
            ? XonitTheme.Success
            : (status.IsActivated ? XonitTheme.Warning : XonitTheme.TextSecondary);
    }

    private async Task SaveSettingsAsync(bool showConfirm = true)
    {
        var tin = _storeTinBox.Text.Trim();
        if (!string.IsNullOrEmpty(tin) && !TaxCalculator.IsValidSriLankaTin(tin))
        {
            MessageBox.Show("Store TIN must be exactly 9 numeric digits (or leave blank).", "Invalid TIN", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        await _services.Settings.SetValueAsync("store.name", _storeNameBox.Text.Trim());
        await _services.Settings.SetValueAsync("store.tagline", _storeTaglineBox.Text.Trim());
        await _services.Settings.SetValueAsync("store.tin", tin);
        await _services.Settings.SetValueAsync("store.code", string.IsNullOrWhiteSpace(_storeCodeBox.Text) ? "XONT" : _storeCodeBox.Text.Trim().ToUpperInvariant());
        await _services.Settings.SetValueAsync("store.brn", _storeBrnBox.Text.Trim());
        await _services.Settings.SetValueAsync("store.phone", _storePhoneBox.Text.Trim());
        await _services.Settings.SetValueAsync("store.email", _storeEmailBox.Text.Trim());
        await _services.Settings.SetValueAsync("store.website", _storeWebsiteBox.Text.Trim());
        await _services.Settings.SetValueAsync("store.address", _storeAddressBox.Text.Trim());
        await _services.Settings.SetValueAsync("store.footer_message", _footerMsgBox.Text.Trim());
        await _services.Settings.SetValueAsync("store.return_policy", _returnPolicyBox.Text.Trim());
        await _services.Settings.SetValueAsync("printer.width", _paperWidthCombo.SelectedItem?.ToString() ?? "80mm");
        await _services.Settings.SetValueAsync("printer.target", _printerCombo.Text.Trim());
        await _services.Settings.SetValueAsync("scale.port", _scalePortCombo.Text.Trim());
        await _services.Settings.SetValueAsync("drawer.target", _drawerTargetCombo.Text.Trim());
        await _services.Settings.SetValueAsync("display.auto_open", _autoOpenDisplayCheck.Checked ? "true" : "false");
        await _services.SetCardSurchargePercentAsync(_cardFeeBox.Value);
        await _services.Settings.SetValueAsync("backup.directory", _backupDirBox.Text.Trim());
        await _services.Settings.SetValueAsync("backup.auto_daily_enabled", _autoDailyBackupCheck.Checked ? "true" : "false");
        await _services.RefreshCheckoutServiceAsync();
        if (showConfirm)
            MessageBox.Show("Business details, bill template, and settings saved.", "Settings Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task PreviewSampleBillAsync()
    {
        await SaveSettingsAsync(showConfirm: false);
        var sample = await _services.BuildSampleReceiptAsync(_currentUser.DisplayName);
        using var dlg = new ReceiptPreviewDialog(sample, _services);
        dlg.ShowDialog(this);
    }

    private async Task TestPrintAsync()
    {
        try
        {
            await SaveSettingsAsync(showConfirm: false);
            var printer = await _services.CreateReceiptPrinterAsync();
            if (printer is null)
            {
                MessageBox.Show("Enter a Printer Target in the Hardware tab first (use 'win:Printer Name' for logo & Unicode printing).", "Test Print", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var sample = await _services.BuildSampleReceiptAsync(_currentUser.DisplayName);
            await printer.PrintReceiptAsync(sample);
            MessageBox.Show("Comprehensive sample bill sent to printer.", "Test Print", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

    private async Task OpenPrinterLayoutDialogAsync()
    {
        var cur = await _services.LoadPrinterPrintSettingsAsync();
        var sampleReceipt = await _services.BuildSampleReceiptAsync(_currentUser.DisplayName);
        var fallbackLogo = Path.Combine(AppContext.BaseDirectory, "Assets", "xonit_logo.png");
        if (!File.Exists(fallbackLogo)) fallbackLogo = null;

        using var dlg = XonitTheme.CreateModalDialog("Printer Paper, Margins & Layout — Live Preview", 990, 504);

        var presetCombo = new ComboBox { Location = new Point(195, 22), Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
        presetCombo.Items.AddRange(new object[]
        {
            PrinterPrintSettings.Preset80mm,
            PrinterPrintSettings.Preset58mm,
            PrinterPrintSettings.PresetA4,
            PrinterPrintSettings.PresetLetter,
            PrinterPrintSettings.PresetCustom
        });
        presetCombo.SelectedItem = presetCombo.Items.Contains(cur.PaperPreset) ? cur.PaperPreset : PrinterPrintSettings.PresetCustom;

        NumericUpDown Num(int x, int y, decimal min, decimal max, decimal inc, int dec, decimal val, int w = 110) => new()
        {
            Location = new Point(x, y),
            Width = w,
            Minimum = min,
            Maximum = max,
            Increment = inc,
            DecimalPlaces = dec,
            Value = Math.Clamp(val, min, max)
        };

        var paperW = Num(195, 62, 30m, 420m, 1m, 1, cur.PaperWidthMm);
        var paperH = Num(420, 62, 0m, 1000m, 5m, 1, cur.PaperHeightMm);
        var autoHeightChk = new CheckBox { Text = "Auto-height (thermal roll)", Location = new Point(195, 96), AutoSize = true, Checked = cur.AutoHeight, Font = XonitTheme.SmallBoldFont };

        var mTop = Num(195, 134, 0m, 100m, 0.5m, 1, cur.MarginTopMm);
        var mBottom = Num(420, 134, 0m, 100m, 0.5m, 1, cur.MarginBottomMm);
        var mLeft = Num(195, 172, 0m, 100m, 0.5m, 1, cur.MarginLeftMm);
        var mRight = Num(420, 172, 0m, 100m, 0.5m, 1, cur.MarginRightMm);

        var printableW = Num(195, 214, 0m, 400m, 1m, 1, cur.PrintableWidthMm);
        var offsetX = Num(420, 214, -50m, 50m, 0.5m, 1, cur.OffsetXMm);

        var bottomFeed = Num(195, 254, 0m, 80m, 1m, 1, cur.BottomFeedMm);
        var fontScale = Num(420, 254, 70m, 150m, 5m, 0, Math.Round(cur.FontScale * 100m));

        var lineSpacing = Num(195, 294, 0.9m, 1.6m, 0.05m, 2, cur.LineSpacing);
        var copies = Num(420, 294, 1m, 5m, 1m, 0, cur.Copies);

        var landscapeChk = new CheckBox { Text = "Landscape orientation", Location = new Point(195, 332), AutoSize = true, Checked = cur.Landscape, Font = XonitTheme.BodyBoldFont };

        var summaryLbl = new Label
        {
            Location = new Point(22, 368),
            Size = new Size(516, 36),
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont
        };

        // Right-side Live Preview Panel
        var previewLabel = XonitTheme.CreateFieldLabel("LIVE RECEIPT PREVIEW (paper & margins)", 558, 22);
        var previewScroll = new Panel
        {
            Location = new Point(558, 44),
            Size = new Size(410, 414),
            AutoScroll = true,
            BackColor = Color.FromArgb(228, 228, 231),
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(12)
        };
        var previewPic = new PictureBox
        {
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Location = new Point(14, 12)
        };
        previewScroll.Controls.Add(previewPic);

        PrinterPrintSettings BuildCurrentSettings() => new()
        {
            PaperPreset = presetCombo.SelectedItem?.ToString() ?? PrinterPrintSettings.PresetCustom,
            PaperWidthMm = paperW.Value,
            PaperHeightMm = autoHeightChk.Checked ? 0m : paperH.Value,
            AutoHeight = autoHeightChk.Checked,
            MarginTopMm = mTop.Value,
            MarginBottomMm = mBottom.Value,
            MarginLeftMm = mLeft.Value,
            MarginRightMm = mRight.Value,
            PrintableWidthMm = printableW.Value,
            OffsetXMm = offsetX.Value,
            BottomFeedMm = bottomFeed.Value,
            FontScale = fontScale.Value / 100m,
            LineSpacing = lineSpacing.Value,
            Copies = (int)copies.Value,
            Landscape = landscapeChk.Checked
        };

        void RefreshPreview()
        {
            var s = BuildCurrentSettings();
            var avail = Math.Max(20m, s.PaperWidthMm - s.MarginLeftMm - s.MarginRightMm);
            var eff = s.PrintableWidthMm > 0 ? Math.Min(s.PrintableWidthMm, avail) : avail;
            summaryLbl.Text = $"Effective printable width: {eff:0.#} mm  (Paper {s.PaperWidthMm:0.#} mm − L {s.MarginLeftMm:0.#} − R {s.MarginRightMm:0.#})\nSet Printable Width = 0 for automatic full-width fit. Changes apply to Bills, Reprints, and Day Summaries.";
            paperH.Enabled = !autoHeightChk.Checked;

            try
            {
                var previewPx = s.PaperWidthMm <= 62m ? 290 : 368;
                sampleReceipt.PaperWidth = s.PaperWidthMm <= 62m ? PaperWidth.Mm58 : PaperWidth.Mm80;
                var bmp = RetailPOS.Desktop.Hardware.WindowsUnicodeReceiptPrinter.RenderPreviewBitmap(
                    sampleReceipt,
                    previewPx,
                    fallbackLogo,
                    s);

                // Overlay subtle dashed printable-area guide lines so margin adjustments are crystal clear
                using (var g = Graphics.FromImage(bmp))
                using (var guidePen = new Pen(Color.FromArgb(120, 37, 99, 235), 1f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
                {
                    var pxPerMm = previewPx / (float)Math.Max(30m, s.PaperWidthMm);
                    var xL = Math.Max(0f, (float)s.MarginLeftMm * pxPerMm + (float)s.OffsetXMm * pxPerMm);
                    var xR = Math.Min(bmp.Width - 1f, xL + (float)eff * pxPerMm);
                    var yT = Math.Max(0f, (float)s.MarginTopMm * pxPerMm);
                    var yB = Math.Max(yT + 20f, bmp.Height - (float)(s.MarginBottomMm + s.BottomFeedMm) * pxPerMm);
                    g.DrawRectangle(guidePen, xL, yT, Math.Max(10f, xR - xL), Math.Max(20f, yB - yT));
                }

                var old = previewPic.Image;
                previewPic.Image = bmp;
                previewPic.Size = bmp.Size;
                previewPic.Location = new Point(Math.Max(8, (previewScroll.ClientSize.Width - bmp.Width - 18) / 2), 12);
                old?.Dispose();
            }
            catch { }
        }

        presetCombo.SelectedIndexChanged += (_, _) =>
        {
            var p = presetCombo.SelectedItem?.ToString() ?? PrinterPrintSettings.PresetCustom;
            if (p != PrinterPrintSettings.PresetCustom)
            {
                var (w, h, auto) = PrinterPrintSettings.GetPresetDimensions(p);
                paperW.Value = w;
                paperH.Value = h;
                autoHeightChk.Checked = auto;
            }
            RefreshPreview();
        };
        autoHeightChk.CheckedChanged += (_, _) => RefreshPreview();
        landscapeChk.CheckedChanged += (_, _) => RefreshPreview();
        foreach (var num in new[] { paperW, paperH, mTop, mBottom, mLeft, mRight, printableW, offsetX, bottomFeed, fontScale, lineSpacing, copies })
            num.ValueChanged += (_, _) => RefreshPreview();

        RefreshPreview();

        var resetBtn = XonitTheme.CreateSecondaryButton("Reset Defaults", 40);
        resetBtn.Location = new Point(22, 418);
        resetBtn.Width = 140;
        resetBtn.Click += (_, _) =>
        {
            var def = PrinterPrintSettings.DefaultFor(_paperWidthCombo.SelectedItem?.ToString() == "58mm" ? PaperWidth.Mm58 : PaperWidth.Mm80);
            presetCombo.SelectedItem = def.PaperPreset;
            paperW.Value = def.PaperWidthMm;
            paperH.Value = def.PaperHeightMm;
            autoHeightChk.Checked = def.AutoHeight;
            mTop.Value = def.MarginTopMm;
            mBottom.Value = def.MarginBottomMm;
            mLeft.Value = def.MarginLeftMm;
            mRight.Value = def.MarginRightMm;
            printableW.Value = def.PrintableWidthMm;
            offsetX.Value = def.OffsetXMm;
            bottomFeed.Value = def.BottomFeedMm;
            fontScale.Value = def.FontScale * 100m;
            lineSpacing.Value = def.LineSpacing;
            copies.Value = def.Copies;
            landscapeChk.Checked = def.Landscape;
            RefreshPreview();
        };

        var saveBtn = XonitTheme.CreatePrimaryButton("Save Layout", 40);
        saveBtn.Location = new Point(176, 418);
        saveBtn.Width = 220;
        saveBtn.Click += async (_, _) =>
        {
            var updated = BuildCurrentSettings();
            await _services.SavePrinterPrintSettingsAsync(updated);
            _paperWidthCombo.SelectedItem = updated.PaperWidthMm <= 62m ? "58mm" : "80mm";
            await _services.RefreshCheckoutServiceAsync();
            MessageBox.Show("Printer page layout, margins, and printable area saved.", "Printer Layout Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };

        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 40);
        cancelBtn.Location = new Point(408, 418);
        cancelBtn.Width = 130;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("PAPER PRESET", 22, 26), presetCombo,
            XonitTheme.CreateFieldLabel("PAPER WIDTH (mm)", 22, 66), paperW,
            XonitTheme.CreateFieldLabel("HEIGHT (mm)", 320, 66), paperH,
            autoHeightChk,
            XonitTheme.CreateFieldLabel("TOP MARGIN (mm)", 22, 138), mTop,
            XonitTheme.CreateFieldLabel("BOTTOM (mm)", 320, 138), mBottom,
            XonitTheme.CreateFieldLabel("LEFT MARGIN (mm)", 22, 176), mLeft,
            XonitTheme.CreateFieldLabel("RIGHT (mm)", 320, 176), mRight,
            XonitTheme.CreateFieldLabel("PRINTABLE WIDTH (mm)", 22, 218), printableW,
            XonitTheme.CreateFieldLabel("OFFSET X (mm)", 320, 218), offsetX,
            XonitTheme.CreateFieldLabel("BOTTOM FEED (mm)", 22, 258), bottomFeed,
            XonitTheme.CreateFieldLabel("FONT SCALE (%)", 320, 258), fontScale,
            XonitTheme.CreateFieldLabel("LINE SPACING", 22, 298), lineSpacing,
            XonitTheme.CreateFieldLabel("COPIES", 320, 298), copies,
            landscapeChk,
            summaryLbl,
            resetBtn, saveBtn, cancelBtn,
            previewLabel, previewScroll
        });
        dlg.Disposed += (_, _) => previewPic.Image?.Dispose();
        dlg.ShowDialog(this);
    }

    private async Task OpenBarcodeApiSettingsDialogAsync()
    {
        var gs1Url = await _services.Settings.GetValueAsync("barcode.gs1_endpoint") ?? string.Empty;
        var gs1Key = await _services.Settings.GetValueAsync("barcode.gs1_api_key") ?? string.Empty;
        var upcEnabled = !string.Equals(await _services.Settings.GetValueAsync("barcode.upcitemdb_enabled"), "false", StringComparison.OrdinalIgnoreCase);
        var upcKey = await _services.Settings.GetValueAsync("barcode.upcitemdb_api_key") ?? string.Empty;
        var isbnEnabled = !string.Equals(await _services.Settings.GetValueAsync("barcode.openlibrary_enabled"), "false", StringComparison.OrdinalIgnoreCase);

        using var dlg = XonitTheme.CreateModalDialog("Barcode Lookup APIs (Non-Food & Books)", 500, 390);
        var upcCheck = new CheckBox { Text = "Enable UPCitemdb (non-food general retail; free ~100/day w/o key)", Location = new Point(22, 20), AutoSize = true, Checked = upcEnabled, Font = XonitTheme.BodyBoldFont };
        var upcKeyBox = new TextBox { Location = new Point(22, 68), Width = 452, Text = upcKey, PlaceholderText = "Optional paid user_key (leave blank for free trial tier)", UseSystemPasswordChar = true };
        var isbnCheck = new CheckBox { Text = "Enable Open Library ISBN-13 (books 978 / 979 — free unlimited)", Location = new Point(22, 112), AutoSize = true, Checked = isbnEnabled, Font = XonitTheme.BodyBoldFont };
        var gs1UrlBox = new TextBox { Location = new Point(22, 174), Width = 452, Text = gs1Url, PlaceholderText = "e.g. https://grp.gs1.org/grp/v3.2/gtins (optional)" };
        var gs1KeyBox = new TextBox { Location = new Point(22, 232), Width = 452, Text = gs1Key, PlaceholderText = "Optional Verified by GS1 API Key", UseSystemPasswordChar = true };

        var noteLbl = new Label
        {
            Text = "Open Food / Products / Beauty / Pet Food Facts always run automatically.\nAll successful lookups are cached locally in SQLite for offline reuse.",
            Location = new Point(22, 268),
            Size = new Size(452, 36),
            ForeColor = XonitTheme.TextSecondary,
            Font = XonitTheme.SmallFont
        };

        var saveBtn = XonitTheme.CreatePrimaryButton("Save API Settings", 40);
        saveBtn.Location = new Point(22, 316);
        saveBtn.Width = 280;
        saveBtn.Click += async (_, _) =>
        {
            await _services.Settings.SetValueAsync("barcode.upcitemdb_enabled", upcCheck.Checked ? "true" : "false");
            await _services.Settings.SetValueAsync("barcode.upcitemdb_api_key", upcKeyBox.Text.Trim());
            await _services.Settings.SetValueAsync("barcode.openlibrary_enabled", isbnCheck.Checked ? "true" : "false");
            await _services.Settings.SetValueAsync("barcode.gs1_endpoint", gs1UrlBox.Text.Trim());
            await _services.Settings.SetValueAsync("barcode.gs1_api_key", gs1KeyBox.Text.Trim());
            await _services.RefreshBarcodeOrchestratorAsync();
            MessageBox.Show("Barcode lookup API providers updated.", "Barcode APIs", MessageBoxButtons.OK, MessageBoxIcon.Information);
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };
        var cancelBtn = XonitTheme.CreateSecondaryButton("Cancel", 40);
        cancelBtn.Location = new Point(314, 316);
        cancelBtn.Width = 160;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[]
        {
            upcCheck,
            XonitTheme.CreateFieldLabel("UPCITEMDB USER KEY (OPTIONAL)", 22, 48), upcKeyBox,
            isbnCheck,
            XonitTheme.CreateFieldLabel("VERIFIED BY GS1 ENDPOINT (OPTIONAL)", 22, 154), gs1UrlBox,
            XonitTheme.CreateFieldLabel("VERIFIED BY GS1 API KEY (OPTIONAL)", 22, 212), gs1KeyBox,
            noteLbl,
            saveBtn, cancelBtn
        });
        dlg.ShowDialog(this);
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
        using var dlg = new LicenseActivationForm(_services);
        if (dlg.ShowDialog(this) == DialogResult.OK)
            await RefreshLicenseStatusAsync();
    }

    private static void OpenBackupFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not open folder:\n{ex.Message}", "Open Folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task OpenGoogleDriveBackupDialogAsync()
    {
        var clientId = await _services.Settings.GetValueAsync("gdrive.client_id") ?? string.Empty;
        var rawClientSecret = await _services.Settings.GetValueAsync("gdrive.client_secret") ?? string.Empty;
        var rawRefreshToken = await _services.Settings.GetValueAsync("gdrive.refresh_token") ?? string.Empty;
        var folderId = await _services.Settings.GetValueAsync("gdrive.folder_id") ?? string.Empty;

        var clientSecret = _services.SecretProtector.Unprotect(rawClientSecret);
        var refreshToken = _services.SecretProtector.Unprotect(rawRefreshToken);

        var secretDecryptFailed = !string.IsNullOrEmpty(rawClientSecret) && string.IsNullOrEmpty(clientSecret);
        var tokenDecryptFailed = !string.IsNullOrEmpty(rawRefreshToken) && string.IsNullOrEmpty(refreshToken);
        if (secretDecryptFailed)
            await _services.Settings.SetValueAsync("gdrive.client_secret", string.Empty);
        if (tokenDecryptFailed || secretDecryptFailed)
        {
            refreshToken = string.Empty;
            await _services.Settings.SetValueAsync("gdrive.refresh_token", string.Empty);
        }

        using var dlg = XonitTheme.CreateModalDialog("Google Drive Cloud Backup & Restore", 680, 520);
        var statusLbl = new Label
        {
            Location = new Point(20, 14),
            Size = new Size(640, 22),
            Font = XonitTheme.BodyBoldFont,
            ForeColor = string.IsNullOrWhiteSpace(refreshToken) ? XonitTheme.Warning : XonitTheme.SuccessText,
            Text = (secretDecryptFailed || tokenDecryptFailed)
                ? "Status: Stored Google Drive credentials could not be decrypted. Please re-enter Client Secret and re-authenticate."
                : (string.IsNullOrWhiteSpace(refreshToken)
                    ? "Status: Not connected. Enter Google Desktop OAuth Client ID & Secret, then click Connect."
                    : "Status: Connected to Google Drive (folder: XONIT Retail POS Backups)")
        };

        var cidBox = new TextBox { Location = new Point(140, 46), Width = 340, Text = clientId, PlaceholderText = "xxxxx.apps.googleusercontent.com" };
        var csecBox = new TextBox { Location = new Point(140, 82), Width = 340, Text = clientSecret, UseSystemPasswordChar = true, PlaceholderText = "GOCSPX-..." };

        var connectBtn = XonitTheme.CreatePrimaryButton(string.IsNullOrWhiteSpace(refreshToken) ? "Connect Drive" : "Reconnect", 32);
        connectBtn.Location = new Point(494, 44);
        connectBtn.Width = 166;

        var disconnectBtn = XonitTheme.CreateSecondaryButton("Disconnect", 32);
        disconnectBtn.Location = new Point(494, 82);
        disconnectBtn.Width = 166;
        disconnectBtn.Enabled = !string.IsNullOrWhiteSpace(refreshToken);

        var gridHost = XonitTheme.CreateCard(new Padding(1));
        gridHost.Location = new Point(20, 128);
        gridHost.Size = new Size(640, 270);
        var grid = XonitTheme.CreateStyledGrid();
        grid.Columns.Add("Name", "BACKUP FILE");
        grid.Columns.Add("Size", "SIZE (KB)");
        grid.Columns.Add("Created", "UPLOADED (LOCAL)");
        gridHost.Controls.Add(grid);

        var cloudItems = new List<RetailPOS.Infrastructure.Backup.GoogleDriveBackupItem>();

        async Task<string> GetAccessTokenAsync()
        {
            var token = await _services.GoogleDrive.RefreshAccessTokenAsync(cidBox.Text.Trim(), csecBox.Text.Trim(), refreshToken);
            if (!string.IsNullOrWhiteSpace(token.RefreshToken) && token.RefreshToken != refreshToken)
            {
                refreshToken = token.RefreshToken;
                await _services.Settings.SetValueAsync("gdrive.refresh_token", _services.SecretProtector.Protect(refreshToken));
            }
            if (string.IsNullOrWhiteSpace(folderId))
            {
                folderId = await _services.GoogleDrive.EnsureBackupFolderAsync(token.AccessToken);
                await _services.Settings.SetValueAsync("gdrive.folder_id", folderId);
            }
            return token.AccessToken;
        }

        async Task RefreshCloudListAsync()
        {
            if (string.IsNullOrWhiteSpace(refreshToken)) return;
            try
            {
                var access = await GetAccessTokenAsync();
                var list = await _services.GoogleDrive.ListBackupsAsync(access, folderId, 40);
                cloudItems.Clear();
                cloudItems.AddRange(list);
                grid.Rows.Clear();
                foreach (var item in cloudItems)
                    grid.Rows.Add(item.Name, $"{item.SizeBytes / 1024.0:0.0}", item.CreatedTimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not list Google Drive backups:\n{ex.Message}", "Google Drive Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        connectBtn.Click += async (_, _) =>
        {
            try
            {
                var cid = cidBox.Text.Trim();
                var csec = csecBox.Text.Trim();
                await _services.Settings.SetValueAsync("gdrive.client_id", cid);
                await _services.Settings.SetValueAsync("gdrive.client_secret", _services.SecretProtector.Protect(csec));
                var token = await _services.GoogleDrive.AuthorizeInteractiveAsync(cid, csec);
                refreshToken = token.RefreshToken ?? string.Empty;
                await _services.Settings.SetValueAsync("gdrive.refresh_token", _services.SecretProtector.Protect(refreshToken));
                folderId = await _services.GoogleDrive.EnsureBackupFolderAsync(token.AccessToken);
                await _services.Settings.SetValueAsync("gdrive.folder_id", folderId);
                statusLbl.ForeColor = XonitTheme.SuccessText;
                statusLbl.Text = "Status: Connected to Google Drive (folder: XONIT Retail POS Backups)";
                disconnectBtn.Enabled = true;
                connectBtn.Text = "Reconnect";
                await RefreshCloudListAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Google Drive connection failed:\n{ex.Message}", "Connect Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        disconnectBtn.Click += async (_, _) =>
        {
            refreshToken = string.Empty;
            folderId = string.Empty;
            await _services.Settings.SetValueAsync("gdrive.refresh_token", string.Empty);
            await _services.Settings.SetValueAsync("gdrive.folder_id", string.Empty);
            cloudItems.Clear();
            grid.Rows.Clear();
            statusLbl.ForeColor = XonitTheme.Warning;
            statusLbl.Text = "Status: Disconnected from Google Drive.";
            disconnectBtn.Enabled = false;
            connectBtn.Text = "Connect Drive";
        };

        var uploadBtn = XonitTheme.CreatePrimaryButton("Upload Backup Now", 42);
        uploadBtn.Location = new Point(20, 412);
        uploadBtn.Width = 176;
        uploadBtn.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(refreshToken)) { MessageBox.Show("Connect Google Drive first.", "Not Connected", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            uploadBtn.Enabled = false;
            try
            {
                var snap = await _services.Backups.CreateBackupAsync(_services.Paths.ManualBackupsDirectory, "gdrive");
                var access = await GetAccessTokenAsync();
                var item = await _services.GoogleDrive.UploadBackupAsync(access, folderId, snap.FilePath);
                MessageBox.Show($"Uploaded to Google Drive:\n{item.Name} ({item.SizeBytes / 1024.0:0.0} KB)", "Backup Uploaded", MessageBoxButtons.OK, MessageBoxIcon.Information);
                await RefreshCloudListAsync();
                await RefreshBackupHistoryAsync();
            }
            catch (Exception ex) { MessageBox.Show($"Upload failed:\n{ex.Message}", "Upload Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { uploadBtn.Enabled = true; }
        };

        var refreshBtn = XonitTheme.CreateSecondaryButton("Refresh", 42);
        refreshBtn.Location = new Point(206, 412);
        refreshBtn.Width = 100;
        refreshBtn.Click += async (_, _) => await RefreshCloudListAsync();

        var downloadBtn = XonitTheme.CreateSecondaryButton("Download", 42);
        downloadBtn.Location = new Point(316, 412);
        downloadBtn.Width = 108;
        downloadBtn.Click += async (_, _) =>
        {
            if (grid.SelectedRows.Count == 0) return;
            var sel = cloudItems[grid.SelectedRows[0].Index];
            using var sfd = new SaveFileDialog { FileName = sel.Name, Filter = "SQLite Backup (*.db)|*.db|All files (*.*)|*.*" };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;
            try
            {
                var access = await GetAccessTokenAsync();
                await _services.GoogleDrive.DownloadBackupAsync(access, sel.FileId, sfd.FileName);
                MessageBox.Show($"Downloaded backup to:\n{sfd.FileName}", "Download Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show($"Download failed:\n{ex.Message}", "Download Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };

        var restoreCloudBtn = XonitTheme.CreateDangerButton("Download & Restore", 42);
        restoreCloudBtn.Location = new Point(434, 412);
        restoreCloudBtn.Width = 152;
        restoreCloudBtn.Click += async (_, _) =>
        {
            if (grid.SelectedRows.Count == 0) return;
            var sel = cloudItems[grid.SelectedRows[0].Index];
            if (MessageBox.Show($"Download '{sel.Name}' from Google Drive and overwrite the current database?\n(A pre-restore local backup will be created first.)", "Restore from Google Drive", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try
            {
                var access = await GetAccessTokenAsync();
                var localDest = Path.Combine(_services.Paths.ManualBackupsDirectory, $"gdrive_restore_{DateTime.Now:yyyyMMdd_HHmmss}_{sel.Name}");
                await _services.GoogleDrive.DownloadBackupAsync(access, sel.FileId, localDest);
                await _services.Backups.RestoreBackupAsync(localDest, _services.Paths.ManualBackupsDirectory);
                MessageBox.Show("Database restored from Google Drive successfully! Restart recommended.", "Restore Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show($"Restore failed:\n{ex.Message}", "Restore Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };

        var closeBtn = XonitTheme.CreateSecondaryButton("Close", 42);
        closeBtn.Location = new Point(594, 412);
        closeBtn.Width = 66;
        closeBtn.DialogResult = DialogResult.OK;

        dlg.Controls.AddRange(new Control[]
        {
            statusLbl,
            XonitTheme.CreateFieldLabel("CLIENT ID", 20, 50), cidBox, connectBtn,
            XonitTheme.CreateFieldLabel("CLIENT SECRET", 20, 86), csecBox, disconnectBtn,
            gridHost,
            uploadBtn, refreshBtn, downloadBtn, restoreCloudBtn, closeBtn
        });
        dlg.Shown += async (_, _) => await RefreshCloudListAsync();
        dlg.ShowDialog(this);
    }

    private async Task OpenUpdateHistoryDialogAsync()
    {
        var history = await _services.Updates.GetUpdateHistoryAsync(50);
        using var dlg = XonitTheme.CreateModalDialog("Software Update History", 680, 380);
        var grid = XonitTheme.CreateStyledGrid();
        grid.Columns.Add("From", "FROM");
        grid.Columns.Add("To", "TO");
        grid.Columns.Add("Status", "STATUS");
        grid.Columns.Add("Date", "DATE (UTC)");
        grid.Columns.Add("Message", "MESSAGE");
        foreach (var h in history)
            grid.Rows.Add(h.FromVersion, h.ToVersion, h.Status, h.ExecutedAtUtc.ToString("yyyy-MM-dd HH:mm"), h.Message ?? "-");
        dlg.Controls.Add(grid);
        dlg.ShowDialog(this);
    }

    private async Task CheckForUpdatesAsync()
    {
        var currentVersion = XonitTheme.AppVersion;
        var channel = await _services.Settings.GetValueAsync("update.channel") ?? "stable";
        var baseUrl = await _services.Settings.GetValueAsync("update.base_url") ?? RetailPOS.Infrastructure.Updates.UpdateClientService.DefaultBaseUrl;

        var check = await _services.Updates.CheckForUpdatesAsync(currentVersion, channel, baseUrl);
        if (!check.UpdateAvailable || check.Manifest is null)
        {
            MessageBox.Show(check.Message, "Software Updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var prompt = $"{check.Message}\n\nRelease notes:\n{check.Manifest.ReleaseNotes}\n\nDownload and install now? (Your database will be backed up first and the app will restart automatically.)";
        if (MessageBox.Show(prompt, "Update Available", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        using var cts = new CancellationTokenSource();
        using var progressDlg = XonitTheme.CreateModalDialog($"Updating to v{check.Manifest.LatestVersion}", 460, 198);
        progressDlg.ControlBox = false;

        var titleLbl = new Label
        {
            Text = $"Updating XONIT Retail POS  (v{currentVersion} → v{check.Manifest.LatestVersion})",
            Location = new Point(20, 18),
            Size = new Size(420, 24),
            Font = XonitTheme.BodyBoldFont,
            ForeColor = XonitTheme.DarkNavy
        };
        var stageLbl = new Label
        {
            Text = "Connecting to update server...",
            Location = new Point(20, 48),
            Size = new Size(420, 20),
            Font = XonitTheme.SmallFont,
            ForeColor = XonitTheme.TextSecondary
        };
        var bar = new ProgressBar
        {
            Location = new Point(20, 74),
            Size = new Size(420, 24),
            Style = ProgressBarStyle.Marquee,
            Minimum = 0,
            Maximum = 100
        };
        var sizeLbl = new Label
        {
            Text = "Preparing download...",
            Location = new Point(20, 104),
            Size = new Size(280, 20),
            Font = XonitTheme.SmallFont,
            ForeColor = XonitTheme.TextSecondary
        };
        var cancelBtn = TouchButton.Secondary("Cancel", 38);
        cancelBtn.MinimumSize = new Size(96, 38);
        cancelBtn.Size = new Size(104, 38);
        cancelBtn.Location = new Point(336, 134);
        cancelBtn.Click += (_, _) =>
        {
            cancelBtn.Enabled = false;
            stageLbl.Text = "Cancelling...";
            cts.Cancel();
        };
        progressDlg.Controls.AddRange(new Control[] { titleLbl, stageLbl, bar, sizeLbl, cancelBtn });

        string? manifestPath = null;
        string? packagePath = null;
        Exception? downloadError = null;
        var cancelled = false;

        var progress = new Progress<(long BytesRead, long? TotalBytes, string Stage)>(p =>
        {
            if (progressDlg.IsDisposed) return;
            stageLbl.Text = p.Stage;
            if (p.TotalBytes is > 0)
            {
                var pct = (int)Math.Clamp(p.BytesRead * 100L / p.TotalBytes.Value, 0, 100);
                if (bar.Style != ProgressBarStyle.Continuous) bar.Style = ProgressBarStyle.Continuous;
                bar.Value = pct;
                sizeLbl.Text = $"{p.BytesRead / 1048576.0:0.0} MB / {p.TotalBytes.Value / 1048576.0:0.0} MB ({pct}%)";
            }
            else if (p.BytesRead > 0)
            {
                sizeLbl.Text = $"{p.BytesRead / 1048576.0:0.0} MB downloaded";
            }
        });

        progressDlg.Shown += async (_, _) =>
        {
            try
            {
                (manifestPath, packagePath) = await _services.Updates.DownloadAndVerifyPackageAsync(
                    check.Manifest, _services.Paths.UpdatesDirectory, progress, cts.Token);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                cancelled = true;
            }
            catch (Exception ex)
            {
                downloadError = ex;
            }
            finally
            {
                if (!progressDlg.IsDisposed)
                    progressDlg.Close();
            }
        };

        progressDlg.ShowDialog(this);

        if (cancelled)
        {
            MessageBox.Show("Update download cancelled.", "Software Updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (downloadError is not null || manifestPath is null || packagePath is null)
        {
            MessageBox.Show($"Update failed: {downloadError?.Message ?? "Unknown error"}", "Update Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        try
        {
            var pubKeyPath = Path.Combine(_services.Paths.ConfigDirectory, "update_public_key.pem");
            Directory.CreateDirectory(_services.Paths.ConfigDirectory);
            // Always overwrite with the embedded public key so stale/corrupt files cannot break or bypass updates.
            await File.WriteAllTextAsync(pubKeyPath, UpdatePublicKey.Pem);

            await _services.Updates.RecordUpdateHistoryAsync(new UpdateHistoryRecord
            {
                FromVersion = currentVersion,
                ToVersion = check.Manifest.LatestVersion,
                Status = "downloaded",
                Message = "Verified package ready for updater.",
                ExecutedAtUtc = DateTime.UtcNow
            });

            var installDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var updaterDir = Path.Combine(AppContext.BaseDirectory, "updater");
            var updaterExe = Path.Combine(updaterDir, "RetailPOS.Updater.exe");
            if (!File.Exists(updaterExe))
            {
                MessageBox.Show($"Update downloaded and verified at:\n{packagePath}\n\nRun RetailPOS.Updater.exe to apply it.", "Update Ready", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // Stage updater outside installDir so updater\ binaries themselves can be cleanly upgraded on Windows.
            var launchUpdaterExe = updaterExe;
            var launchWorkingDir = installDir;
            try
            {
                var stagedUpdaterDir = Path.Combine(Path.GetTempPath(), $"xonit_updater_run_{Guid.NewGuid():N}");
                Directory.CreateDirectory(stagedUpdaterDir);
                foreach (var srcFile in Directory.EnumerateFiles(updaterDir, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(updaterDir, srcFile);
                    var destFile = Path.Combine(stagedUpdaterDir, rel);
                    var parent = Path.GetDirectoryName(destFile);
                    if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
                    File.Copy(srcFile, destFile, overwrite: true);
                }
                var stagedExe = Path.Combine(stagedUpdaterDir, "RetailPOS.Updater.exe");
                if (File.Exists(stagedExe))
                    launchUpdaterExe = stagedExe;
            }
            catch { /* Fall back to in-place updaterExe if temp copy fails */ }

            var currentVer = typeof(AppServices).Assembly.GetName().Version?.ToString(3) ?? "unknown";
            Directory.CreateDirectory(_services.Paths.UpdatesDirectory);
            await File.WriteAllTextAsync(
                Path.Combine(_services.Paths.UpdatesDirectory, "pending_update_from_version.txt"),
                currentVer);
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var needsElevation =
                (!string.IsNullOrEmpty(programFiles) && installDir.StartsWith(programFiles, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(programFilesX86) && installDir.StartsWith(programFilesX86, StringComparison.OrdinalIgnoreCase));

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = launchUpdaterExe,
                Arguments = $"\"{manifestPath}\" \"{packagePath}\" \"{pubKeyPath}\" \"{installDir}\" \"{_services.Paths.DatabasePath}\" --wait-for-exit --restart --parent-pid {Environment.ProcessId} --from-version {currentVer}",
                UseShellExecute = true,
                WorkingDirectory = launchWorkingDir
            };
            if (needsElevation && OperatingSystem.IsWindows())
                psi.Verb = "runas";

            System.Diagnostics.Process.Start(psi);
            System.Windows.Forms.Application.Exit();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Update failed: {ex.Message}", "Update Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task RefreshBackupHistoryAsync()
    {
        var history = await _services.Backups.GetHistoryAsync(50);
        _backupGrid.Rows.Clear();
        foreach (var h in history)
            _backupGrid.Rows.Add(h.BackupType, h.FilePath, h.SizeBytes, h.IntegrityStatus, h.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));

        var latest = history.FirstOrDefault();
        if (latest is not null)
        {
            _lastBackupInfoLabel.ForeColor = string.Equals(latest.IntegrityStatus, "ok", StringComparison.OrdinalIgnoreCase)
                ? XonitTheme.SuccessText
                : XonitTheme.Warning;
            _lastBackupInfoLabel.Text = $"Last backup ({latest.BackupType}, {latest.IntegrityStatus}): {latest.FilePath}  [{latest.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}]";
        }
        else
        {
            _lastBackupInfoLabel.ForeColor = XonitTheme.Warning;
            _lastBackupInfoLabel.Text = $"No backups recorded yet. Daily folder: {_services.Paths.DailyBackupsDirectory}";
        }
    }
}

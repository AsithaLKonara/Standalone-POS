using System.Diagnostics;
using System.Drawing;
using RetailPOS.Desktop.Components;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Desktop.Controls;

/// <summary>
/// V2 Module 12 — System Administration: Database Health, Diagnostics, License Status & Audit Logs.
/// </summary>
public sealed class AdminView : UserControl
{
    private readonly AppServices _services;
    private readonly Label _dbInfoLabel;
    private readonly Label _integrityLabel;
    private readonly Label _licenseLabel;
    private readonly Label _sysInfoLabel;
    private readonly DataGridView _auditGrid;

    public AdminView(AppServices services)
    {
        _services = services;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = XonitTheme.BodyFont };

        // Tab 1: Diagnostics & Health
        var diagTab = new TabPage("System Health & Diagnostics") { BackColor = XonitTheme.Background, Padding = new Padding(10) };
        var card = XonitTheme.CreateCard(new Padding(22));
        card.Dock = DockStyle.Top;
        card.AutoSize = true;
        card.AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var infoPanel = new Panel { Dock = DockStyle.Top, Height = 200, BackColor = XonitTheme.Surface };
        _dbInfoLabel = new Label { Location = new Point(0, 22), Size = new Size(800, 24), Font = XonitTheme.MonoFont, ForeColor = XonitTheme.TextPrimary };
        _integrityLabel = new Label { Location = new Point(0, 70), Size = new Size(600, 24), Font = XonitTheme.BodyBoldFont, ForeColor = XonitTheme.SuccessText };
        _licenseLabel = new Label { Location = new Point(0, 118), Size = new Size(800, 24), Font = XonitTheme.BodyFont, ForeColor = XonitTheme.TextPrimary };
        _sysInfoLabel = new Label { Location = new Point(0, 166), Size = new Size(800, 24), Font = XonitTheme.SmallFont, ForeColor = XonitTheme.TextSecondary };
        infoPanel.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("DATABASE LOCATION & SIZE", 0, 2), _dbInfoLabel,
            XonitTheme.CreateFieldLabel("DATABASE INTEGRITY", 0, 50), _integrityLabel,
            XonitTheme.CreateFieldLabel("OFFLINE LICENSE STATUS", 0, 98), _licenseLabel,
            XonitTheme.CreateFieldLabel("RUNTIME DIAGNOSTICS", 0, 146), _sysInfoLabel
        });

        var btnFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            BackColor = XonitTheme.Surface,
            Padding = new Padding(0, 10, 0, 2),
            Margin = Padding.Empty
        };

        var checkBtn = XonitTheme.CreatePrimaryButton("Run DB Check", 44);
        checkBtn.Width = 144;
        checkBtn.Margin = new Padding(0, 0, 8, 6);
        checkBtn.Click += async (_, _) => await RefreshHealthAsync(runCheck: true);

        var openLogsBtn = XonitTheme.CreateSecondaryButton("Logs Folder", 44);
        openLogsBtn.Width = 122;
        openLogsBtn.Margin = new Padding(0, 0, 8, 6);
        openLogsBtn.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo { FileName = _services.Paths.LogsDirectory, UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Open Folder", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        var backupBtn = XonitTheme.CreateSecondaryButton("Manual Backup", 44);
        backupBtn.Width = 140;
        backupBtn.Margin = new Padding(0, 0, 8, 6);
        backupBtn.Click += async (_, _) =>
        {
            try
            {
                var rec = await _services.Backups.CreateBackupAsync(_services.Paths.ManualBackupsDirectory, "manual");
                MessageBox.Show($"Backup saved ({rec.IntegrityStatus}):\n{rec.FilePath}", "Backup Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Backup Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };

        var verifyEjBtn = XonitTheme.CreateSecondaryButton("Verify EJ Chain", 44);
        verifyEjBtn.Width = 136;
        verifyEjBtn.Margin = new Padding(0, 0, 8, 6);
        verifyEjBtn.Click += async (_, _) =>
        {
            var res = await _services.ElectronicJournal.VerifyChainAsync();
            MessageBox.Show(
                res.IsValid
                    ? $"Electronic Journal hash chain verified OK ({res.EntriesChecked} entries checked)."
                    : $"TAMPERING DETECTED after {res.EntriesChecked} entries:\n{res.Error}",
                res.IsValid ? "EJ Verified" : "EJ Integrity Failure",
                MessageBoxButtons.OK,
                res.IsValid ? MessageBoxIcon.Information : MessageBoxIcon.Error);
        };

        var exportEjBtn = XonitTheme.CreateSecondaryButton("Export EJ", 44);
        exportEjBtn.Width = 112;
        exportEjBtn.Margin = new Padding(0, 0, 8, 6);
        exportEjBtn.Click += async (_, _) =>
        {
            using var sfd = new SaveFileDialog { Filter = "JSON Lines (*.jsonl)|*.jsonl", FileName = $"XONIT_EJ_{DateTime.Now.Year}.jsonl" };
            if (sfd.ShowDialog(this) != DialogResult.OK) return;
            var count = await _services.ElectronicJournal.ExportYearlyArchiveAsync(DateTime.Now.Year, sfd.FileName);
            MessageBox.Show($"Exported {count} journal entries for {DateTime.Now.Year} to:\n{sfd.FileName}", "EJ Archive Exported", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        var testRestoreBtn = XonitTheme.CreateSecondaryButton("Test Enc. Restore", 44);
        testRestoreBtn.Width = 144;
        testRestoreBtn.Margin = new Padding(0, 0, 8, 6);
        testRestoreBtn.Click += async (_, _) => await TestEncryptedRestoreAsync();

        var binaryCheckBtn = XonitTheme.CreateSecondaryButton("Verify Binaries", 44);
        binaryCheckBtn.Width = 132;
        binaryCheckBtn.Margin = new Padding(0, 0, 0, 6);
        binaryCheckBtn.Click += (_, _) => VerifyOrCreateBinaryManifest();

        btnFlow.Controls.AddRange(new Control[] { checkBtn, openLogsBtn, backupBtn, verifyEjBtn, exportEjBtn, testRestoreBtn, binaryCheckBtn });
        card.Controls.Add(btnFlow);
        card.Controls.Add(infoPanel);
        diagTab.Controls.Add(card);

        // Tab 2: Audit Logs
        var auditTab = new TabPage("Audit Logs") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var auditBar = XonitTheme.CreateCard(new Padding(10));
        auditBar.Dock = DockStyle.Top;
        auditBar.Height = 48;
        var refreshBtn = XonitTheme.CreateSecondaryButton("Refresh Audit Logs", 28);
        refreshBtn.Location = new Point(10, 9);
        refreshBtn.Width = 152;
        refreshBtn.Click += async (_, _) => await RefreshAuditLogsAsync();
        auditBar.Controls.Add(refreshBtn);

        var auditCard = XonitTheme.CreateCard(new Padding(1));
        auditCard.Dock = DockStyle.Fill;
        _auditGrid = XonitTheme.CreateStyledGrid();
        _auditGrid.Columns.Add("Time", "TIME (LOCAL)");
        _auditGrid.Columns.Add("UserId", "USER ID");
        _auditGrid.Columns.Add("Action", "ACTION");
        _auditGrid.Columns.Add("Entity", "ENTITY");
        _auditGrid.Columns.Add("Details", "DETAILS");
        auditCard.Controls.Add(_auditGrid);
        auditTab.Controls.Add(auditCard);
        auditTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        auditTab.Controls.Add(auditBar);

        tabs.TabPages.AddRange(new[] { diagTab, auditTab });
        Controls.Add(tabs);

        Load += async (_, _) =>
        {
            await RefreshHealthAsync(runCheck: false);
            await RefreshAuditLogsAsync();
        };
    }

    private async Task RefreshHealthAsync(bool runCheck)
    {
        var dbPath = _services.Paths.DatabasePath;
        var sizeKb = File.Exists(dbPath) ? new FileInfo(dbPath).Length / 1024.0 : 0.0;
        _dbInfoLabel.Text = $"{dbPath}   ({sizeKb:N1} KB)";

        var lic = await _services.GetLicenseStatusAsync();
        _licenseLabel.Text = lic.Summary;

        var memMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
        _sysInfoLabel.Text = $".NET {Environment.Version}  ·  {Environment.OSVersion}  ·  64-bit: {Environment.Is64BitProcess}  ·  Working Set: {memMb:N1} MB";

        if (runCheck)
        {
            var result = await _services.Backups.VerifyIntegrityAsync(dbPath);
            _integrityLabel.Text = $"PRAGMA integrity_check: {result}";
            _integrityLabel.ForeColor = string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase) ? XonitTheme.SuccessText : XonitTheme.Danger;
        }
        else
        {
            _integrityLabel.Text = "Click 'Run DB Integrity Check' to verify SQLite pages.";
            _integrityLabel.ForeColor = XonitTheme.TextSecondary;
        }
    }

    private void VerifyOrCreateBinaryManifest()
    {
        var baseDir = AppContext.BaseDirectory;
        var manifestPath = Path.Combine(baseDir, "integrity.manifest.json");

        if (!File.Exists(manifestPath))
        {
            MessageBox.Show(
                $"Publisher-signed binary integrity manifest was not found:\n{manifestPath}\n\n" +
                "Local unsigned manifest generation is disabled for security. Please reinstall the application or obtain a publisher-signed integrity.manifest.json.",
                "Integrity Manifest Missing",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        if (!UpdatePublicKey.IsConfigured)
        {
            MessageBox.Show(
                "Embedded publisher public key is not configured; signed binary manifest cannot be verified.",
                "Integrity Verification Unavailable",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        var check = BinaryIntegrityChecker.VerifySignedManifest(baseDir, manifestPath, UpdatePublicKey.Pem);
        if (check.IsValid)
        {
            MessageBox.Show(
                "All core POS binaries match the publisher-signed SHA-256 integrity manifest.",
                "Binaries Verified OK",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        var details = $"Mismatched/Invalid: {string.Join(", ", check.MismatchedFiles)}\nMissing: {string.Join(", ", check.MissingFiles)}";
        MessageBox.Show(
            $"Binary integrity verification failed!\n\n{details}\n\n" +
            "Please reinstall XONIT Retail POS or obtain a genuine publisher-signed integrity.manifest.json from the publisher.",
            "Security Integrity Alert",
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }

    private async Task TestEncryptedRestoreAsync()
    {
        using var ofd = new OpenFileDialog { Filter = "Encrypted Backup (*.xnbk)|*.xnbk", Title = "Select Encrypted Backup to Test" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        using var passDlg = XonitTheme.CreateModalDialog("Test Encrypted Restore", 360, 165);
        var passBox = new TextBox { Location = new Point(20, 42), Width = 316, UseSystemPasswordChar = true, PlaceholderText = "Backup passphrase..." };
        var okBtn = XonitTheme.CreatePrimaryButton("Decrypt & Verify", 34);
        okBtn.Location = new Point(20, 92);
        okBtn.Width = 200;
        okBtn.Click += (_, _) => { passDlg.DialogResult = DialogResult.OK; passDlg.Close(); };
        passDlg.Controls.AddRange(new Control[] { XonitTheme.CreateFieldLabel("PASSPHRASE", 20, 20), passBox, okBtn });
        passDlg.AcceptButton = okBtn;
        if (passDlg.ShowDialog(this) != DialogResult.OK) return;

        var tempDb = Path.Combine(Path.GetTempPath(), $"xonit_restore_test_{Guid.NewGuid():N}.db");
        try
        {
            EncryptedBackupService.DecryptFile(ofd.FileName, tempDb, passBox.Text);
            var status = await _services.Backups.VerifyIntegrityAsync(tempDb);
            MessageBox.Show($"Restore test succeeded!\nPRAGMA integrity_check: {status}", "Restore Test Passed", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Restore test FAILED:\n{ex.Message}", "Restore Test Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (File.Exists(tempDb)) try { File.Delete(tempDb); } catch { }
        }
    }

    private async Task RefreshAuditLogsAsync()
    {
        var logs = await _services.AuditLogs.GetRecentAsync(200);
        _auditGrid.SuspendLayout();
        _auditGrid.Rows.Clear();
        foreach (var l in logs)
        {
            _auditGrid.Rows.Add(
                l.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                l.UserId?.ToString() ?? "-",
                l.Action,
                string.IsNullOrWhiteSpace(l.EntityType) ? "-" : $"{l.EntityType} #{l.EntityId}",
                l.Details ?? "-");
        }
        _auditGrid.ResumeLayout();
    }
}

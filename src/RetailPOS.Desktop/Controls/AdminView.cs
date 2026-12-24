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
        card.Height = 270;

        _dbInfoLabel = new Label { Location = new Point(22, 38), Size = new Size(800, 24), Font = XonitTheme.MonoFont, ForeColor = XonitTheme.TextPrimary };
        _integrityLabel = new Label { Location = new Point(22, 86), Size = new Size(500, 24), Font = XonitTheme.BodyBoldFont, ForeColor = XonitTheme.SuccessText };
        _licenseLabel = new Label { Location = new Point(22, 134), Size = new Size(800, 24), Font = XonitTheme.BodyFont, ForeColor = XonitTheme.TextPrimary };
        _sysInfoLabel = new Label { Location = new Point(22, 182), Size = new Size(800, 24), Font = XonitTheme.SmallFont, ForeColor = XonitTheme.TextSecondary };

        var checkBtn = XonitTheme.CreatePrimaryButton("Run DB Integrity Check", 34);
        checkBtn.Location = new Point(22, 218);
        checkBtn.Width = 190;
        checkBtn.Click += async (_, _) => await RefreshHealthAsync(runCheck: true);

        var openLogsBtn = XonitTheme.CreateSecondaryButton("Open Logs Folder", 34);
        openLogsBtn.Location = new Point(224, 218);
        openLogsBtn.Width = 152;
        openLogsBtn.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo { FileName = _services.Paths.LogsDirectory, UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Open Folder", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };

        var backupBtn = XonitTheme.CreateSecondaryButton("Create Manual Backup", 34);
        backupBtn.Location = new Point(388, 218);
        backupBtn.Width = 176;
        backupBtn.Click += async (_, _) =>
        {
            try
            {
                var rec = await _services.Backups.CreateBackupAsync(_services.Paths.ManualBackupsDirectory, "manual");
                MessageBox.Show($"Backup saved ({rec.IntegrityStatus}):\n{rec.FilePath}", "Backup Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Backup Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };

        var verifyEjBtn = XonitTheme.CreateSecondaryButton("Verify EJ Chain", 34);
        verifyEjBtn.Location = new Point(576, 218);
        verifyEjBtn.Width = 132;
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

        var exportEjBtn = XonitTheme.CreateSecondaryButton("Export EJ Archive", 34);
        exportEjBtn.Location = new Point(718, 218);
        exportEjBtn.Width = 140;
        exportEjBtn.Click += async (_, _) =>
        {
            using var sfd = new SaveFileDialog { Filter = "JSON Lines (*.jsonl)|*.jsonl", FileName = $"XONIT_EJ_{DateTime.Now.Year}.jsonl" };
            if (sfd.ShowDialog(this) != DialogResult.OK) return;
            var count = await _services.ElectronicJournal.ExportYearlyArchiveAsync(DateTime.Now.Year, sfd.FileName);
            MessageBox.Show($"Exported {count} journal entries for {DateTime.Now.Year} to:\n{sfd.FileName}", "EJ Archive Exported", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        var testRestoreBtn = XonitTheme.CreateSecondaryButton("Test Enc. Restore", 34);
        testRestoreBtn.Location = new Point(868, 218);
        testRestoreBtn.Width = 140;
        testRestoreBtn.Click += async (_, _) => await TestEncryptedRestoreAsync();

        card.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("DATABASE LOCATION & SIZE", 22, 18), _dbInfoLabel,
            XonitTheme.CreateFieldLabel("DATABASE INTEGRITY", 22, 66), _integrityLabel,
            XonitTheme.CreateFieldLabel("OFFLINE LICENSE STATUS", 22, 114), _licenseLabel,
            XonitTheme.CreateFieldLabel("RUNTIME DIAGNOSTICS", 22, 162), _sysInfoLabel,
            checkBtn, openLogsBtn, backupBtn, verifyEjBtn, exportEjBtn, testRestoreBtn
        });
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

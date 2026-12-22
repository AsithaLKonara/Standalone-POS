using System.Drawing;
using RetailPOS.Desktop.Components;

namespace RetailPOS.Desktop.Controls;

public sealed class SettingsView : UserControl
{
    private readonly AppServices _services;
    private readonly TextBox _storeNameBox;
    private readonly ComboBox _paperWidthCombo;
    private readonly TextBox _printerBox;
    private readonly TextBox _scalePortBox;
    private readonly DataGridView _backupGrid;

    public SettingsView(AppServices services)
    {
        _services = services;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var topCard = new Panel { Dock = DockStyle.Top, Height = 210, BackColor = XonitTheme.Surface, BorderStyle = BorderStyle.FixedSingle, Padding = new Padding(16) };
        _storeNameBox = new TextBox { Location = new Point(160, 20), Width = 280 };
        _paperWidthCombo = new ComboBox { Location = new Point(160, 56), Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
        _paperWidthCombo.Items.AddRange(new object[] { "80mm", "58mm" });
        _paperWidthCombo.SelectedIndex = 0;
        _printerBox = new TextBox { Location = new Point(160, 92), Width = 280 };
        _scalePortBox = new TextBox { Location = new Point(160, 128), Width = 160 };

        var saveBtn = XonitTheme.CreatePrimaryButton("Save Settings", 34);
        saveBtn.Location = new Point(160, 162);
        saveBtn.Width = 140;
        saveBtn.Click += async (_, _) => await SaveSettingsAsync();

        var backupBtn = XonitTheme.CreateSecondaryButton("Backup DB Now", 34);
        backupBtn.Location = new Point(310, 162);
        backupBtn.Width = 130;
        backupBtn.Click += async (_, _) => await CreateBackupAsync();

        topCard.Controls.AddRange(new Control[]
        {
            new Label { Text = "Store Name", Location = new Point(20, 24), AutoSize = true }, _storeNameBox,
            new Label { Text = "Receipt Paper", Location = new Point(20, 60), AutoSize = true }, _paperWidthCombo,
            new Label { Text = "Printer Target", Location = new Point(20, 96), AutoSize = true }, _printerBox,
            new Label { Text = "Scale COM Port", Location = new Point(20, 132), AutoSize = true }, _scalePortBox,
            saveBtn, backupBtn
        });

        _backupGrid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = XonitTheme.Surface,
            BorderStyle = BorderStyle.FixedSingle,
            AllowUserToAddRows = false,
            ReadOnly = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false
        };
        _backupGrid.Columns.Add("Type", "Type");
        _backupGrid.Columns.Add("File", "Backup File");
        _backupGrid.Columns.Add("Size", "Bytes");
        _backupGrid.Columns.Add("Integrity", "Integrity");
        _backupGrid.Columns.Add("Created", "Created (UTC)");

        Controls.Add(_backupGrid);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        Controls.Add(topCard);

        Load += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _storeNameBox.Text = await _services.Settings.GetValueAsync("store.name") ?? "XONIT Retail Store";
        _paperWidthCombo.SelectedItem = await _services.Settings.GetValueAsync("printer.width") ?? "80mm";
        _printerBox.Text = await _services.Settings.GetValueAsync("printer.target") ?? string.Empty;
        _scalePortBox.Text = await _services.Settings.GetValueAsync("scale.port") ?? "COM3";
        await RefreshBackupHistoryAsync();
    }

    private async Task SaveSettingsAsync()
    {
        await _services.Settings.SetValueAsync("store.name", _storeNameBox.Text.Trim());
        await _services.Settings.SetValueAsync("printer.width", _paperWidthCombo.SelectedItem?.ToString() ?? "80mm");
        await _services.Settings.SetValueAsync("printer.target", _printerBox.Text.Trim());
        await _services.Settings.SetValueAsync("scale.port", _scalePortBox.Text.Trim());
        MessageBox.Show("Settings saved.", "Settings", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task CreateBackupAsync()
    {
        try
        {
            var record = await _services.Backups.CreateBackupAsync(_services.Paths.ManualBackupsDirectory, "manual");
            MessageBox.Show($"Backup complete ({record.IntegrityStatus}).\n{record.FilePath}", "Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await RefreshBackupHistoryAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Backup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task RefreshBackupHistoryAsync()
    {
        var history = await _services.Backups.GetHistoryAsync(50);
        _backupGrid.Rows.Clear();
        foreach (var h in history)
        {
            _backupGrid.Rows.Add(h.BackupType, h.FilePath, h.SizeBytes, h.IntegrityStatus, h.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm"));
        }
    }
}

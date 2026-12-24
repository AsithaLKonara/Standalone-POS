using System.Drawing;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Desktop.Controls;

/// <summary>
/// V4 Module D — Hardware Device Registry, Barcode Engine Tester, Label Preview & Diagnostics.
/// </summary>
public sealed class HardwareView : UserControl
{
    private readonly AppServices _services;
    private readonly DataGridView _deviceGrid;
    private readonly DataGridView _ruleGrid;
    private readonly DataGridView _logGrid;
    private readonly TextBox _barcodeTestBox;
    private readonly TextBox _diagOutput;

    public HardwareView(AppServices services)
    {
        _services = services;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = XonitTheme.BodyFont };

        // Tab 1: Devices
        var devTab = new TabPage("Devices") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var devBar = XonitTheme.CreateCard(new Padding(10));
        devBar.Dock = DockStyle.Top;
        devBar.Height = 52;
        var addDevBtn = XonitTheme.CreatePrimaryButton("+ Register Device", 30);
        addDevBtn.Location = new Point(10, 10);
        addDevBtn.Width = 148;
        addDevBtn.Click += async (_, _) => await OpenAddDeviceDialogAsync();
        var kickBtn = XonitTheme.CreateSecondaryButton("Test Cash Drawer Kick", 30);
        kickBtn.Location = new Point(168, 10);
        kickBtn.Width = 166;
        kickBtn.Click += async (_, _) => await TestCashDrawerAsync();
        devBar.Controls.AddRange(new Control[] { addDevBtn, kickBtn });

        var devCard = XonitTheme.CreateCard(new Padding(1));
        devCard.Dock = DockStyle.Fill;
        _deviceGrid = XonitTheme.CreateStyledGrid();
        _deviceGrid.Columns.Add("Name", "DEVICE NAME");
        _deviceGrid.Columns.Add("Type", "TYPE");
        _deviceGrid.Columns.Add("Conn", "CONNECTION");
        _deviceGrid.Columns.Add("Port", "PORT / TARGET");
        _deviceGrid.Columns.Add("LastOk", "LAST CONNECTED");
        _deviceGrid.Columns.Add("Error", "LAST ERROR");
        devCard.Controls.Add(_deviceGrid);
        devTab.Controls.Add(devCard);
        devTab.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        devTab.Controls.Add(devBar);

        // Tab 2: Barcode Rules
        var ruleTab = new TabPage("Barcode Rules") { BackColor = XonitTheme.Background, Padding = new Padding(6) };
        var ruleCard = XonitTheme.CreateCard(new Padding(1));
        ruleCard.Dock = DockStyle.Fill;
        _ruleGrid = XonitTheme.CreateStyledGrid();
        _ruleGrid.Columns.Add("Name", "RULE NAME");
        _ruleGrid.Columns.Add("Prefix", "PREFIX");
        _ruleGrid.Columns.Add("Len", "LENGTH");
        _ruleGrid.Columns.Add("Code", "CODE SEG");
        _ruleGrid.Columns.Add("Val", "VALUE SEG");
        _ruleGrid.Columns.Add("Type", "VALUE TYPE");
        _ruleGrid.Columns.Add("Dec", "DECIMALS");
        ruleCard.Controls.Add(_ruleGrid);
        ruleTab.Controls.Add(ruleCard);

        // Tab 3: Diagnostics & Barcode / Label Tester
        var diagTab = new TabPage("Diagnostics & Tester") { BackColor = XonitTheme.Background, Padding = new Padding(10) };
        var diagCard = XonitTheme.CreateCard(new Padding(18));
        diagCard.Dock = DockStyle.Fill;
        _barcodeTestBox = new TextBox { Location = new Point(18, 42), Width = 280, Text = "2012345012500" };
        var parseBtn = XonitTheme.CreatePrimaryButton("Test Barcode Parser", 28);
        parseBtn.Location = new Point(310, 40);
        parseBtn.Width = 158;
        parseBtn.Click += async (_, _) => await TestBarcodeParserAsync();

        _diagOutput = new TextBox
        {
            Location = new Point(18, 88),
            Size = new Size(780, 300),
            Multiline = true,
            ReadOnly = true,
            Font = XonitTheme.MonoFont,
            BackColor = XonitTheme.SurfaceMuted,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };

        var labelBtn = XonitTheme.CreateSecondaryButton("Preview TSPL Label", 28);
        labelBtn.Location = new Point(478, 40);
        labelBtn.Width = 152;
        labelBtn.Click += (_, _) =>
        {
            _diagOutput.Text = BarcodeLabelFormatter.BuildTsplCommand(
                new BarcodeLabelRequest("Sample Tea 500g", "TEA-001", "4791234567890", Money.ToMinorUnits(450m)));
        };
        diagCard.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("TEST BARCODE INPUT (TRY 2012345012500 OR 2112345025000)", 18, 22),
            _barcodeTestBox, parseBtn, labelBtn, _diagOutput
        });
        diagTab.Controls.Add(diagCard);

        // Tab 4: Device Logs
        var logTab = new TabPage("Device Logs") { BackColor = XonitTheme.Surface, Padding = new Padding(4) };
        _logGrid = XonitTheme.CreateStyledGrid();
        _logGrid.Columns.Add("Time", "TIME (LOCAL)");
        _logGrid.Columns.Add("Device", "DEVICE");
        _logGrid.Columns.Add("Event", "EVENT");
        _logGrid.Columns.Add("Status", "STATUS");
        _logGrid.Columns.Add("Message", "DETAILS");
        logTab.Controls.Add(_logGrid);

        tabs.TabPages.AddRange(new[] { devTab, ruleTab, diagTab, logTab });
        Controls.Add(tabs);

        Load += async (_, _) => await LoadAllAsync();
    }

    private async Task LoadAllAsync()
    {
        var devices = await _services.HardwareDevices.GetDevicesAsync();
        _deviceGrid.SuspendLayout();
        _deviceGrid.Rows.Clear();
        foreach (var d in devices)
        {
            _deviceGrid.Rows.Add(
                d.DeviceName, d.DeviceType.ToString(), d.ConnectionType, d.PortName ?? "-",
                d.LastConnectedAtUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "Never",
                d.LastError ?? "-");
        }
        _deviceGrid.ResumeLayout();

        var rules = await _services.BarcodeRules.GetAllAsync(activeOnly: false);
        _ruleGrid.SuspendLayout();
        _ruleGrid.Rows.Clear();
        foreach (var r in rules)
        {
            _ruleGrid.Rows.Add(r.Name, r.Prefix, r.TotalLength, $"{r.ProductCodeStart}+{r.ProductCodeLength}", $"{r.ValueStart}+{r.ValueLength}", r.ValueType.ToString(), r.DecimalPlaces);
        }
        _ruleGrid.ResumeLayout();

        var logs = await _services.HardwareDevices.GetRecentLogsAsync(100);
        _logGrid.SuspendLayout();
        _logGrid.Rows.Clear();
        foreach (var l in logs)
            _logGrid.Rows.Add(l.OccurredAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), l.DeviceName ?? "-", l.EventType, l.Status, l.ErrorMessage ?? "-");
        _logGrid.ResumeLayout();
    }

    private async Task TestBarcodeParserAsync()
    {
        var rules = await _services.BarcodeRules.GetAllAsync(activeOnly: true);
        var result = BarcodeEngine.Parse(_barcodeTestBox.Text, rules);
        _diagOutput.Text =
            $"Valid:       {result.IsValid}\r\n" +
            $"Format:      {result.Format}\r\n" +
            $"Lookup Code: {result.LookupCode}\r\n" +
            $"Rule Match:  {result.MatchedRuleName ?? "None (standard symbology)"}\r\n" +
            $"Weight Qty:  {(result.EmbeddedQuantityMilli.HasValue ? Quantity.Format(result.EmbeddedQuantityMilli.Value) + " kg" : "-")}\r\n" +
            $"Embed Price: {(result.EmbeddedPriceMinor.HasValue ? Money.Format(result.EmbeddedPriceMinor.Value) : "-")}\r\n" +
            $"Error:       {result.Error ?? "-"}";
    }

    private async Task TestCashDrawerAsync()
    {
        var target = await _services.Settings.GetValueAsync("printer.target");
        try
        {
            if (string.IsNullOrWhiteSpace(target))
                throw new InvalidOperationException("Configure a Printer Target in Settings first to send the drawer kick pulse.");
            await new EscPosCashDrawer(target.Trim()).OpenDrawerAsync();
            await _services.HardwareDevices.LogEventAsync(null, "DrawerKickTest", "OK", $"Pulse sent to {target}");
            MessageBox.Show($"Cash drawer kick pulse sent to {target}.", "Drawer Test", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            await _services.HardwareDevices.LogEventAsync(null, "DrawerKickTest", "Error", ex.Message);
            MessageBox.Show(ex.Message, "Drawer Test Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        await LoadAllAsync();
    }

    private async Task OpenAddDeviceDialogAsync()
    {
        using var dlg = XonitTheme.CreateModalDialog("Register Hardware Device", 420, 270);
        var nameBox = new TextBox { Location = new Point(145, 22), Width = 245 };
        var typeCombo = new ComboBox { Location = new Point(145, 58), Width = 245, DropDownStyle = ComboBoxStyle.DropDownList };
        typeCombo.Items.AddRange(new object[] { "Barcode Scanner", "Receipt Printer", "Cash Drawer", "Weighing Scale", "Label Printer", "Customer Display" });
        typeCombo.SelectedIndex = 1;
        var connCombo = new ComboBox { Location = new Point(145, 94), Width = 245, DropDownStyle = ComboBoxStyle.DropDownList };
        connCombo.Items.AddRange(new object[] { "USB", "Serial", "Network", "WindowsSpooler", "File" });
        connCombo.SelectedIndex = 0;
        var portBox = new TextBox { Location = new Point(145, 130), Width = 245, PlaceholderText = "e.g. COM3, USB001, or file path" };
        var saveBtn = XonitTheme.CreatePrimaryButton("Save Device", 38);
        saveBtn.Location = new Point(145, 182);
        saveBtn.Width = 245;
        saveBtn.Click += async (_, _) =>
        {
            try
            {
                await _services.HardwareDevices.AddDeviceAsync(new HardwareDevice
                {
                    DeviceName = nameBox.Text,
                    DeviceType = (HardwareDeviceType)(typeCombo.SelectedIndex + 1),
                    ConnectionType = connCombo.SelectedItem?.ToString() ?? "USB",
                    PortName = portBox.Text.Trim()
                });
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Device Error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        dlg.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("Device Name", 20, 26), nameBox,
            XonitTheme.CreateFieldLabel("Device Type", 20, 62), typeCombo,
            XonitTheme.CreateFieldLabel("Connection", 20, 98), connCombo,
            XonitTheme.CreateFieldLabel("Port / Target", 20, 134), portBox,
            saveBtn
        });
        if (dlg.ShowDialog(this) == DialogResult.OK) await LoadAllAsync();
    }
}

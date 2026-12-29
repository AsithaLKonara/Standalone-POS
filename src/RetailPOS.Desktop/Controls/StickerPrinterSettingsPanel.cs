using System.Drawing;
using System.Drawing.Printing;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Desktop.Components;
using RetailPOS.Desktop.Hardware;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Desktop.Controls;

/// <summary>
/// Complete Sticker &amp; Barcode Printer Settings panel (used both as a Settings tab and via dialog from ProductsView).
/// Supports thermal roll calibration (DPI, darkness, speed, X/Y offset, N-up rows) and custom sheet/A4 page geometry.
/// </summary>
public sealed class StickerPrinterSettingsPanel : UserControl
{
    private readonly AppServices _services;
    private readonly ComboBox _printerCombo;
    private readonly ComboBox _sizeCombo;
    private readonly NumericUpDown _wBox;
    private readonly NumericUpDown _hBox;
    private readonly NumericUpDown _gapBox;
    private readonly NumericUpDown _labelsPerRowBox;
    private readonly ComboBox _dpiCombo;
    private readonly NumericUpDown _darknessBox;
    private readonly NumericUpDown _speedBox;
    private readonly NumericUpDown _offsetXBox;
    private readonly NumericUpDown _offsetYBox;
    private readonly NumericUpDown _defCopiesBox;

    private readonly CheckBox _chkStore;
    private readonly CheckBox _chkPrice;
    private readonly CheckBox _chkSku;
    private readonly CheckBox _chkBarcodeText;

    private readonly ComboBox _sheetPresetCombo;
    private readonly NumericUpDown _sheetWBox;
    private readonly NumericUpDown _sheetHBox;
    private readonly NumericUpDown _sheetColsBox;
    private readonly NumericUpDown _sheetRowsBox;
    private readonly NumericUpDown _mTopBox;
    private readonly NumericUpDown _mBottomBox;
    private readonly NumericUpDown _mLeftBox;
    private readonly NumericUpDown _mRightBox;
    private readonly NumericUpDown _colGapBox;
    private readonly NumericUpDown _rowGapBox;

    private readonly PictureBox _previewPic;
    private readonly Label _previewMeta;
    private string _storeName = "XONIT SUPERMARKET";
    private bool _loading;

    public StickerPrinterSettingsPanel(AppServices services)
    {
        _services = services;
        Dock = DockStyle.Fill;
        BackColor = XonitTheme.Background;
        Font = XonitTheme.BodyFont;
        AutoScroll = true;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(4)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 570));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var left = XonitTheme.CreateCard(new Padding(16));
        left.Dock = DockStyle.Top;
        left.Size = new Size(560, 560);

        // Printer Target
        _printerCombo = new ComboBox { Location = new Point(150, 18), Width = 282, DropDownStyle = ComboBoxStyle.DropDown };
        var refreshBtn = XonitTheme.CreateSecondaryButton("Refresh", 30);
        refreshBtn.Location = new Point(440, 15);
        refreshBtn.Width = 96;
        refreshBtn.Click += (_, _) => PopulatePrinters();

        // Roll / Sticker Size
        _sizeCombo = new ComboBox { Location = new Point(150, 58), Width = 148, DropDownStyle = ComboBoxStyle.DropDownList };
        _sizeCombo.Items.AddRange(new object[]
        {
            BarcodeLabelSettings.Preset50x25,
            BarcodeLabelSettings.Preset50x30,
            BarcodeLabelSettings.Preset40x30,
            BarcodeLabelSettings.Preset38x25,
            BarcodeLabelSettings.Preset35x25,
            BarcodeLabelSettings.Preset60x40,
            BarcodeLabelSettings.PresetCustom
        });
        _wBox = MakeNum(306, 58, 68, 15, 210, 50, 1);
        _hBox = MakeNum(382, 58, 68, 10, 297, 25, 1);
        _gapBox = MakeNum(458, 58, 78, 0, 20, 2, 1);

        // Calibration: Labels/row, DPI, Darkness, Speed
        _labelsPerRowBox = MakeNum(150, 98, 66, 1, 4, 1, 0);
        _dpiCombo = new ComboBox { Location = new Point(282, 98), Width = 92, DropDownStyle = ComboBoxStyle.DropDownList };
        _dpiCombo.Items.AddRange(new object[] { "203 DPI", "300 DPI" });
        _dpiCombo.SelectedIndex = 0;
        _darknessBox = MakeNum(454, 98, 82, 1, 15, 8, 0);

        _speedBox = MakeNum(150, 136, 66, 1, 6, 3, 0);
        _offsetXBox = MakeNum(292, 136, 68, -20, 20, 0, 1);
        _offsetYBox = MakeNum(422, 136, 68, -20, 20, 0, 1);
        _defCopiesBox = MakeNum(150, 174, 66, 1, 999, 1, 0);

        // Content toggles
        _chkStore = new CheckBox { Text = "Store Name", Location = new Point(236, 176), AutoSize = true, Font = XonitTheme.SmallBoldFont };
        _chkPrice = new CheckBox { Text = "Price", Location = new Point(332, 176), AutoSize = true, Checked = true, Font = XonitTheme.SmallBoldFont };
        _chkSku = new CheckBox { Text = "SKU", Location = new Point(394, 176), AutoSize = true, Checked = true, Font = XonitTheme.SmallBoldFont };
        _chkBarcodeText = new CheckBox { Text = "Digits", Location = new Point(454, 176), AutoSize = true, Checked = true, Font = XonitTheme.SmallBoldFont };

        // Divider for Custom Sheet / A4 Sticker Page Settings
        var sheetHdr = new Label
        {
            Text = "CUSTOM SHEET / A4 STICKER PAGE LAYOUT",
            Location = new Point(16, 214),
            AutoSize = true,
            Font = XonitTheme.SmallBoldFont,
            ForeColor = XonitTheme.Primary
        };

        _sheetPresetCombo = new ComboBox { Location = new Point(150, 240), Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
        _sheetPresetCombo.Items.AddRange(new object[]
        {
            BarcodeLabelSettings.SheetA4_3x8,
            BarcodeLabelSettings.SheetA4_4x10,
            BarcodeLabelSettings.SheetA4_2x7,
            BarcodeLabelSettings.SheetA4_5x13,
            BarcodeLabelSettings.SheetCustom
        });
        _sheetWBox = MakeNum(364, 240, 78, 50, 420, 210, 0);
        _sheetHBox = MakeNum(458, 240, 78, 50, 594, 297, 0);

        _sheetColsBox = MakeNum(150, 278, 72, 1, 8, 3, 0);
        _sheetRowsBox = MakeNum(304, 278, 72, 1, 20, 8, 0);
        _colGapBox = MakeNum(458, 278, 78, 0, 20, 3, 1);

        _mTopBox = MakeNum(150, 316, 68, 0, 40, 8, 1);
        _mBottomBox = MakeNum(290, 316, 68, 0, 40, 8, 1);
        _rowGapBox = MakeNum(458, 316, 78, 0, 20, 2, 1);

        _mLeftBox = MakeNum(150, 354, 68, 0, 40, 7, 1);
        _mRightBox = MakeNum(290, 354, 68, 0, 40, 7, 1);

        var hint = new Label
        {
            Text = "Tip: Use 'win:<Printer Name>' for Unicode Sinhala/Tamil labels or A4/custom sticker sheets.\nUse COM3 / \\\\.\\USB001 for raw TSPL thermal sticker printers (density, speed & N-up rows apply).",
            Location = new Point(16, 396),
            Size = new Size(520, 38),
            Font = XonitTheme.SmallFont,
            ForeColor = XonitTheme.TextSecondary
        };

        var saveBtn = XonitTheme.CreatePrimaryButton("Save Sticker Settings", 40);
        saveBtn.Location = new Point(16, 444);
        saveBtn.Width = 178;
        saveBtn.Click += async (_, _) => await SaveAsync();

        var testBtn = XonitTheme.CreateSecondaryButton("Test Sticker Print", 40);
        testBtn.Location = new Point(202, 444);
        testBtn.Width = 136;
        testBtn.Click += async (_, _) => await TestPrintAsync();

        var te244Btn = XonitTheme.CreateSecondaryButton("TSC TE244 Preset", 40);
        te244Btn.Location = new Point(346, 444);
        te244Btn.Width = 122;
        te244Btn.Click += (_, _) => ApplyTscTe244Preset();

        var resetBtn = XonitTheme.CreateSecondaryButton("Reset", 40);
        resetBtn.Location = new Point(476, 444);
        resetBtn.Width = 64;
        resetBtn.Click += (_, _) => { ApplySettings(new BarcodeLabelSettings()); RefreshPreview(); };

        left.Controls.AddRange(new Control[]
        {
            XonitTheme.CreateFieldLabel("STICKER PRINTER", 16, 22), _printerCombo, refreshBtn,
            XonitTheme.CreateFieldLabel("SIZE W / H / GAP", 16, 62), _sizeCombo, _wBox, _hBox, _gapBox,
            XonitTheme.CreateFieldLabel("LABELS / ROW", 16, 102), _labelsPerRowBox,
            XonitTheme.CreateFieldLabel("DPI", 242, 102), _dpiCombo,
            XonitTheme.CreateFieldLabel("DARKNESS", 384, 102), _darknessBox,
            XonitTheme.CreateFieldLabel("SPEED (1-6)", 16, 140), _speedBox,
            XonitTheme.CreateFieldLabel("OFF X (mm)", 224, 140), _offsetXBox,
            XonitTheme.CreateFieldLabel("OFF Y (mm)", 364, 140), _offsetYBox,
            XonitTheme.CreateFieldLabel("DEFAULT QTY", 16, 178), _defCopiesBox,
            _chkStore, _chkPrice, _chkSku, _chkBarcodeText,
            sheetHdr,
            XonitTheme.CreateFieldLabel("SHEET / W / H", 16, 244), _sheetPresetCombo, _sheetWBox, _sheetHBox,
            XonitTheme.CreateFieldLabel("COLUMNS", 16, 282), _sheetColsBox,
            XonitTheme.CreateFieldLabel("ROWS", 242, 282), _sheetRowsBox,
            XonitTheme.CreateFieldLabel("COL GAP", 388, 282), _colGapBox,
            XonitTheme.CreateFieldLabel("MARGIN TOP", 16, 320), _mTopBox,
            XonitTheme.CreateFieldLabel("BOTTOM", 230, 320), _mBottomBox,
            XonitTheme.CreateFieldLabel("ROW GAP", 388, 320), _rowGapBox,
            XonitTheme.CreateFieldLabel("MARGIN LEFT", 16, 358), _mLeftBox,
            XonitTheme.CreateFieldLabel("RIGHT", 230, 358), _mRightBox,
            hint, saveBtn, testBtn, te244Btn, resetBtn
        });

        // Right column: Live proportional preview
        var right = XonitTheme.CreateCard(new Padding(14));
        right.Dock = DockStyle.Top;
        right.Height = 500;
        right.Margin = new Padding(12, 0, 0, 0);

        var prevTitle = new Label
        {
            Text = "LIVE STICKER PREVIEW",
            Dock = DockStyle.Top,
            Height = 22,
            Font = XonitTheme.SmallBoldFont,
            ForeColor = XonitTheme.TextSecondary
        };
        _previewMeta = new Label
        {
            Text = "",
            Dock = DockStyle.Top,
            Height = 22,
            Font = XonitTheme.SmallFont,
            ForeColor = XonitTheme.Primary
        };
        _previewPic = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(244, 244, 246),
            BorderStyle = BorderStyle.FixedSingle
        };
        right.Controls.Add(_previewPic);
        right.Controls.Add(_previewMeta);
        right.Controls.Add(prevTitle);

        layout.Controls.Add(left, 0, 0);
        layout.Controls.Add(right, 1, 0);
        Controls.Add(layout);

        _sizeCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            var preset = _sizeCombo.SelectedItem?.ToString() ?? BarcodeLabelSettings.PresetCustom;
            if (preset != BarcodeLabelSettings.PresetCustom)
            {
                var (w, h) = BarcodeLabelSettings.GetPresetDimensions(preset);
                _wBox.Value = w;
                _hBox.Value = h;
            }
            RefreshPreview();
        };
        _sheetPresetCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            var sp = _sheetPresetCombo.SelectedItem?.ToString() ?? BarcodeLabelSettings.SheetCustom;
            if (sp != BarcodeLabelSettings.SheetCustom)
            {
                var (c, r, w, h) = BarcodeLabelSettings.GetSheetPresetSpec(sp);
                _sheetColsBox.Value = c;
                _sheetRowsBox.Value = r;
                _sheetWBox.Value = w;
                _sheetHBox.Value = h;
            }
            RefreshPreview();
        };
        foreach (var n in new[] { _wBox, _hBox, _gapBox, _labelsPerRowBox, _darknessBox, _speedBox, _offsetXBox, _offsetYBox, _sheetWBox, _sheetHBox, _sheetColsBox, _sheetRowsBox, _mTopBox, _mBottomBox, _mLeftBox, _mRightBox, _colGapBox, _rowGapBox })
            n.ValueChanged += (_, _) => { if (!_loading) RefreshPreview(); };
        foreach (var c in new[] { _chkStore, _chkPrice, _chkSku, _chkBarcodeText })
            c.CheckedChanged += (_, _) => { if (!_loading) RefreshPreview(); };
        _dpiCombo.SelectedIndexChanged += (_, _) => { if (!_loading) RefreshPreview(); };

        Load += async (_, _) => await LoadAsync();
        Disposed += (_, _) => _previewPic.Image?.Dispose();
    }

    private static NumericUpDown MakeNum(int x, int y, int w, decimal min, decimal max, decimal val, int decimals) =>
        new()
        {
            Location = new Point(x, y),
            Width = w,
            Minimum = min,
            Maximum = max,
            DecimalPlaces = decimals,
            Increment = decimals > 0 ? 0.5m : 1m,
            Value = Math.Clamp(val, min, max)
        };

    private void PopulatePrinters()
    {
        var cur = _printerCombo.Text;
        _printerCombo.Items.Clear();
        try
        {
            foreach (string name in PrinterSettings.InstalledPrinters)
                _printerCombo.Items.Add($"win:{name}");
        }
        catch { /* non-Windows or spooler unavailable */ }
        _printerCombo.Items.Add(@"\\.\USB001");
        _printerCombo.Items.Add("COM3");
        _printerCombo.Text = cur;
    }

    public async Task LoadAsync()
    {
        _loading = true;
        PopulatePrinters();
        var profile = await _services.GetStoreProfileAsync();
        _storeName = string.IsNullOrWhiteSpace(profile.StoreName) ? "XONIT SUPERMARKET" : profile.StoreName;
        var cfg = await _services.LoadBarcodeLabelSettingsAsync();
        ApplySettings(cfg);
        _loading = false;
        RefreshPreview();
    }

    private void ApplySettings(BarcodeLabelSettings c)
    {
        _printerCombo.Text = c.PrinterTarget;
        _sizeCombo.SelectedItem = _sizeCombo.Items.Contains(c.SizePreset) ? c.SizePreset : BarcodeLabelSettings.PresetCustom;
        _wBox.Value = Math.Clamp(c.WidthMm, _wBox.Minimum, _wBox.Maximum);
        _hBox.Value = Math.Clamp(c.HeightMm, _hBox.Minimum, _hBox.Maximum);
        _gapBox.Value = Math.Clamp(c.GapMm, _gapBox.Minimum, _gapBox.Maximum);
        _labelsPerRowBox.Value = Math.Clamp(c.LabelsPerRow, 1, 4);
        _dpiCombo.SelectedIndex = c.Dpi >= 280 ? 1 : 0;
        _darknessBox.Value = Math.Clamp(c.Darkness, 1, 15);
        _speedBox.Value = Math.Clamp(c.PrintSpeed, 1, 6);
        _offsetXBox.Value = Math.Clamp(c.OffsetXMm, -20m, 20m);
        _offsetYBox.Value = Math.Clamp(c.OffsetYMm, -20m, 20m);
        _defCopiesBox.Value = Math.Clamp(c.DefaultCopies, 1, 999);
        _chkStore.Checked = c.ShowStoreName;
        _chkPrice.Checked = c.ShowPrice;
        _chkSku.Checked = c.ShowSku;
        _chkBarcodeText.Checked = c.ShowBarcodeText;

        _sheetPresetCombo.SelectedItem = _sheetPresetCombo.Items.Contains(c.SheetPreset) ? c.SheetPreset : BarcodeLabelSettings.SheetCustom;
        _sheetWBox.Value = Math.Clamp(c.SheetWidthMm, _sheetWBox.Minimum, _sheetWBox.Maximum);
        _sheetHBox.Value = Math.Clamp(c.SheetHeightMm, _sheetHBox.Minimum, _sheetHBox.Maximum);
        _sheetColsBox.Value = Math.Clamp(c.SheetColumns, 1, 8);
        _sheetRowsBox.Value = Math.Clamp(c.SheetRows, 1, 20);
        _mTopBox.Value = Math.Clamp(c.MarginTopMm, 0m, 40m);
        _mBottomBox.Value = Math.Clamp(c.MarginBottomMm, 0m, 40m);
        _mLeftBox.Value = Math.Clamp(c.MarginLeftMm, 0m, 40m);
        _mRightBox.Value = Math.Clamp(c.MarginRightMm, 0m, 40m);
        _colGapBox.Value = Math.Clamp(c.ColumnGapMm, 0m, 20m);
        _rowGapBox.Value = Math.Clamp(c.RowGapMm, 0m, 20m);
    }

    public BarcodeLabelSettings BuildSettings() => new()
    {
        PrinterTarget = _printerCombo.Text.Trim(),
        SizePreset = _sizeCombo.SelectedItem?.ToString() ?? BarcodeLabelSettings.PresetCustom,
        WidthMm = _wBox.Value,
        HeightMm = _hBox.Value,
        GapMm = _gapBox.Value,
        LabelsPerRow = (int)_labelsPerRowBox.Value,
        Dpi = _dpiCombo.SelectedIndex == 1 ? 300 : 203,
        Darkness = (int)_darknessBox.Value,
        PrintSpeed = (int)_speedBox.Value,
        OffsetXMm = _offsetXBox.Value,
        OffsetYMm = _offsetYBox.Value,
        DefaultCopies = (int)_defCopiesBox.Value,
        ShowStoreName = _chkStore.Checked,
        ShowPrice = _chkPrice.Checked,
        ShowSku = _chkSku.Checked,
        ShowBarcodeText = _chkBarcodeText.Checked,
        SheetPreset = _sheetPresetCombo.SelectedItem?.ToString() ?? BarcodeLabelSettings.SheetCustom,
        SheetWidthMm = _sheetWBox.Value,
        SheetHeightMm = _sheetHBox.Value,
        SheetColumns = (int)_sheetColsBox.Value,
        SheetRows = (int)_sheetRowsBox.Value,
        MarginTopMm = _mTopBox.Value,
        MarginBottomMm = _mBottomBox.Value,
        MarginLeftMm = _mLeftBox.Value,
        MarginRightMm = _mRightBox.Value,
        ColumnGapMm = _colGapBox.Value,
        RowGapMm = _rowGapBox.Value
    };

    private void RefreshPreview()
    {
        var cfg = BuildSettings();
        var pxW = cfg.GetWidthPixelsAtDpi(cfg.Dpi);
        var pxH = cfg.GetHeightPixelsAtDpi(cfg.Dpi);
        _previewMeta.Text = $"{cfg.WidthMm:0.#}×{cfg.HeightMm:0.#}mm · {cfg.Dpi} DPI ({pxW}×{pxH}px) · {cfg.LabelsPerRow}-up · Sheet {cfg.SheetColumns}×{cfg.SheetRows}";
        var aspect = (float)Math.Max(15m, cfg.WidthMm) / (float)Math.Max(10m, cfg.HeightMm);
        var drawW = Math.Clamp((int)Math.Round(240 * aspect), 220, 480);
        var drawH = Math.Clamp((int)Math.Round(drawW / aspect), 120, 260);
        var old = _previewPic.Image;
        _previewPic.Image = BarcodeLabelRenderer.RenderLabelBitmap(
            "Sample Supermarket Item 500g",
            "2001048291035",
            49500,
            drawW, drawH,
            sku: "SKU-00123",
            storeName: cfg.ShowStoreName ? _storeName : null,
            showPrice: cfg.ShowPrice,
            showSku: cfg.ShowSku,
            showBarcodeText: cfg.ShowBarcodeText);
        old?.Dispose();
    }

    private void ApplyTscTe244Preset()
    {
        PopulatePrinters();
        var detected = _printerCombo.Items.Cast<object>()
            .Select(i => i.ToString() ?? string.Empty)
            .FirstOrDefault(s => s.Contains("TE244", StringComparison.OrdinalIgnoreCase) || s.Contains("TSC", StringComparison.OrdinalIgnoreCase));

        _dpiCombo.SelectedIndex = 0; // TSC TE244 is native 203 DPI (8 dots/mm)
        _darknessBox.Value = 8;      // Direct thermal; bump to 10 for ribbon transfer
        _speedBox.Value = 4;         // Recommended crisp speed (max 6 ips)
        _gapBox.Value = 2m;          // Standard 2 mm gap sensor
        _offsetXBox.Value = 0m;
        _offsetYBox.Value = 0m;
        if (!string.IsNullOrWhiteSpace(detected))
            _printerCombo.Text = detected;
        RefreshPreview();
        MessageBox.Show(
            "Applied TSC TE244 profile (203 DPI, Darkness 8, Speed 4, Gap 2 mm).\n\n" +
            (string.IsNullOrWhiteSpace(detected)
                ? "Select 'win:TSC TE244' (or your TE244 USB port) in Sticker Printer above, then click Save Sticker Settings."
                : $"Auto-selected installed printer: {detected}\nClick Save Sticker Settings to save.") +
            "\n\nTip: Use Darkness 10 if printing with a thermal transfer ribbon, and set Labels/Row (e.g. 2 or 3) to match your sticker roll.",
            "TSC TE244 Preset Applied", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public async Task SaveAsync()
    {
        var cfg = BuildSettings();
        await _services.SaveBarcodeLabelSettingsAsync(cfg);
        MessageBox.Show("Sticker & Barcode printer settings saved.", "Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task TestPrintAsync()
    {
        var cfg = BuildSettings();
        await _services.SaveBarcodeLabelSettingsAsync(cfg);
        var sample = new BatchLabelEntry("TEST STICKER ITEM", "TEST-001", "2001048291035", 10000, 1);
        try
        {
            if (string.IsNullOrWhiteSpace(cfg.PrinterTarget) || cfg.PrinterTarget.StartsWith("win:", StringComparison.OrdinalIgnoreCase))
            {
                var winPrinter = cfg.PrinterTarget.StartsWith("win:", StringComparison.OrdinalIgnoreCase) ? cfg.PrinterTarget[4..].Trim() : string.Empty;
                await BarcodeLabelRenderer.PrintThermalRollBatchAsync(winPrinter, new[] { sample }, cfg, _storeName);
            }
            else
            {
                await new TsplLabelPrinter(cfg.PrinterTarget).PrintCalibratedLabelAsync(
                    new BarcodeLabelRequest(sample.ProductName, sample.Sku, sample.Barcode, sample.PriceMinor),
                    1, cfg, _storeName);
            }
            MessageBox.Show("Test barcode sticker sent to printer.", "Test Print", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Test sticker print failed: {ex.Message}", "Print Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}

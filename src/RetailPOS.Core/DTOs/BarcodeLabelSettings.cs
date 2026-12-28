namespace RetailPOS.Core.DTOs;

/// <summary>
/// Persisted barcode label dimensions, printer target, visibility toggles, and A4 sticker sheet geometry.
/// </summary>
public sealed record BarcodeLabelSettings
{
    public const string Preset50x25 = "50x25 mm";
    public const string Preset50x30 = "50x30 mm";
    public const string Preset40x30 = "40x30 mm";
    public const string Preset38x25 = "38x25 mm";
    public const string Preset35x25 = "35x25 mm";
    public const string Preset60x40 = "60x40 mm";
    public const string PresetCustom = "Custom";

    public const string SheetA4_3x8 = "A4 3x8 (24/page)";
    public const string SheetA4_4x10 = "A4 4x10 (40/page)";
    public const string SheetA4_2x7 = "A4 2x7 (14/page)";
    public const string SheetA4_5x13 = "A4 5x13 (65/page)";
    public const string SheetCustom = "Custom Sheet";

    // Target & roll label geometry
    public string PrinterTarget { get; init; } = string.Empty;
    public string SizePreset { get; init; } = Preset50x25;
    public decimal WidthMm { get; init; } = 50m;
    public decimal HeightMm { get; init; } = 25m;
    public decimal GapMm { get; init; } = 2m;
    public int LabelsPerRow { get; init; } = 1; // 1 = single roll, 2-up / 3-up / 4-up thermal rolls

    // Thermal sticker printer calibration
    public int Dpi { get; init; } = 203;        // 203 or 300 DPI
    public int Darkness { get; init; } = 8;     // TSPL DENSITY 1..15
    public int PrintSpeed { get; init; } = 3;   // TSPL SPEED 1..6
    public decimal OffsetXMm { get; init; } = 0m;
    public decimal OffsetYMm { get; init; } = 0m;
    public int DefaultCopies { get; init; } = 1;

    // Label content toggles
    public bool ShowStoreName { get; init; } = false;
    public bool ShowPrice { get; init; } = true;
    public bool ShowSku { get; init; } = true;
    public bool ShowBarcodeText { get; init; } = true;
    public bool ShowCutGuides { get; init; } = false;

    // Custom sheet / A4 sticker page geometry
    public string SheetPreset { get; init; } = SheetA4_3x8;
    public decimal SheetWidthMm { get; init; } = 210m;
    public decimal SheetHeightMm { get; init; } = 297m;
    public int SheetColumns { get; init; } = 3;
    public int SheetRows { get; init; } = 8;
    public decimal MarginTopMm { get; init; } = 8m;
    public decimal MarginBottomMm { get; init; } = 8m;
    public decimal MarginLeftMm { get; init; } = 7m;
    public decimal MarginRightMm { get; init; } = 7m;
    public decimal ColumnGapMm { get; init; } = 3m;
    public decimal RowGapMm { get; init; } = 2m;

    public static (decimal WidthMm, decimal HeightMm) GetPresetDimensions(string preset) => preset switch
    {
        Preset50x30 => (50m, 30m),
        Preset40x30 => (40m, 30m),
        Preset38x25 => (38m, 25m),
        Preset35x25 => (35m, 25m),
        Preset60x40 => (60m, 40m),
        _ => (50m, 25m)
    };

    public static (int Columns, int Rows, decimal WidthMm, decimal HeightMm) GetSheetPresetSpec(string sheetPreset) => sheetPreset switch
    {
        SheetA4_4x10 => (4, 10, 210m, 297m),
        SheetA4_2x7 => (2, 7, 210m, 297m),
        SheetA4_5x13 => (5, 13, 210m, 297m),
        _ => (3, 8, 210m, 297m)
    };

    public static (int Columns, int Rows) GetSheetPresetDimensions(string sheetPreset)
    {
        var (cols, rows, _, _) = GetSheetPresetSpec(sheetPreset);
        return (cols, rows);
    }

    public int GetWidthHundredthsInch() => Math.Max(80, PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(WidthMm, 15m, 210m)));
    public int GetHeightHundredthsInch() => Math.Max(50, PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(HeightMm, 10m, 297m)));

    public int GetSheetWidthHundredthsInch() => Math.Max(200, PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(SheetWidthMm, 50m, 420m)));
    public int GetSheetHeightHundredthsInch() => Math.Max(200, PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(SheetHeightMm, 50m, 594m)));

    public int GetWidthPixelsAtDpi(int dpi = 300) => Math.Max(120, (int)Math.Round(Math.Clamp(WidthMm, 15m, 210m) / 25.4m * dpi));
    public int GetHeightPixelsAtDpi(int dpi = 300) => Math.Max(70, (int)Math.Round(Math.Clamp(HeightMm, 10m, 297m) / 25.4m * dpi));
}

public sealed record BatchLabelEntry(
    string ProductName,
    string Sku,
    string Barcode,
    long PriceMinor,
    int Copies);

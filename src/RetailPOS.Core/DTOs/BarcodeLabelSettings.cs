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
    public const string PresetCustom = "Custom";

    public string PrinterTarget { get; init; } = string.Empty;
    public string SizePreset { get; init; } = Preset50x25;
    public decimal WidthMm { get; init; } = 50m;
    public decimal HeightMm { get; init; } = 25m;
    public decimal GapMm { get; init; } = 2m;

    public bool ShowStoreName { get; init; } = false;
    public bool ShowPrice { get; init; } = true;
    public bool ShowSku { get; init; } = true;

    public int SheetColumns { get; init; } = 3;
    public int SheetRows { get; init; } = 8;

    public static (decimal WidthMm, decimal HeightMm) GetPresetDimensions(string preset) => preset switch
    {
        Preset50x30 => (50m, 30m),
        Preset40x30 => (40m, 30m),
        Preset38x25 => (38m, 25m),
        _ => (50m, 25m)
    };

    public static (int Columns, int Rows) GetSheetPresetDimensions(string sheetPreset) => sheetPreset switch
    {
        "A4 4x10 (40/page)" => (4, 10),
        "A4 2x7 (14/page)" => (2, 7),
        _ => (3, 8)
    };

    public int GetWidthHundredthsInch() => Math.Max(80, PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(WidthMm, 20m, 210m)));
    public int GetHeightHundredthsInch() => Math.Max(50, PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(HeightMm, 12m, 297m)));

    public int GetWidthPixelsAtDpi(int dpi = 300) => Math.Max(120, (int)Math.Round(Math.Clamp(WidthMm, 20m, 210m) / 25.4m * dpi));
    public int GetHeightPixelsAtDpi(int dpi = 300) => Math.Max(70, (int)Math.Round(Math.Clamp(HeightMm, 12m, 297m) / 25.4m * dpi));
}

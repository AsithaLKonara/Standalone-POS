using RetailPOS.Core.Enums;

namespace RetailPOS.Core.DTOs;

/// <summary>
/// Full configurable printer page geometry, margins, printable area, and typography settings.
/// All physical measurements are stored in millimeters (mm) for clarity on 58mm/80mm/A4 hardware.
/// </summary>
public sealed record PrinterPrintSettings
{
    public const string Preset80mm = "80mm";
    public const string Preset58mm = "58mm";
    public const string PresetA4 = "A4";
    public const string PresetLetter = "Letter";
    public const string PresetCustom = "Custom";

    public string PaperPreset { get; init; } = Preset80mm;
    public decimal PaperWidthMm { get; init; } = 80m;
    public decimal PaperHeightMm { get; init; } = 0m; // 0 when AutoHeight is true
    public bool AutoHeight { get; init; } = true;

    public decimal MarginTopMm { get; init; } = 2m;
    public decimal MarginBottomMm { get; init; } = 2m;
    public decimal MarginLeftMm { get; init; } = 1.5m;
    public decimal MarginRightMm { get; init; } = 1.5m;

    /// <summary>
    /// Optional explicit printable content width in mm. 0 = auto (PaperWidthMm - Left - Right).
    /// </summary>
    public decimal PrintableWidthMm { get; init; } = 0m;

    /// <summary>
    /// Horizontal nudge in mm (positive shifts right, negative shifts left).
    /// </summary>
    public decimal OffsetXMm { get; init; } = 0m;

    /// <summary>
    /// Extra blank space at the bottom of thermal receipts in mm for cutter clearance.
    /// </summary>
    public decimal BottomFeedMm { get; init; } = 6m;

    /// <summary>
    /// Font scale factor (0.70 to 1.50).
    /// </summary>
    public decimal FontScale { get; init; } = 1.0m;

    /// <summary>
    /// Line spacing multiplier (0.90 to 1.60).
    /// </summary>
    public decimal LineSpacing { get; init; } = 1.0m;

    public int Copies { get; init; } = 1;
    public bool Landscape { get; init; } = false;

    public static PrinterPrintSettings DefaultFor(PaperWidth paperWidth) => paperWidth == PaperWidth.Mm58
        ? new PrinterPrintSettings { PaperPreset = Preset58mm, PaperWidthMm = 58m }
        : new PrinterPrintSettings { PaperPreset = Preset80mm, PaperWidthMm = 80m };

    public static (decimal WidthMm, decimal HeightMm, bool AutoHeight) GetPresetDimensions(string preset) => preset switch
    {
        Preset58mm => (58m, 0m, true),
        PresetA4 => (210m, 297m, false),
        PresetLetter => (215.9m, 279.4m, false),
        _ => (80m, 0m, true)
    };

    /// <summary>Converts millimeters to hundredths of an inch (Windows PrintDocument unit).</summary>
    public static int MmToHundredthsInch(decimal mm) => (int)Math.Round(mm / 25.4m * 100m);

    public int GetPaperWidthHundredthsInch() => Math.Max(100, MmToHundredthsInch(Math.Clamp(PaperWidthMm, 30m, 420m)));

    public int GetFixedPaperHeightHundredthsInch() => Math.Max(200, MmToHundredthsInch(Math.Clamp(PaperHeightMm <= 0 ? 297m : PaperHeightMm, 50m, 1000m)));

    public int GetMarginTopHundredthsInch() => Math.Max(0, MmToHundredthsInch(Math.Clamp(MarginTopMm, 0m, 100m)));
    public int GetMarginBottomHundredthsInch() => Math.Max(0, MmToHundredthsInch(Math.Clamp(MarginBottomMm, 0m, 100m)));
    public int GetMarginLeftHundredthsInch() => Math.Max(0, MmToHundredthsInch(Math.Clamp(MarginLeftMm, 0m, 100m)));
    public int GetMarginRightHundredthsInch() => Math.Max(0, MmToHundredthsInch(Math.Clamp(MarginRightMm, 0m, 100m)));

    public int GetBottomFeedHundredthsInch() => Math.Max(0, MmToHundredthsInch(Math.Clamp(BottomFeedMm, 0m, 80m)));
    public float GetOffsetXHundredthsInch() => (float)(Math.Clamp(OffsetXMm, -50m, 50m) / 25.4m * 100m);

    public float GetEffectiveFontScale() => (float)Math.Clamp(FontScale, 0.70m, 1.50m);
    public float GetEffectiveLineSpacing() => (float)Math.Clamp(LineSpacing, 0.90m, 1.60m);
    public int GetEffectiveCopies() => Math.Clamp(Copies, 1, 5);

    /// <summary>
    /// Computes printable content width in hundredths of an inch, honoring explicit PrintableWidthMm
    /// while ensuring it never exceeds the physical paper minus left and right margins.
    /// </summary>
    public int GetPrintableWidthHundredthsInch()
    {
        var availableMm = Math.Max(20m, PaperWidthMm - Math.Clamp(MarginLeftMm, 0m, 100m) - Math.Clamp(MarginRightMm, 0m, 100m));
        var effectiveMm = PrintableWidthMm > 0m ? Math.Min(PrintableWidthMm, availableMm) : availableMm;
        return Math.Max(80, MmToHundredthsInch(effectiveMm));
    }
}

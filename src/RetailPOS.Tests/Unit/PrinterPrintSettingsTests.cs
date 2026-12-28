using RetailPOS.Core.DTOs;
using RetailPOS.Core.Enums;

namespace RetailPOS.Tests.Unit;

public sealed class PrinterPrintSettingsTests
{
    [Fact]
    public void MmToHundredthsInch_ConvertsStandardWidthsAccurately()
    {
        Assert.Equal(315, PrinterPrintSettings.MmToHundredthsInch(80m));
        Assert.Equal(228, PrinterPrintSettings.MmToHundredthsInch(58m));
        Assert.Equal(827, PrinterPrintSettings.MmToHundredthsInch(210m));
    }

    [Fact]
    public void DefaultFor_SetsExpectedThermalDimensions()
    {
        var s80 = PrinterPrintSettings.DefaultFor(PaperWidth.Mm80);
        Assert.Equal("80mm", s80.PaperPreset);
        Assert.Equal(80m, s80.PaperWidthMm);
        Assert.True(s80.AutoHeight);

        var s58 = PrinterPrintSettings.DefaultFor(PaperWidth.Mm58);
        Assert.Equal("58mm", s58.PaperPreset);
        Assert.Equal(58m, s58.PaperWidthMm);
    }

    [Fact]
    public void GetPrintableWidth_ClampsExplicitWidthToPaperMinusMargins()
    {
        var s = new PrinterPrintSettings
        {
            PaperWidthMm = 80m,
            MarginLeftMm = 5m,
            MarginRightMm = 5m,
            PrintableWidthMm = 90m // exceeds available 70mm
        };
        Assert.Equal(PrinterPrintSettings.MmToHundredthsInch(70m), s.GetPrintableWidthHundredthsInch());

        var auto = s with { PrintableWidthMm = 0m };
        Assert.Equal(PrinterPrintSettings.MmToHundredthsInch(70m), auto.GetPrintableWidthHundredthsInch());
    }

    [Fact]
    public void ClampHelpers_EnforceSafeHardwareBounds()
    {
        var extreme = new PrinterPrintSettings
        {
            FontScale = 5.0m,
            LineSpacing = 0.2m,
            Copies = 99
        };
        Assert.Equal(1.50f, extreme.GetEffectiveFontScale());
        Assert.Equal(0.90f, extreme.GetEffectiveLineSpacing());
        Assert.Equal(5, extreme.GetEffectiveCopies());
    }

    [Fact]
    public void GetPresetDimensions_ReturnsA4AndLetterFixedSizes()
    {
        var a4 = PrinterPrintSettings.GetPresetDimensions(PrinterPrintSettings.PresetA4);
        Assert.Equal((210m, 297m, false), a4);

        var letter = PrinterPrintSettings.GetPresetDimensions(PrinterPrintSettings.PresetLetter);
        Assert.Equal((215.9m, 279.4m, false), letter);
    }
}

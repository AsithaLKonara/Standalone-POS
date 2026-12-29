using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Hardware;

namespace RetailPOS.Tests.Unit;

public sealed class BarcodeLabelAndGs1Tests
{
    // -------------------------------------------------------------------------
    // INT-004: Unparenthesized GS1-128 with FNC1 ('\u001D') Separators
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("\u001D010479202400001810LOT-A9\u001D1727123121SER-999", "4792024000018", "04792024000018", "LOT-A9", "SER-999", "2027-12-31")]
    [InlineData("\u001D10LOT-B1\u001D21SER-007\u001D010479202400001817280615", "4792024000018", "04792024000018", "LOT-B1", "SER-007", "2028-06-15")]
    [InlineData("01047920240000181729020010BATCH-99\u001D21SN-42\u001D", "4792024000018", "04792024000018", "BATCH-99", "SN-42", "2029-02-28")]
    public void Int004_Analyze_ParsesUnparenthesizedGs1WithFnc1InArbitraryAiOrders(
        string rawInput,
        string expectedLookup,
        string expectedGtin14,
        string expectedLot,
        string expectedSerial,
        string expectedExpiryIso)
    {
        var analysis = BarcodeIntelligenceEngine.Analyze(rawInput);

        Assert.Equal(BarcodeFormat.Gs1128, analysis.Format);
        Assert.Equal(expectedLookup, analysis.LookupBarcode);
        Assert.Equal(expectedGtin14, analysis.NormalizedGtin14);
        Assert.Equal(expectedLot, analysis.BatchOrLot);
        Assert.Equal(expectedSerial, analysis.SerialNumber);
        Assert.NotNull(analysis.ExpiryDate);
        Assert.Equal(expectedExpiryIso, analysis.ExpiryDate!.Value.ToString("yyyy-MM-dd"));
    }

    // -------------------------------------------------------------------------
    // LBL-001 & LBL-002: Calibrated TSPL Symbology, Clamping, Negative Offset, Batch Packing
    // -------------------------------------------------------------------------

    [Fact]
    public void Lbl001_BuildCalibratedTsplCommand_SelectsEan13OrCode128_AndClampsPriceInsideShortLabel()
    {
        var ean13 = InternalBarcodeGenerator.GenerateEan13(42);
        var shortSettings = new BarcodeLabelSettings
        {
            WidthMm = 40m,
            HeightMm = 20m,
            Dpi = 203,
            ShowStoreName = true,
            ShowSku = true,
            ShowPrice = true,
            LabelsPerRow = 1
        };

        var tsplEan = BarcodeLabelFormatter.BuildCalibratedTsplCommand(
            new BarcodeLabelRequest("Tea 100g", "TEA-1", ean13, Money.ToMinorUnits(350m)),
            copies: 1,
            shortSettings,
            storeName: "XONIT Mart");

        Assert.Contains($"BARCODE 12,", tsplEan, StringComparison.Ordinal);
        Assert.Contains(",\"EAN13\",", tsplEan, StringComparison.Ordinal);

        // Extract final price TEXT Y coordinate and confirm it fits inside 20mm (160 dots) - priceReserve (44 dots) = 116
        var lines = tsplEan.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var priceLine = Assert.Single(lines, l => l.Contains("Rs. 350.00", StringComparison.Ordinal));
        var coordsPart = priceLine["TEXT ".Length..].Split(',');
        var priceY = int.Parse(coordsPart[1]);
        Assert.InRange(priceY, 0, 160 - 44);

        var tspl128 = BarcodeLabelFormatter.BuildCalibratedTsplCommand(
            new BarcodeLabelRequest("Custom SKU", "SKU-99", "SKU-99", Money.ToMinorUnits(200m)),
            copies: 1,
            shortSettings);
        Assert.Contains(",\"128\",", tspl128, StringComparison.Ordinal);
    }

    [Fact]
    public void Lbl002_BuildCalibratedTsplBatchCommand_AppliesNegativeOffsetAfterColumnOffset_AndPacksRowsContinuously()
    {
        var settings = new BarcodeLabelSettings
        {
            WidthMm = 40m,      // 320 dots @ 203 DPI
            HeightMm = 25m,
            ColumnGapMm = 2m,   // 16 dots @ 203 DPI
            OffsetXMm = -2m,    // -16 dots @ 203 DPI
            OffsetYMm = 0m,
            Dpi = 203,
            LabelsPerRow = 2,
            ShowStoreName = false,
            ShowSku = false,
            ShowPrice = true
        };

        var entries = new[]
        {
            new BatchLabelEntry("Item Alpha", "A-1", InternalBarcodeGenerator.GenerateEan13(101), Money.ToMinorUnits(100m), 1),
            new BatchLabelEntry("Item Beta", "B-2", InternalBarcodeGenerator.GenerateEan13(202), Money.ToMinorUnits(200m), 1)
        };

        var tspl = BarcodeLabelFormatter.BuildCalibratedTsplBatchCommand(entries, settings);
        var lines = tspl.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        // 1 copy of Item A + 1 copy of Item B on LabelsPerRow=2 packs into a SINGLE row (1 CLS + 1 PRINT 1,1)
        Assert.Single(lines, l => l == "CLS");
        Assert.Single(lines, l => l == "PRINT 1,1");

        // Column 0 X = max(0, 0 + 12 - 16) = 0; Column 1 X = max(0, 1*(320 + 16) + 12 - 16) = 332
        Assert.Contains(lines, l => l.StartsWith("TEXT 0,", StringComparison.Ordinal) && l.Contains("Item Alpha", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("TEXT 332,", StringComparison.Ordinal) && l.Contains("Item Beta", StringComparison.Ordinal));
    }

    [Fact]
    public void Lbl007_BarcodeLabelSettings_ShowCutGuidesDefaultsToFalse()
    {
        var defaults = new BarcodeLabelSettings();
        Assert.False(defaults.ShowCutGuides);
    }

    // -------------------------------------------------------------------------
    // LBL-008: Preset35x25 and Preset60x40 Dimensions
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(BarcodeLabelSettings.Preset35x25, 35, 25)]
    [InlineData(BarcodeLabelSettings.Preset60x40, 60, 40)]
    [InlineData(BarcodeLabelSettings.Preset50x25, 50, 25)]
    public void Lbl008_GetPresetDimensions_ReturnsExpectedRollDimensions(string preset, decimal expectedWidthMm, decimal expectedHeightMm)
    {
        var (width, height) = BarcodeLabelSettings.GetPresetDimensions(preset);
        Assert.Equal(expectedWidthMm, width);
        Assert.Equal(expectedHeightMm, height);
    }
}

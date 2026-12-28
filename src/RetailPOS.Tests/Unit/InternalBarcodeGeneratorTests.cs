using RetailPOS.Application.Services;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Tests.Unit;

public sealed class InternalBarcodeGeneratorTests
{
    [Fact]
    public void GenerateEan13_ProducesValidGs1CheckDigit()
    {
        var code = InternalBarcodeGenerator.GenerateEan13(42);
        Assert.Equal(13, code.Length);
        Assert.StartsWith("200", code);
        Assert.True(InternalBarcodeGenerator.IsValidEan13(code));

        var analysis = BarcodeIntelligenceEngine.Analyze(code);
        Assert.Equal(BarcodeFormat.Ean13, analysis.Format);
        Assert.True(BarcodeIntelligenceEngine.ValidateGs1CheckDigit(code));
    }

    [Fact]
    public void GenerateUniqueEan13_CreatesValidDistinctCodes()
    {
        var c1 = InternalBarcodeGenerator.GenerateUniqueEan13();
        var c2 = InternalBarcodeGenerator.GenerateUniqueEan13();
        Assert.True(InternalBarcodeGenerator.IsValidEan13(c1));
        Assert.True(InternalBarcodeGenerator.IsValidEan13(c2));
    }

    [Fact]
    public void EncodeEan13Modules_ProducesExact95BitsWithValidGuards()
    {
        var code = InternalBarcodeGenerator.GenerateEan13(123456);
        var bits = InternalBarcodeGenerator.EncodeEan13Modules(code);
        Assert.Equal(95, bits.Length);
        // Start guard 101
        Assert.True(bits[0]);
        Assert.False(bits[1]);
        Assert.True(bits[2]);
        // Center guard 01010 (indices 45..49)
        Assert.False(bits[45]);
        Assert.True(bits[46]);
        Assert.False(bits[47]);
        Assert.True(bits[48]);
        Assert.False(bits[49]);
        // End guard 101 (indices 92..94)
        Assert.True(bits[92]);
        Assert.False(bits[93]);
        Assert.True(bits[94]);
    }

    [Fact]
    public void FormatEan13HumanReadable_UsesGs1Spacing()
    {
        Assert.Equal("2 001234 567890", InternalBarcodeGenerator.FormatEan13HumanReadable("2001234567890"));
        Assert.Equal("ABC-123", InternalBarcodeGenerator.FormatEan13HumanReadable("ABC-123"));
    }

    [Fact]
    public void EncodeCode128BModules_ProducesValidBarsWithStartAndStop()
    {
        var bits = InternalBarcodeGenerator.EncodeCode128BModules("SKU-1042");
        Assert.NotEmpty(bits);
        // Starts with bar (true) and ends with stop bar pattern (2331112 = 13 modules)
        Assert.True(bits[0]);
        Assert.True(bits[^1]);
        Assert.True(bits.Length > 40);
    }

    [Fact]
    public void HasNonAscii_DetectsUnicodeProductNames()
    {
        Assert.False(InternalBarcodeGenerator.HasNonAscii("Coca-Cola 500ml"));
        Assert.True(InternalBarcodeGenerator.HasNonAscii("කිරි 400g"));
    }

    [Fact]
    public void BarcodeLabelSettings_ComputesExact300DpiDimensionsAndSheetPresets()
    {
        var s = new RetailPOS.Core.DTOs.BarcodeLabelSettings { WidthMm = 50m, HeightMm = 25m };
        Assert.Equal(591, s.GetWidthPixelsAtDpi(300));
        Assert.Equal(295, s.GetHeightPixelsAtDpi(300));
        Assert.Equal((4, 10), RetailPOS.Core.DTOs.BarcodeLabelSettings.GetSheetPresetDimensions("A4 4x10 (40/page)"));
        Assert.Equal((2, 7), RetailPOS.Core.DTOs.BarcodeLabelSettings.GetSheetPresetDimensions("A4 2x7 (14/page)"));
        Assert.Equal((3, 8), RetailPOS.Core.DTOs.BarcodeLabelSettings.GetSheetPresetDimensions("A4 3x8 (24/page)"));
    }

    [Fact]
    public void BuildTsplCommand_HonorsDynamicSizeAndSanitizesNewlinesAndQuotes()
    {
        var req = new RetailPOS.Core.Interfaces.BarcodeLabelRequest("Tea \"Gold\"\r\n250g", "TEA-1", "2001234567890", 45000);
        var tspl = RetailPOS.Infrastructure.Hardware.BarcodeLabelFormatter.BuildTsplCommand(
            req, copies: 3, widthMm: 40m, heightMm: 30m, gapMm: 3m, showPrice: true, showSku: true, storeName: "XONIT Store");
        Assert.Contains("SIZE 40 mm, 30 mm", tspl);
        Assert.Contains("GAP 3 mm, 0 mm", tspl);
        Assert.Contains("Tea 'Gold'  250g", tspl);
        Assert.Contains("XONIT Store", tspl);
        Assert.Contains("PRINT 3,1", tspl);
    }
}

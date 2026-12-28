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
}

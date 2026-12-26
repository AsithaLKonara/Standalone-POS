using RetailPOS.Application.Services;
using RetailPOS.Core.Enums;

namespace RetailPOS.Tests.Unit;

public sealed class BarcodeIntelligenceTests
{
    [Theory]
    [InlineData("5449000000996", true)]   // Coca-Cola EAN-13
    [InlineData("5449000000997", false)]  // Bad check digit
    [InlineData("012345678905", true)]    // Valid UPC-A
    [InlineData("96385074", true)]        // Valid EAN-8
    [InlineData("15449000000993", true)]  // Valid GTIN-14
    public void ValidateGs1CheckDigit_WorksAcrossAllGtinLengths(string digits, bool expected)
    {
        Assert.Equal(expected, BarcodeIntelligenceEngine.ValidateGs1CheckDigit(digits));
    }

    [Fact]
    public void Analyze_NormalizesUpcAAndEan13ToGtin14()
    {
        var ean = BarcodeIntelligenceEngine.Analyze("5449000000996");
        Assert.Equal(BarcodeFormat.Ean13, ean.Format);
        Assert.Equal(BarcodeKind.RegisteredGtin, ean.Kind);
        Assert.True(ean.IsCheckDigitValid);
        Assert.True(ean.IsExternalLookupEligible);
        Assert.Equal("05449000000996", ean.NormalizedGtin14);

        var upc = BarcodeIntelligenceEngine.Analyze("012345678905");
        Assert.Equal(BarcodeFormat.UpcA, upc.Format);
        Assert.Equal("00012345678905", upc.NormalizedGtin14);
    }

    [Fact]
    public void Analyze_DetectsVariableWeightInternalAndPluAsLocalOnly()
    {
        var vw = BarcodeIntelligenceEngine.Analyze("2100123012508");
        Assert.Equal(BarcodeKind.VariableWeight, vw.Kind);
        Assert.False(vw.IsExternalLookupEligible);
        Assert.Equal(1.250m, vw.EncodedWeightKg);

        var plu = BarcodeIntelligenceEngine.Analyze("4011"); // Banana PLU
        Assert.Equal(BarcodeFormat.Plu, plu.Format);
        Assert.Equal(BarcodeKind.PluProduce, plu.Kind);
        Assert.False(plu.IsExternalLookupEligible);

        var internalCode = BarcodeIntelligenceEngine.Analyze("XNT-LOCAL-001");
        Assert.Equal(BarcodeFormat.Internal, internalCode.Format);
        Assert.False(internalCode.IsExternalLookupEligible);
    }

    [Fact]
    public void Analyze_ParsesGs1128ApplicationIdentifiers()
    {
        // (01) GTIN-14, (17) Expiry 270500 (May 2027, day 00 => May 31), (10) Lot, (21) Serial, (3103) Weight 1.250 kg
        var res = BarcodeIntelligenceEngine.Analyze("(01)05449000000996(17)270500(10)LOT2027A(21)SN999(3103)001250");
        Assert.Equal(BarcodeFormat.Gs1128, res.Format);
        Assert.Equal("5449000000996", res.LookupBarcode);
        Assert.Equal("05449000000996", res.NormalizedGtin14);
        Assert.Equal("LOT2027A", res.BatchOrLot);
        Assert.Equal("SN999", res.SerialNumber);
        Assert.Equal(new DateTime(2027, 5, 31), res.ExpiryDate);
        Assert.Equal(1.250m, res.EncodedWeightKg);
        Assert.True(res.IsCheckDigitValid);
    }
}

using RetailPOS.Infrastructure.External;

namespace RetailPOS.Tests.Unit;

public sealed class OpenFoodFactsLookupTests
{
    [Theory]
    [InlineData("5449000000996", true)]   // EAN-13 (Coca-Cola)
    [InlineData("012345678905", true)]    // UPC-A
    [InlineData("96385074", true)]        // EAN-8
    [InlineData("12345", false)]          // Too short
    [InlineData("544900000099A", false)]  // Non-digit
    [InlineData("", false)]
    public void IsValidGtin_ValidatesBarcodeFormat(string barcode, bool expected)
    {
        Assert.Equal(expected, OpenFoodFactsBarcodeLookupService.IsValidGtin(barcode));
    }

    [Fact]
    public void ParseV3Response_ExtractsCocaColaMetadataAndBuildsCleanName()
    {
        const string sampleJson = """
            {
              "code": "5449000000996",
              "status": "success",
              "product": {
                "product_name": "Original Taste",
                "brands": "Coca-Cola, The Coca-Cola Company",
                "categories": "Beverages, Carbonated drinks, Sodas",
                "quantity": "500ml",
                "manufacturing_places": "Belgium",
                "origins": "EU",
                "ingredients_text": "Carbonated water, sugar, caramel colour",
                "allergens": ""
              }
            }
            """;

        var info = OpenFoodFactsBarcodeLookupService.ParseV3Response("5449000000996", sampleJson);
        Assert.NotNull(info);
        Assert.Equal("Coca-Cola", info!.Brand);
        Assert.Equal("Beverages", info.Category);
        Assert.Equal("500ml", info.PackageSize);
        Assert.Equal("Belgium", info.Manufacturer);
        Assert.Equal("Open Food Facts", info.Source);
        Assert.Equal("Coca-Cola Original Taste 500ml", info.GetSuggestedDisplayName());
    }

    [Fact]
    public void ParseV3Response_ReturnsNullForNotFoundOrInvalidJson()
    {
        Assert.Null(OpenFoodFactsBarcodeLookupService.ParseV3Response("5449000000996", """{"status":"failure","errors":[{"message":"Product not found"}]}"""));
        Assert.Null(OpenFoodFactsBarcodeLookupService.ParseV3Response("5449000000996", """{"status":"success","product":{}}"""));
        Assert.Null(OpenFoodFactsBarcodeLookupService.ParseV3Response("5449000000996", "not-json"));
    }
}

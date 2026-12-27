using System.Net;
using RetailPOS.Application.Services;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.External;

namespace RetailPOS.Tests.Unit;

public sealed class NonFoodBarcodeProvidersTests
{
    [Fact]
    public void UpcItemDbProvider_ParsesNonFoodItem_AndExtractsLeafCategory()
    {
        const string json = """
            {
              "code": "OK",
              "total": 1,
              "items": [
                {
                  "ean": "0041333424019",
                  "title": "Duracell Coppertop AA Batteries 8-Pack",
                  "description": "Long lasting alkaline batteries",
                  "brand": "Duracell",
                  "model": "MN1500B8",
                  "size": "8 Pack",
                  "category": "Electronics > Electronics Accessories > Power > Batteries",
                  "images": ["https://example.com/duracell.jpg"]
                }
              ]
            }
            """;

        var info = UpcItemDbProvider.ParseResponse("0041333424019", json);
        Assert.NotNull(info);
        Assert.Equal("Duracell Coppertop AA Batteries 8-Pack", info!.ProductName);
        Assert.Equal("Duracell", info.Brand);
        Assert.Equal("Batteries", info.Category);
        Assert.Equal("8 Pack", info.PackageSize);
        Assert.Equal("MN1500B8", info.Variant);
        Assert.Equal("https://example.com/duracell.jpg", info.ImageUrl);
        Assert.Equal("UPCitemdb", info.FieldProvenance!["ProductName"]);
    }

    [Fact]
    public void UpcItemDbProvider_ReturnsNull_OnEmptyItems()
    {
        Assert.Null(UpcItemDbProvider.ParseResponse("000000000000", """{"code":"OK","total":0,"items":[]}"""));
    }

    [Fact]
    public async Task UpcItemDbProvider_ThrowsTransientError_OnHttp429RateLimit()
    {
        using var http = new HttpClient(new StubHandler(HttpStatusCode.TooManyRequests, "{}"));
        using var provider = new UpcItemDbProvider(isEnabled: true, httpClient: http);

        await Assert.ThrowsAsync<HttpRequestException>(() => provider.LookupAsync("0041333424019"));
    }

    [Fact]
    public void OpenLibraryIsbnProvider_MatchesOnlyIsbn13_AndParsesBookDetails()
    {
        using var provider = new OpenLibraryIsbnProvider();
        Assert.True(provider.CanHandle(BarcodeIntelligenceEngine.Analyze("9780132350884")));
        Assert.False(provider.CanHandle(BarcodeIntelligenceEngine.Analyze("4792024000018")));

        const string json = """
            {
              "ISBN:9780132350884": {
                "title": "Clean Code",
                "subtitle": "A Handbook of Agile Software Craftsmanship",
                "authors": [{ "name": "Robert C. Martin" }],
                "publishers": [{ "name": "Prentice Hall" }],
                "number_of_pages": 464,
                "cover": { "medium": "https://covers.openlibrary.org/b/id/1-M.jpg" }
              }
            }
            """;

        var info = OpenLibraryIsbnProvider.ParseResponse("9780132350884", json);
        Assert.NotNull(info);
        Assert.Equal("Clean Code: A Handbook of Agile Software Craftsmanship", info!.ProductName);
        Assert.Equal("Robert C. Martin", info.Brand);
        Assert.Equal("Prentice Hall", info.Manufacturer);
        Assert.Equal("Books", info.Category);
        Assert.Equal("464 pages", info.PackageSize);
        Assert.Equal("https://covers.openlibrary.org/b/id/1-M.jpg", info.ImageUrl);
    }

    [Fact]
    public async Task Orchestrator_FallsBackToUpcItemDb_WhenOpenFactsMisses()
    {
        var openFactsMiss = new StubProvider("Open Food Facts", 10, _ => null);
        var upcHit = new StubProvider("UPCitemdb", 50, bc => new ExternalProductInfo(
            Barcode: bc,
            ProductName: "Logitech M185 Wireless Mouse",
            Brand: "Logitech",
            Category: "Computer Mice",
            PackageSize: "1 pc",
            Manufacturer: null,
            CountryOfOrigin: null,
            Ingredients: null,
            Allergens: null,
            Source: "UPCitemdb",
            FieldProvenance: new Dictionary<string, string> { ["ProductName"] = "UPCitemdb" }));

        var orchestrator = new BarcodeLookupOrchestrator(new IBarcodeLookupProvider[] { openFactsMiss, upcHit });
        var result = await orchestrator.LookupDetailedAsync("0097855078070");

        Assert.NotNull(result.Product);
        Assert.Equal("Logitech M185 Wireless Mouse", result.Product!.ProductName);
        Assert.Equal("UPCitemdb", result.Product.Source);
        Assert.Equal(new[] { "Open Food Facts", "UPCitemdb" }, result.ProvidersQueried);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;
        public StubHandler(HttpStatusCode status, string body) { _status = status; _body = body; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(_status) { Content = new StringContent(_body) });
    }

    private sealed class StubProvider : IBarcodeLookupProvider
    {
        private readonly Func<string, ExternalProductInfo?> _fn;
        public string Name { get; }
        public int Priority { get; }
        public string AttributionText => Name;
        public bool IsEnabled => true;
        public StubProvider(string name, int priority, Func<string, ExternalProductInfo?> fn) { Name = name; Priority = priority; _fn = fn; }
        public bool CanHandle(BarcodeAnalysis analysis) => analysis.IsExternalLookupEligible;
        public Task<ExternalProductInfo?> LookupAsync(string barcode, CancellationToken cancellationToken = default) => Task.FromResult(_fn(barcode));
    }
}

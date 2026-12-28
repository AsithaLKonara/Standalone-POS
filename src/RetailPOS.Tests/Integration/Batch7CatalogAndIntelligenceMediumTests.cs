using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.External;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Batch7CatalogAndIntelligenceMediumTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Batch7CatalogAndIntelligenceMediumTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_b7_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private async Task<(long CatId, long UnitId, ProductRepository ProdRepo, ProductService ProdSvc)> InitCatalogAsync()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catRepo = new CategoryRepository(_factory);
        var unitRepo = new UnitRepository(_factory);
        var prodRepo = new ProductRepository(_factory);
        var catId = (await catRepo.GetAllAsync())[0].CategoryId;
        var unitId = (await unitRepo.GetAllAsync()).First(u => u.Code == "PCS").UnitId;
        var prodSvc = new ProductService(prodRepo, catRepo, unitRepo);
        return (catId, unitId, prodRepo, prodSvc);
    }

    // -------------------------------------------------------------------------
    // CAT-004: Primary Barcode Removal Promotes Secondary or Clears PrimaryBarcode
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Cat004_RemovePrimaryBarcode_PromotesSecondaryWhenPresent_AndClearsWhenLast()
    {
        var (catId, unitId, prodRepo, prodSvc) = await InitCatalogAsync();

        var pid = await prodSvc.CreateProductAsync(
            new Product
            {
                ProductName = "Dual Barcode Item",
                Sku = "CAT4-DUAL",
                PrimaryBarcode = "4792024000017",
                CategoryId = catId,
                UnitId = unitId,
                SellingPriceMinor = 500
            },
            additionalBarcodes: new[] { "4792024000024" });

        var initialBarcodes = await prodRepo.GetBarcodesAsync(pid);
        Assert.Equal(2, initialBarcodes.Count);
        var primaryRow = Assert.Single(initialBarcodes, b => b.IsPrimary);
        Assert.Equal("4792024000017", primaryRow.Barcode);

        // Delete primary -> secondary promoted to IsPrimary = true and Products.PrimaryBarcode updated
        await prodRepo.RemoveBarcodeAsync(primaryRow.BarcodeId);
        var afterFirstRemove = await prodRepo.GetBarcodesAsync(pid);
        var promoted = Assert.Single(afterFirstRemove);
        Assert.True(promoted.IsPrimary);
        Assert.Equal("4792024000024", promoted.Barcode);
        Assert.Equal("4792024000024", (await prodRepo.GetByIdAsync(pid))!.PrimaryBarcode);

        // Delete last remaining barcode -> Products.PrimaryBarcode cleared to null
        await prodRepo.RemoveBarcodeAsync(promoted.BarcodeId);
        Assert.Empty(await prodRepo.GetBarcodesAsync(pid));
        Assert.Null((await prodRepo.GetByIdAsync(pid))!.PrimaryBarcode);
    }

    // -------------------------------------------------------------------------
    // CAT-005: Atomic SetPrimaryBarcodeSafeAsync & Rollback on Collision
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Cat005_SetPrimaryBarcodeSafeAsync_PromotesAtomically_AndPreservesExistingOnCollision()
    {
        var (catId, unitId, prodRepo, prodSvc) = await InitCatalogAsync();

        await prodSvc.CreateProductAsync(new Product
        {
            ProductName = "Product A",
            Sku = "CAT5-A",
            PrimaryBarcode = "4792024000017",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = 500
        });

        var prodBId = await prodSvc.CreateProductAsync(
            new Product
            {
                ProductName = "Product B",
                Sku = "CAT5-B",
                PrimaryBarcode = "4792024000024",
                CategoryId = catId,
                UnitId = unitId,
                SellingPriceMinor = 600
            },
            additionalBarcodes: new[] { "4792024000031" });

        // 1. Promote existing secondary barcode on Product B
        await prodSvc.SetPrimaryBarcodeSafeAsync(prodBId, "4792024000031");
        var prodBAfterPromote = (await prodRepo.GetByIdAsync(prodBId))!;
        Assert.Equal("4792024000031", prodBAfterPromote.PrimaryBarcode);
        var bCodes = await prodRepo.GetBarcodesAsync(prodBId);
        Assert.Equal(2, bCodes.Count);
        Assert.True(Assert.Single(bCodes, b => b.Barcode == "4792024000031").IsPrimary);
        Assert.False(Assert.Single(bCodes, b => b.Barcode == "4792024000024").IsPrimary);

        // 2. Collision via service throws DuplicateKeyException and preserves Product B's primary barcode
        await Assert.ThrowsAsync<DuplicateKeyException>(() =>
            prodSvc.SetPrimaryBarcodeSafeAsync(prodBId, "4792024000017"));
        Assert.Equal("4792024000031", (await prodRepo.GetByIdAsync(prodBId))!.PrimaryBarcode);

        // 3. Direct repository collision also rolls back atomically without clearing IsPrimary or PrimaryBarcode
        await Assert.ThrowsAsync<DuplicateKeyException>(() =>
            prodRepo.SetPrimaryBarcodeAsync(prodBId, "4792024000017"));
        var bCodesAfterFail = await prodRepo.GetBarcodesAsync(prodBId);
        Assert.Equal("4792024000031", (await prodRepo.GetByIdAsync(prodBId))!.PrimaryBarcode);
        Assert.True(Assert.Single(bCodesAfterFail, b => b.Barcode == "4792024000031").IsPrimary);
    }

    // -------------------------------------------------------------------------
    // INT-005: Corrupt Cache Treated as Miss + Transient Retry with Backoff
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Int005_CorruptCacheRow_TreatedAsMiss_FallsThroughToLiveProvider_AndRetriesWithBackoff()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var repo = new BarcodeIntelligenceRepository(_factory);
        const string validEan13 = "4792024000017";

        // Seed corrupt JSON payload into BarcodeLookupCache with future expiry
        await repo.SaveCacheAsync(new CachedBarcodeLookup(
            Barcode: validEan13,
            NormalizedGtin14: "04792024000017",
            Provider: "Open Food Facts",
            Status: BarcodeLookupCacheStatus.Found,
            ResponseJson: "{corrupt-not-valid-json",
            RetrievedAtUtc: DateTime.UtcNow,
            ExpiresAtUtc: DateTime.UtcNow.AddDays(10)));

        var port = GetFreeLoopbackPort();
        var baseUrl = $"http://127.0.0.1:{port}/api/v3/product/";
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        var attempts = 0;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var serverTask = Task.Run(async () =>
        {
            // Attempt 1 -> 503 transient failure; Attempt 2 -> 200 OK
            for (var i = 0; i < 2; i++)
            {
                var ctx = await listener.GetContextAsync();
                var attempt = Interlocked.Increment(ref attempts);
                if (attempt == 1)
                {
                    ctx.Response.StatusCode = 503;
                    ctx.Response.ContentLength64 = 0;
                    ctx.Response.Close();
                }
                else
                {
                    const string okJson = """
                        {
                          "status": 1,
                          "product": {
                            "code": "4792024000017",
                            "product_name": "Recovered Biscuit 200g",
                            "brands": "Maliban",
                            "quantity": "200 g"
                          }
                        }
                        """;
                    var bytes = Encoding.UTF8.GetBytes(okJson);
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes, cts.Token);
                    ctx.Response.Close();
                }
            }
        }, cts.Token);

        using var provider = new OpenFactsApiProvider("Open Food Facts", baseUrl, priority: 10, timeout: TimeSpan.FromSeconds(15));
        IExternalBarcodeLookupService svc = new BarcodeLookupOrchestrator(
            new IBarcodeLookupProvider[] { provider },
            repo,
            maxRetries: 2,
            retryDelayMs: 120);

        var sw = Stopwatch.StartNew();
        var info = await svc.LookupAsync(validEan13, cts.Token);
        sw.Stop();

        await serverTask;

        Assert.Equal(2, attempts);
        Assert.True(sw.ElapsedMilliseconds >= 80, $"Expected retry backoff delay >= 80ms, observed {sw.ElapsedMilliseconds}ms");
        Assert.NotNull(info);
        Assert.Equal("Recovered Biscuit 200g", info!.ProductName);

        // Cache entry should now be healed with valid JSON
        var healed = await repo.GetCacheAsync(validEan13, DateTime.UtcNow);
        Assert.NotNull(healed);
        Assert.Equal(BarcodeLookupCacheStatus.Found, healed!.Status);
        Assert.Contains("Recovered Biscuit 200g", healed.ResponseJson, StringComparison.Ordinal);
    }

    private static int GetFreeLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, true);
        }
        catch { }
    }
}

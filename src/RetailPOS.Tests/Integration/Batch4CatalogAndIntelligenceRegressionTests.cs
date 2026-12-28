using System.Net;
using System.Net.Sockets;
using System.Text;
using Dapper;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.External;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Batch4CatalogAndIntelligenceRegressionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Batch4CatalogAndIntelligenceRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_b4_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private async Task<(long AdminId, long CatId, long UnitId, ProductRepository ProdRepo, ProductService ProdSvc)> InitCatalogAsync()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catRepo = new CategoryRepository(_factory);
        var unitRepo = new UnitRepository(_factory);
        var prodRepo = new ProductRepository(_factory);
        var catId = (await catRepo.GetAllAsync())[0].CategoryId;
        var unitId = (await unitRepo.GetAllAsync()).First(u => u.Code == "PCS").UnitId;
        var prodSvc = new ProductService(prodRepo, catRepo, unitRepo);
        return (admin.UserId, catId, unitId, prodRepo, prodSvc);
    }

    // -------------------------------------------------------------------------
    // CAT-001: Unbounded Export & Picker Queries (>200 items) + Missing Barcode Filter
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Cat001_ExportAndPicker_ReturnOver200Products_AndFilterMissingBarcodesServerSide()
    {
        var (_, catId, unitId, _, prodSvc) = await InitCatalogAsync();

        var batch = new List<Product>(250);
        for (var i = 1; i <= 250; i++)
        {
            // First 40 products intentionally have NO barcode; remaining 210 have EAN-13
            var barcode = i <= 40 ? null : InternalBarcodeGenerator.GenerateEan13(i);
            batch.Add(new Product
            {
                ProductName = $"Catalog Item {i:D3}",
                Sku = $"CAT1-{i:D4}",
                PrimaryBarcode = barcode,
                CategoryId = catId,
                UnitId = unitId,
                CostPriceMinor = 1000,
                SellingPriceMinor = 1500
            });
        }

        var imported = await prodSvc.BulkImportProductsAsync(batch);
        Assert.Equal(250, imported);

        var exported = await prodSvc.GetAllForExportAsync();
        Assert.Equal(250, exported.Count);

        var pickerAll = await prodSvc.SearchAllForPickerAsync();
        Assert.Equal(250, pickerAll.Count);

        var pickerMissing = await prodSvc.SearchAllForPickerAsync(missingBarcodeOnly: true);
        Assert.Equal(40, pickerMissing.Count);
        Assert.All(pickerMissing, p => Assert.True(string.IsNullOrWhiteSpace(p.PrimaryBarcode)));

        var pickerFiltered = await prodSvc.SearchAllForPickerAsync(searchText: "CAT1-002", missingBarcodeOnly: true);
        Assert.Equal(10, pickerFiltered.Count); // CAT1-0020 .. CAT1-0029
    }

    // -------------------------------------------------------------------------
    // CAT-002: BulkImportProductsAsync Atomic Transaction & Rollback on Collision
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Cat002_BulkImport_CommitsCategoriesAndProductsAtomically_AndRollsBackOnAnyCollision()
    {
        var (_, catId, unitId, prodRepo, prodSvc) = await InitCatalogAsync();

        // Seed existing product with SKU "EXIST-SKU", EAN-13 "4792024000018" (GTIN-14: 04792024000018),
        // and an active unit conversion barcode "CASE-999"
        var existingId = await prodSvc.CreateProductAsync(new Product
        {
            ProductName = "Existing Anchor",
            Sku = "EXIST-SKU",
            PrimaryBarcode = "4792024000018",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = 1000,
            SellingPriceMinor = 1500
        });
        await new MultiUnitAndBundleRepository(_factory).AddUnitConversionAsync(existingId, unitId, "CASE-999", 10_000, 14000);

        // 1. Valid atomic import with brand-new category + 2 products succeeds
        var validCount = await prodSvc.BulkImportProductsAsync(
            new[]
            {
                new Product { ProductName = "Imported A", Sku = "IMP-A", PrimaryBarcode = "4792024000025", CategoryName = "Imported Snacks", UnitCode = "PCS", SellingPriceMinor = 500 },
                new Product { ProductName = "Imported B", Sku = "IMP-B", PrimaryBarcode = "4792024000032", CategoryName = "Imported Snacks", UnitCode = "PCS", SellingPriceMinor = 600 }
            },
            new[] { "Imported Snacks" });
        Assert.Equal(2, validCount);
        Assert.Contains(await prodSvc.GetCategoriesAsync(), c => c.Name == "Imported Snacks");

        // 2. Rollback cases: duplicate SKU, duplicate NormalizedGtin14 (0-padded 14-digit form of 4792024000018),
        //    and duplicate ProductUnitConversions.Barcode ("CASE-999")
        var collisionInputs = new[]
        {
            new Product { ProductName = "Dup SKU", Sku = "EXIST-SKU", PrimaryBarcode = "4792024000049", CategoryName = "Rollback Cat 1", UnitCode = "PCS", SellingPriceMinor = 500 },
            new Product { ProductName = "Dup GTIN14", Sku = "NEW-GTIN-1", PrimaryBarcode = "04792024000018", CategoryName = "Rollback Cat 2", UnitCode = "PCS", SellingPriceMinor = 500 },
            new Product { ProductName = "Dup Unit Conv", Sku = "NEW-UC-1", PrimaryBarcode = "CASE-999", CategoryName = "Rollback Cat 3", UnitCode = "PCS", SellingPriceMinor = 500 }
        };

        for (var i = 0; i < collisionInputs.Length; i++)
        {
            var rollbackCat = $"Rollback Cat {i + 1}";
            var batch = new[]
            {
                new Product { ProductName = "Clean Row Before Failure", Sku = $"CLEAN-{i}", PrimaryBarcode = $"47920240001{i}8", CategoryName = rollbackCat, UnitCode = "PCS", SellingPriceMinor = 500 },
                collisionInputs[i]
            };

            await Assert.ThrowsAsync<ValidationException>(() =>
                prodSvc.BulkImportProductsAsync(batch, new[] { rollbackCat }));

            // Neither the new category nor the clean first row was committed
            Assert.DoesNotContain(await prodSvc.GetCategoriesAsync(), c => c.Name == rollbackCat);
            Assert.Null(await prodRepo.GetBySkuAsync($"CLEAN-{i}"));
        }
    }

    // -------------------------------------------------------------------------
    // CAT-003: BarcodeExistsAsync (GTIN-14 + UnitConversions + excludeProductId) & Deterministic Lookup
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Cat003_BarcodeExists_ChecksGtin14AndUnitConversions_HonorsExclude_AndLookupIsDeterministic()
    {
        var (_, catId, unitId, prodRepo, prodSvc) = await InitCatalogAsync();

        var p1Id = await prodSvc.CreateProductAsync(new Product
        {
            ProductName = "Product One",
            Sku = "C3-1",
            PrimaryBarcode = "4792024000018", // NormalizedGtin14 = 04792024000018
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = 1000
        });
        await new MultiUnitAndBundleRepository(_factory).AddUnitConversionAsync(p1Id, unitId, "PACK-479", 6_000, 5500);

        // Collision via GTIN-14 form and via unit conversion barcode
        Assert.True(await prodRepo.BarcodeExistsAsync("04792024000018", excludeProductId: null));
        Assert.True(await prodRepo.BarcodeExistsAsync("PACK-479", excludeProductId: null));

        // Self-exclusion succeeds
        Assert.False(await prodRepo.BarcodeExistsAsync("04792024000018", excludeProductId: p1Id));
        Assert.False(await prodRepo.BarcodeExistsAsync("PACK-479", excludeProductId: p1Id));

        // Another product ID still sees collision
        var p2Id = await prodSvc.CreateProductAsync(new Product
        {
            ProductName = "Product Two",
            Sku = "C3-2",
            PrimaryBarcode = "4792024000025",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = 1000
        });
        Assert.True(await prodRepo.BarcodeExistsAsync("04792024000018", excludeProductId: p2Id));
        Assert.True(await prodRepo.BarcodeExistsAsync("PACK-479", excludeProductId: p2Id));

        // Deterministic GetByBarcodeAsync (lowest ProductId ASC) if legacy duplicate rows exist
        await using (var conn = await _factory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                "UPDATE Products SET PrimaryBarcode = 'DUP-SHARED' WHERE ProductId IN (@P1, @P2);",
                new { P1 = p1Id, P2 = p2Id });
        }

        var firstLookup = await prodRepo.GetByBarcodeAsync("DUP-SHARED");
        var secondLookup = await prodRepo.GetByBarcodeAsync("DUP-SHARED");
        Assert.NotNull(firstLookup);
        Assert.Equal(p1Id, firstLookup!.ProductId);
        Assert.Equal(p1Id, secondLookup!.ProductId);
    }

    // -------------------------------------------------------------------------
    // INT-002: HTTP 429 Transient Error Does Not Negative-Cache & Succeeds on Retry
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Int002_Http429FromOpenFacts_ThrowsHttpRequestException_SkipsNegativeCache_AndSucceedsWhen200()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var repo = new BarcodeIntelligenceRepository(_factory);
        const string validEan13 = "4792024000017"; // Check digit 7 is valid per GS1 Mod-10

        var port = GetFreeLoopbackPort();
        var baseUrl = $"http://127.0.0.1:{port}/api/v3/product/";
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        var return429 = true;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var serverTask = Task.Run(async () =>
        {
            // Expect 3 requests: 1 direct LookupAsync (429), 1 orchestrator call (429), 1 orchestrator retry (200)
            for (var i = 0; i < 3; i++)
            {
                var ctx = await listener.GetContextAsync();
                if (Volatile.Read(ref return429))
                {
                    ctx.Response.StatusCode = 429;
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
                            "product_name": "Ceylon Ginger Biscuit 100g",
                            "brands": "Munchee",
                            "quantity": "100 g"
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

        // 1. Direct provider throws HttpRequestException on 429
        await Assert.ThrowsAsync<HttpRequestException>(() => provider.LookupAsync(validEan13, cts.Token));

        // 2. Orchestrator (maxRetries = 0) experiences transient 429 and does NOT write a 7-day NotFound cache row
        var orchestrator = new BarcodeLookupOrchestrator(new IBarcodeLookupProvider[] { provider }, repo, maxRetries: 0);
        var failResult = await orchestrator.LookupDetailedAsync(validEan13, forceRefresh: false, cts.Token);
        Assert.Null(failResult.Product);
        Assert.Null(await repo.GetCacheAsync(validEan13, DateTime.UtcNow));

        // 3. Server recovers to 200 OK -> next call without forceRefresh succeeds!
        Volatile.Write(ref return429, false);
        var okResult = await orchestrator.LookupDetailedAsync(validEan13, forceRefresh: false, cts.Token);
        Assert.NotNull(okResult.Product);
        Assert.False(okResult.FromCache);
        Assert.Equal("Ceylon Ginger Biscuit 100g", okResult.Product!.ProductName);

        await serverTask;
    }

    // -------------------------------------------------------------------------
    // INT-003: ProductExternalMetadata Manual Lock Guard Across Merged Providers
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Int003_SaveExternalMetadata_BlocksOverwriteWhenLockedUnderDifferentProviderString()
    {
        var (_, catId, unitId, _, prodSvc) = await InitCatalogAsync();
        var intelRepo = new BarcodeIntelligenceRepository(_factory);

        var pid = await prodSvc.CreateProductAsync(new Product
        {
            ProductName = "Locked Metadata Item",
            Sku = "LOCK-1",
            PrimaryBarcode = "4792024000018",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = 500
        });

        await intelRepo.SaveExternalMetadataAsync(new ProductExternalMetadataRecord
        {
            ProductId = pid,
            Provider = "Open Food Facts",
            Brand = "Verified Manual Brand",
            GenericName = "Manual Generic Name",
            IsManuallyLocked = true,
            RetrievedAtUtc = DateTime.UtcNow
        });

        // Attempt automatic overwrite with a merged provider string & IsManuallyLocked = false
        await intelRepo.SaveExternalMetadataAsync(new ProductExternalMetadataRecord
        {
            ProductId = pid,
            Provider = "Open Food Facts + UPCitemdb",
            Brand = "Overwritten Brand",
            GenericName = "Overwritten Generic",
            IsManuallyLocked = false,
            RetrievedAtUtc = DateTime.UtcNow
        });

        var records = await intelRepo.GetExternalMetadataForProductAsync(pid);
        var only = Assert.Single(records);
        Assert.Equal("Open Food Facts", only.Provider);
        Assert.Equal("Verified Manual Brand", only.Brand);
        Assert.True(only.IsManuallyLocked);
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

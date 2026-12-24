using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Backup;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;
using RetailPOS.Updater;
using RetailPOS.Updater.Verification;

namespace RetailPOS.Tests.Integration;

public sealed class Milestone0RegressionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Milestone0RegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_m0_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task CustomerReturn_ValidatesRemainingQty_ProratesDiscounts_RestocksOriginalBatch_SetsFullyReturned_AndFixesReports()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync()).First(u => u.Code == "PCS").UnitId;

        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);
        var reports = new ReportRepository(_factory);
        var returnSvc = new SalesReturnService(salesRepo, invRepo);

        var productId = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Olive Oil 1L",
            Sku = "OIL-01",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(600m),
            SellingPriceMinor = Money.ToMinorUnits(1000m)
        }, Array.Empty<string>());
        var product = (await prodRepo.GetByIdAsync(productId))!;

        var today = new DateTime(2026, 8, 10);
        var dateStr = today.ToString("yyyy-MM-dd");

        var batchA = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "OIL-A",
            ProductId = productId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(2),
            UnitCostMinor = Money.ToMinorUnits(600m),
            ExpiryDate = today.AddDays(30)
        }, admin.UserId);

        // Sell 2 @ 1000 = 2000, apply 10% bill discount -> total 1800, pay 2000 cash -> change 200
        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(2));
        cart.SetBillDiscount(DiscountType.Percentage, 10m);

        var checkout = await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            cart,
            new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(2000m)) },
            admin.UserId,
            "Admin",
            idempotencyKey: "M0-IDEM-1",
            localNow: today);

        // BUG-04: Cash payment report must exclude the Rs. 200 change (net Cash = Rs. 1800).
        var paymentReport = await reports.GetPaymentReportAsync(dateStr, dateStr);
        var cashRow = Assert.Single(paymentReport, r => r.Method == PaymentMethod.Cash);
        Assert.Equal(Money.ToMinorUnits(1800m), cashRow.TotalMinor);

        // BUG-06: Idempotency replay populates SaleId, ReceiptNumber, and TotalCogsMinor on passed Sale object.
        var replaySale = new Sale
        {
            TransactionId = Guid.NewGuid().ToString("N"),
            ReceiptNumber = string.Empty,
            IdempotencyKey = "M0-IDEM-1",
            SaleDateLocal = dateStr,
            CashierUserId = admin.UserId
        };
        var replayId = await salesRepo.CommitSaleAtomicAsync(replaySale, today);
        Assert.Equal(checkout.Sale.SaleId, replayId);
        Assert.Equal(checkout.Sale.SaleId, replaySale.SaleId);
        Assert.Equal(checkout.Sale.ReceiptNumber, replaySale.ReceiptNumber);
        Assert.Equal(checkout.Sale.TotalCogsMinor, replaySale.TotalCogsMinor);

        var savedSale = (await salesRepo.GetByIdAsync(checkout.Sale.SaleId))!;
        var savedItem = savedSale.Items[0];

        // Return 1 unit (Acceptable) -> discount-prorated refund = Rs. 900, restocks batchA to 1.
        await returnSvc.ProcessCustomerReturnAsync(
            savedSale, savedItem, Quantity.ToMilliUnits(1), ItemInspectionStatus.Acceptable, "Changed mind", admin.UserId, today);
        Assert.Equal(Quantity.ToMilliUnits(1), (await invRepo.GetBatchByIdAsync(batchA))!.RemainingQuantityMilli);
        Assert.Equal(SaleStatus.PartiallyReturned, (await salesRepo.GetByIdAsync(savedSale.SaleId))!.Status);

        // BUG-05: Daily sales, product sales, and KPIs must all agree (Net = 900, COGS = 600, Profit = 300).
        var kpis = await reports.GetKpisForRangeAsync(dateStr, dateStr, today);
        Assert.Equal(Money.ToMinorUnits(300m), kpis.GrossProfitMinor);
        var daily = Assert.Single(await reports.GetDailySalesReportAsync(dateStr, dateStr));
        Assert.Equal(Money.ToMinorUnits(900m), daily.NetSalesMinor);
        Assert.Equal(Money.ToMinorUnits(600m), daily.CogsMinor);
        Assert.Equal(Money.ToMinorUnits(300m), daily.GrossProfitMinor);
        var prodReport = Assert.Single(await reports.GetProductSalesReportAsync(dateStr, dateStr));
        Assert.Equal(Quantity.ToMilliUnits(1), prodReport.QuantitySoldMilli);
        Assert.Equal(Money.ToMinorUnits(900m), prodReport.NetSalesMinor);
        Assert.Equal(Money.ToMinorUnits(300m), prodReport.GrossProfitMinor);

        // BUG-01: Returning 2 when only 1 remains must fail.
        await Assert.ThrowsAsync<ValidationException>(() =>
            returnSvc.ProcessCustomerReturnAsync(
                savedSale, savedItem, Quantity.ToMilliUnits(2), ItemInspectionStatus.Acceptable, "Too many", admin.UserId, today));

        // Return the last 1 unit -> BUG-15: sale status transitions to FullyReturned.
        await returnSvc.ProcessCustomerReturnAsync(
            savedSale, savedItem, Quantity.ToMilliUnits(1), ItemInspectionStatus.Acceptable, "Final unit", admin.UserId, today);
        Assert.Equal(SaleStatus.FullyReturned, (await salesRepo.GetByIdAsync(savedSale.SaleId))!.Status);
        Assert.Equal(Quantity.ToMilliUnits(2), (await invRepo.GetBatchByIdAsync(batchA))!.RemainingQuantityMilli);
    }

    [Fact]
    public async Task SupplierReturn_BlocksNegativeStock_AndPrimaryBarcodeClearResetsFlag()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);
        var returnSvc = new SalesReturnService(salesRepo, invRepo);

        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Rice 5kg",
            Sku = "RICE-01",
            PrimaryBarcode = "4799999000011",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(1200m)
        }, Array.Empty<string>());

        var batchId = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "R-01",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(3),
            UnitCostMinor = Money.ToMinorUnits(900m)
        }, admin.UserId);
        var batch = (await invRepo.GetBatchByIdAsync(batchId))!;

        // BUG-02: Returning 4 from a batch with 3 must fail and leave stock at 3.
        await Assert.ThrowsAsync<InsufficientStockException>(() =>
            returnSvc.ProcessSupplierReturnAsync(batch, Quantity.ToMilliUnits(4), "Over return", admin.UserId));
        Assert.Equal(Quantity.ToMilliUnits(3), (await invRepo.GetBatchByIdAsync(batchId))!.RemainingQuantityMilli);

        // BUG-14: Clearing PrimaryBarcode resets IsPrimary in Barcodes table.
        var p = (await prodRepo.GetByIdAsync(pid))!;
        p.PrimaryBarcode = null;
        await prodRepo.UpdateAsync(p);
        var barcodes = await prodRepo.GetBarcodesAsync(pid);
        Assert.All(barcodes, b => Assert.False(b.IsPrimary));
    }

    [Fact]
    public async Task ConcurrentCheckouts_ForLastUnit_AllowExactlyOneSale()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);

        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Last Item",
            Sku = "LAST-1",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(500m)
        }, Array.Empty<string>());
        var product = (await prodRepo.GetByIdAsync(pid))!;

        var batchId = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "LAST-B1",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(1),
            UnitCostMinor = Money.ToMinorUnits(300m)
        }, admin.UserId);

        async Task<bool> TrySellLastUnitAsync(string idemKey)
        {
            var cart = new CartService();
            cart.AddProduct(product, Quantity.ToMilliUnits(1));
            try
            {
                await new CheckoutService(salesRepo).CompleteCheckoutAsync(
                    cart,
                    new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(500m)) },
                    admin.UserId,
                    "Admin",
                    idempotencyKey: idemKey);
                return true;
            }
            catch (InsufficientStockException)
            {
                return false;
            }
        }

        var results = await Task.WhenAll(TrySellLastUnitAsync("CONC-1"), TrySellLastUnitAsync("CONC-2"));
        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(1, results.Count(r => !r));
        Assert.Equal(0, (await invRepo.GetBatchByIdAsync(batchId))!.RemainingQuantityMilli);
    }

    [Fact]
    public async Task BackupRetention_PrunesOldestFiles_AndReceiptSequenceHandlesGaps()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var salesRepo = new SalesRepository(_factory);

        // BUG-07: Sequence uses MAX suffix, not COUNT(*).
        await using (var conn = await _factory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO Sales (TransactionId, ReceiptNumber, StoreId, TerminalId, IdempotencyKey, SaleDate, CreatedAtUtc, CashierUserId)
                VALUES ('tx1', 'TERM-01-20260901-00005', 'STORE-01', 'TERM-01', 'k1', '2026-09-01', @Now, @Uid);
                """,
                new { Now = DateTime.UtcNow.ToString("O"), Uid = admin.UserId });
        }
        var next = await salesRepo.GenerateNextReceiptNumberAsync("TERM-01", "2026-09-01");
        Assert.Equal("TERM-01-20260901-00006", next);

        // Backup retention prunes oldest files cleanly.
        var backupSvc = new SqliteBackupService(_factory);
        var dir = Path.Combine(_tempDir, "daily");
        Directory.CreateDirectory(dir);
        for (var i = 1; i <= 4; i++)
            await File.WriteAllTextAsync(Path.Combine(dir, $"retailpos_daily_2026010{i}_120000.db"), "x");
        var pruned = backupSvc.PruneOldBackups(dir, "daily", retainCount: 2);
        Assert.Equal(2, pruned);
        Assert.Equal(2, Directory.GetFiles(dir, "retailpos_daily_*.db").Length);
    }

    [Fact]
    public void UpdateApplier_VerifiesSignature_BlocksZipSlip_AndAppliesValidPackage()
    {
        using var rsa = RSA.Create(2048);
        var pubPem = rsa.ExportRSAPublicKeyPem();
        var privPem = rsa.ExportRSAPrivateKeyPem();

        var workDir = Path.Combine(_tempDir, "upd");
        var installDir = Path.Combine(workDir, "install");
        Directory.CreateDirectory(installDir);
        File.WriteAllText(Path.Combine(installDir, "app.txt"), "v1");
        var dbPath = Path.Combine(workDir, "retailpos.db");
        File.WriteAllText(dbPath, "db-v1");
        var pubPath = Path.Combine(workDir, "pub.pem");
        File.WriteAllText(pubPath, pubPem);

        // 1. Valid update package applies cleanly.
        var goodZip = Path.Combine(workDir, "good.zip");
        using (var zip = ZipFile.Open(goodZip, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("app.txt");
            using var w = new StreamWriter(entry.Open());
            w.Write("v2");
        }
        var goodBytes = File.ReadAllBytes(goodZip);
        var goodSig = Convert.ToBase64String(rsa.SignData(goodBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var goodManifest = new UpdateManifest("XONIT", "stable", "2.0.0", "1.0.0", "notes", "", PackageVerifier.ComputeSha256Hex(goodBytes), goodSig);
        var goodManifestPath = Path.Combine(workDir, "good_manifest.json");
        File.WriteAllText(goodManifestPath, JsonSerializer.Serialize(goodManifest));

        var ok = UpdateApplier.ApplyUpdate(goodManifestPath, goodZip, pubPath, installDir, dbPath, skipProcessCheck: true);
        Assert.Equal(0, ok.ExitCode);
        Assert.Equal("v2", File.ReadAllText(Path.Combine(installDir, "app.txt")));

        // 2. Zip-slip entry triggers automatic rollback leaving v2 intact.
        var badZip = Path.Combine(workDir, "bad.zip");
        using (var zip = ZipFile.Open(badZip, ZipArchiveMode.Create))
        {
            var okEntry = zip.CreateEntry("app.txt");
            using (var w = new StreamWriter(okEntry.Open())) w.Write("v3-partial");
            var evil = zip.CreateEntry("../escape.txt");
            using (var w = new StreamWriter(evil.Open())) w.Write("pwn");
        }
        var badBytes = File.ReadAllBytes(badZip);
        var badSig = Convert.ToBase64String(rsa.SignData(badBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var badManifest = new UpdateManifest("XONIT", "stable", "3.0.0", "1.0.0", "notes", "", PackageVerifier.ComputeSha256Hex(badBytes), badSig);
        var badManifestPath = Path.Combine(workDir, "bad_manifest.json");
        File.WriteAllText(badManifestPath, JsonSerializer.Serialize(badManifest));

        var rolledBack = UpdateApplier.ApplyUpdate(badManifestPath, badZip, pubPath, installDir, dbPath, skipProcessCheck: true);
        Assert.Equal(5, rolledBack.ExitCode);
        Assert.Equal("v2", File.ReadAllText(Path.Combine(installDir, "app.txt")));
        Assert.False(File.Exists(Path.Combine(workDir, "escape.txt")));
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

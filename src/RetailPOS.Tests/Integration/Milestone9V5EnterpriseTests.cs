using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Hardware;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Milestone9V5EnterpriseTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Milestone9V5EnterpriseTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_v5_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task ElectronicJournal_HashChainVerifies_DetectsTampering_AndExportsYearlyArchive()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var ej = new ElectronicJournalRepository(_factory);

        var e1 = await ej.AppendAsync("Sale", "TERM-01", 1, "REC-0001", new { TotalMinor = 15000 });
        var e2 = await ej.AppendAsync("PriceOverride", "TERM-01", 1, "SKU-1", new { NewPriceMinor = 12000 });
        var e3 = await ej.AppendAsync("VoidSale", "TERM-01", 1, "REC-0001", new { Reason = "Customer cancelled" });

        Assert.Equal(1, e1.SequenceNumber);
        Assert.Equal(ElectronicJournalRepository.GenesisHash, e1.PrevHash);
        Assert.Equal(e1.EntryHash, e2.PrevHash);
        Assert.Equal(e2.EntryHash, e3.PrevHash);

        var okResult = await ej.VerifyChainAsync();
        Assert.True(okResult.IsValid);
        Assert.Equal(3, okResult.EntriesChecked);

        var archivePath = Path.Combine(_tempDir, $"ej_{DateTime.UtcNow.Year}.jsonl");
        var exported = await ej.ExportYearlyArchiveAsync(DateTime.UtcNow.Year, archivePath);
        Assert.Equal(3, exported);
        Assert.Equal(3, File.ReadAllLines(archivePath).Length);

        // Tamper row #2 directly in SQLite
        await using (var conn = await _factory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                "UPDATE ElectronicJournal SET PayloadJson = '{\"NewPriceMinor\":99999}' WHERE SequenceNumber = 2;");
        }

        var tamperedResult = await ej.VerifyChainAsync();
        Assert.False(tamperedResult.IsValid);
        Assert.Equal(2, tamperedResult.EntriesChecked);
        Assert.Contains("Tampering", tamperedResult.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TaxCalculator_Calculates18PercentVat_ValidatesTin_AndFormatsMonthlySerial()
    {
        // Tax-exclusive: Rs. 1,000.00 + 18% = Rs. 1,180.00
        var excl = TaxCalculator.Calculate(100_000, TaxCalculator.StandardVatBasisPoints, isTaxInclusive: false);
        Assert.Equal(100_000, excl.NetExclVatMinor);
        Assert.Equal(18_000, excl.VatMinor);
        Assert.Equal(118_000, excl.GrossInclVatMinor);

        // Tax-inclusive: Rs. 1,180.00 -> Net Rs. 1,000.00 + VAT Rs. 180.00
        var incl = TaxCalculator.Calculate(118_000, TaxCalculator.StandardVatBasisPoints, isTaxInclusive: true);
        Assert.Equal(100_000, incl.NetExclVatMinor);
        Assert.Equal(18_000, incl.VatMinor);
        Assert.Equal(118_000, incl.GrossInclVatMinor);

        Assert.True(TaxCalculator.IsValidSriLankaTin("123456789"));
        Assert.False(TaxCalculator.IsValidSriLankaTin("12345"));
        Assert.False(TaxCalculator.IsValidSriLankaTin("12345678A"));
        Assert.False(TaxCalculator.IsValidSriLankaTin(null));

        var serial = TaxCalculator.FormatMonthlyTaxInvoiceSerial(new DateTime(2026, 12, 15), "smrt", 1);
        Assert.Equal("26DEC_SMRT_00001", serial);
    }

    [Fact]
    public async Task ZReportRepository_AllocatesMonthlySerial_AndPersistsZReportWithEjAnchor()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var ej = new ElectronicJournalRepository(_factory);
        var zRepo = new ZReportRepository(_factory, ej);

        var s1 = await zRepo.AllocateMonthlyTaxInvoiceSerialAsync(new DateTime(2026, 12, 1), "SMRT");
        var s2 = await zRepo.AllocateMonthlyTaxInvoiceSerialAsync(new DateTime(2026, 12, 2), "SMRT");
        var jan = await zRepo.AllocateMonthlyTaxInvoiceSerialAsync(new DateTime(2027, 1, 1), "SMRT");

        Assert.Equal("26DEC_SMRT_00001", s1);
        Assert.Equal("26DEC_SMRT_00002", s2);
        Assert.Equal("27JAN_SMRT_00001", jan);

        // Seed a completed sale for today
        var todayStr = DateTime.Today.ToString("yyyy-MM-dd");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Sugar 1kg",
            Sku = "SUG-1",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(250m)
        }, Array.Empty<string>());
        await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "B1",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10),
            UnitCostMinor = Money.ToMinorUnits(200m)
        }, admin.UserId);

        var cart = new CartService();
        cart.AddProduct((await prodRepo.GetByIdAsync(pid))!, Quantity.ToMilliUnits(2));
        var checkout = new CheckoutService(new SalesRepository(_factory));
        await checkout.CompleteCheckoutAsync(
            cart,
            new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(500m)) },
            admin.UserId,
            "Admin");

        var x = await zRepo.BuildXReportAsync(todayStr);
        Assert.Equal(Money.ToMinorUnits(500m), x.NetSalesMinor);

        var z = await zRepo.CloseAndSaveZReportAsync(
            todayStr,
            "TERM-01",
            null,
            admin.UserId,
            actualCashMinor: Money.ToMinorUnits(495m),
            expectedCashMinor: Money.ToMinorUnits(500m));

        Assert.StartsWith("Z-TERM-01-", z.ZReportNumber);
        Assert.Equal(Money.ToMinorUnits(-5m), z.VarianceMinor);

        var journal = await ej.GetRecentAsync(5);
        Assert.Contains(journal, j => j.EventType == "ZReport" && j.ReferenceNumber == z.ZReportNumber);
        Assert.True((await ej.VerifyChainAsync()).IsValid);
    }

    [Fact]
    public void Exporters_RamisJson_HtmlReport_AndCsvDryRunValidation()
    {
        var ramis = new RamisComplianceExporter();
        var json = ramis.ExportJsonBundle(new[]
        {
            new FiscalInvoicePayload(
                "XONIT Mart", "123456789", "ABC Ltd", "987654321",
                "26DEC_SMRT_00001", "TERM-01-20261215-00001", "2026-12-15",
                100_000, 18_000, 118_000, "LKR", "ABCDEF123456")
        }, DateTime.UtcNow);

        using var doc = JsonDocument.Parse(json);
        Assert.Equal("IRD-RAMIS-1.0", doc.RootElement.GetProperty("SchemaVersion").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("InvoiceCount").GetInt32());
        Assert.Equal(180.00m, doc.RootElement.GetProperty("TotalVatLkr").GetDecimal());

        var html = HtmlReportExporter.BuildTableReportHtml(
            "XONIT Mart", "123456789", "Daily Sales", "2026-12-15",
            new[] { "SKU", "Amount" },
            new[] { new[] { "A1", "Rs. 100.00" } },
            new[] { ("Total", "Rs. 100.00") });
        var htmlPath = Path.Combine(_tempDir, "report.html");
        HtmlReportExporter.WriteHtmlFile(htmlPath, html);
        var savedHtml = File.ReadAllText(htmlPath);
        Assert.Contains("TIN: 123456789", savedHtml);
        Assert.Contains("Rs. 100.00", savedHtml);

        const string csv = """
            SKU,ProductName,Barcode,Category,Unit,CostPrice,SellingPrice,ReorderLevel
            SKU-100,"Tea, Premium 200g",479100000001,Beverages,PCS,400.00,520.00,10
            SKU-100,Duplicate Sku,479100000002,Beverages,PCS,100,150,5
            SKU-101,Duplicate Barcode,479100000001,Beverages,PCS,100,150,5
            SKU-102,Bad Price,,General,PCS,-10,20,1
            """;
        var res = CsvProductImportService.ParseAndValidate(csv);
        Assert.Single(res.ValidRows);
        Assert.Equal("Tea, Premium 200g", res.ValidRows[0].ProductName);
        Assert.Equal(3, res.Errors.Count);
    }

    [Fact]
    public async Task MultiUnitBundleAndFts5_ConversionsBundlesAndFullTextSearchWork()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var muRepo = new MultiUnitAndBundleRepository(_factory);

        var biscuitId = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Munchee Cream Cracker",
            Sku = "BIS-01",
            PrimaryBarcode = "47920001",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(280m)
        }, Array.Empty<string>());

        var hamperId = await prodRepo.CreateAsync(new Product
        {
            ProductName = "New Year Gift Hamper",
            Sku = "HMP-01",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(1500m)
        }, Array.Empty<string>());

        // 1 CASE = 24 base units (24000 milli)
        var convId = await muRepo.AddUnitConversionAsync(biscuitId, unitId, "47920001CASE", 24_000, Money.ToMinorUnits(6500m), isDefaultPurchase: true);
        var baseQty = await muRepo.ConvertToBaseQuantityMilliAsync(convId, 2_000); // 2 cases -> 48 pcs
        Assert.Equal(48_000, baseQty);

        await muRepo.AddBundleComponentAsync(hamperId, biscuitId, 3_000);
        var comps = await muRepo.GetBundleComponentsAsync(hamperId);
        Assert.Single(comps);
        Assert.Equal((biscuitId, 3_000L), comps[0]);

        // Proves SQLite FTS5 virtual table + triggers work in bundled e_sqlite3
        var ftsHits = await muRepo.SearchProductIdsFtsAsync("Munchee Cracker");
        Assert.Contains(biscuitId, ftsHits);
    }

    [Fact]
    public void Security_Aes256GcmBackup_IntegrityManifest_AndHealthEvaluation()
    {
        var src = Path.Combine(_tempDir, "sample.db");
        var enc = Path.Combine(_tempDir, "sample.db.xnbk");
        var dec = Path.Combine(_tempDir, "sample_dec.db");
        File.WriteAllText(src, "SQLite format 3 TEST PAYLOAD");

        EncryptedBackupService.EncryptFile(src, enc, "StrongPass!2026");
        EncryptedBackupService.DecryptFile(enc, dec, "StrongPass!2026");
        Assert.Equal(File.ReadAllText(src), File.ReadAllText(dec));

        Assert.ThrowsAny<CryptographicException>(() =>
            EncryptedBackupService.DecryptFile(enc, Path.Combine(_tempDir, "bad.db"), "WrongPassword"));

        var manifest = IntegrityManifestVerifier.GenerateManifestJson(_tempDir, new[] { "sample.db" });
        Assert.True(IntegrityManifestVerifier.VerifyManifest(_tempDir, manifest).IsValid);

        File.AppendAllText(src, "TAMPERED");
        var tampered = IntegrityManifestVerifier.VerifyManifest(_tempDir, manifest);
        Assert.False(tampered.IsValid);
        Assert.Contains("Hash mismatch", tampered.Mismatches[0]);

        Assert.True(EncryptedBackupService.EvaluateHealth(DateTime.UtcNow.AddHours(-2), DateTime.UtcNow, 24).IsHealthy);
        Assert.False(EncryptedBackupService.EvaluateHealth(DateTime.UtcNow.AddHours(-30), DateTime.UtcNow, 24).IsHealthy);
        Assert.False(EncryptedBackupService.EvaluateHealth(null, DateTime.UtcNow, 24).IsHealthy);
    }

    [Fact]
    public void EnterpriseScaleParser_ParsesMtSicsAndCas_DetectsStabilityAndAppliesTare()
    {
        var mtStable = EnterpriseScaleParser.Parse("S S      1.250 kg", "AUTO", tareKg: 0.050m);
        Assert.True(mtStable.IsValid);
        Assert.True(mtStable.IsStable);
        Assert.Equal("MT-SICS", mtStable.Protocol);
        Assert.Equal(1.250m, mtStable.GrossWeightKg);
        Assert.Equal(1.200m, mtStable.NetWeightKg);

        var mtDynamic = EnterpriseScaleParser.Parse("S D      0.840 kg", "AUTO");
        Assert.True(mtDynamic.IsValid);
        Assert.False(mtDynamic.IsStable);
        Assert.Equal("MT-SICS", mtDynamic.Protocol);

        var casStable = EnterpriseScaleParser.Parse("ST,GS,+002.500kg", "AUTO", tareKg: 0.100m);
        Assert.True(casStable.IsValid);
        Assert.True(casStable.IsStable);
        Assert.Equal("CAS", casStable.Protocol);
        Assert.Equal(2.400m, casStable.NetWeightKg);

        var casUnstable = EnterpriseScaleParser.Parse("US,GS,+002.510kg", "AUTO");
        Assert.True(casUnstable.IsValid);
        Assert.False(casUnstable.IsStable);
        Assert.Equal("CAS", casUnstable.Protocol);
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

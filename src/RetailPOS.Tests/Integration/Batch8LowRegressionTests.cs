using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Hardware;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;
using RetailPOS.Updater;
using RetailPOS.Updater.Verification;

namespace RetailPOS.Tests.Integration;

public sealed class Batch8LowRegressionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Batch8LowRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_b8_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private static int GetFreeLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    private async Task<(long AdminId, long CatId, long UnitId, long SupplierId, long ProductId)> SeedPurchasingContextAsync()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync()).First(u => u.Code == "PCS").UnitId;
        var invRepo = new InventoryRepository(_factory);
        var prodRepo = new ProductRepository(_factory);

        var supplierId = await invRepo.CreateSupplierAsync(new Supplier { Name = "Batch 8 Supplier" });
        var productId = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Batch 8 Tea Pack",
            Sku = "B8-TEA-1",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(150m),
            SellingPriceMinor = Money.ToMinorUnits(220m)
        }, Array.Empty<string>());

        return (admin.UserId, catId, unitId, supplierId, productId);
    }

    // -------------------------------------------------------------------------
    // DB-002: Migration 023 Creates Expected Foreign-Key & Lookup Indexes
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Db002_Migration023_AppliesCleanlyOnFreshDb_AndCreatesExpectedIndexes()
    {
        var runner = new DatabaseMigrationRunner(_factory);
        var firstCount = await runner.MigrateAsync();
        Assert.True(firstCount >= 23, $"Expected at least 23 migrations applied, got {firstCount}");
        Assert.Equal(0, await runner.MigrateAsync());

        await using var conn = await _factory.OpenConnectionAsync();

        var versions = (await conn.QueryAsync<string>("SELECT Version FROM DatabaseMigrations;"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("023", versions);

        var indexes = (await conn.QueryAsync<(string Name, string TableName)>(
            "SELECT name AS Name, tbl_name AS TableName FROM sqlite_master WHERE type = 'index' AND name IS NOT NULL;"))
            .ToDictionary(x => x.Name, x => x.TableName, StringComparer.OrdinalIgnoreCase);

        var expectedIndexes = new (string IndexName, string TableName, string FirstColumn)[]
        {
            ("idx_returnitems_return", "ReturnItems", "ReturnId"),
            ("idx_returnitems_saleitem", "ReturnItems", "SaleItemId"),
            ("idx_returnitems_product", "ReturnItems", "ProductId"),
            ("idx_returnitems_batch", "ReturnItems", "BatchId"),
            ("idx_returns_supplier", "Returns", "SupplierId"),
            ("idx_purchases_supplier", "Purchases", "SupplierId"),
            ("idx_purchaseitems_purchase", "PurchaseItems", "PurchaseId"),
            ("idx_purchaseitems_product", "PurchaseItems", "ProductId"),
            ("idx_batches_purchase", "StockBatches", "PurchaseId"),
            ("idx_batches_supplier", "StockBatches", "SupplierId"),
            ("idx_batches_location", "StockBatches", "LocationId"),
            ("idx_movements_product", "StockMovements", "ProductId"),
            ("idx_movements_batch", "StockMovements", "BatchId"),
            ("idx_grn_purchase", "GoodsReceipts", "PurchaseId"),
            ("idx_grnitems_grn", "GoodsReceiptItems", "GoodsReceiptId"),
            ("idx_supplierinvoices_purchase", "SupplierInvoices", "PurchaseId"),
            ("idx_supplierinvoices_supplier", "SupplierInvoices", "SupplierId"),
            ("idx_supplierpayments_invoice", "SupplierPayments", "InvoiceId"),
            ("idx_auditlogs_user", "AuditLogs", "UserId")
        };

        foreach (var (indexName, tableName, firstCol) in expectedIndexes)
        {
            Assert.True(indexes.TryGetValue(indexName, out var actualTable), $"Missing index '{indexName}'.");
            Assert.Equal(tableName, actualTable);

            var pragmaList = (await conn.QueryAsync<dynamic>($"PRAGMA index_list('{tableName}');")).ToList();
            Assert.Contains(pragmaList, row => string.Equals((string)row.name, indexName, StringComparison.OrdinalIgnoreCase));

            var pragmaCols = (await conn.QueryAsync<dynamic>($"PRAGMA index_info('{indexName}');")).ToList();
            Assert.NotEmpty(pragmaCols);
            Assert.Equal(firstCol, (string)pragmaCols[0].name);
        }
    }

    [Fact]
    public async Task Db002_Migration023_UpgradesPre023DatabaseWithExistingRows_AndQueryPlansUseIndexes()
    {
        var infraAsm = typeof(DatabaseMigrationRunner).Assembly;
        const string prefix = "RetailPOS.Infrastructure.Migrations.";
        var pre023Scripts = infraAsm.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal)
            .Select(n =>
            {
                var fileName = n[prefix.Length..^4];
                var idx = fileName.IndexOf('_');
                var ver = idx > 0 ? fileName[..idx] : fileName;
                var desc = idx > 0 ? fileName[(idx + 1)..].Replace('_', ' ') : fileName;
                return (Name: n, Version: ver, Description: desc);
            })
            .Where(x => string.CompareOrdinal(x.Version, "023") < 0)
            .ToList();

        await using (var conn = await _factory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync("""
                CREATE TABLE IF NOT EXISTS DatabaseMigrations (
                    Version TEXT PRIMARY KEY,
                    Description TEXT NOT NULL,
                    AppliedAtUtc TEXT NOT NULL
                );
                """);

            foreach (var script in pre023Scripts)
            {
                using var stream = infraAsm.GetManifestResourceStream(script.Name)!;
                using var reader = new StreamReader(stream);
                var sql = await reader.ReadToEndAsync();
                await using var tx = await conn.BeginTransactionAsync();
                await conn.ExecuteAsync(sql, transaction: tx);
                await conn.ExecuteAsync(
                    "INSERT INTO DatabaseMigrations (Version, Description, AppliedAtUtc) VALUES (@Version, @Description, @AppliedAtUtc);",
                    new { script.Version, script.Description, AppliedAtUtc = DateTime.UtcNow.ToString("O") },
                    transaction: tx);
                await tx.CommitAsync();
            }
        }

        // Seed rows before applying migration 023
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync()).First(u => u.Code == "PCS").UnitId;
        var invRepo = new InventoryRepository(_factory);
        var prodRepo = new ProductRepository(_factory);
        var supId = await invRepo.CreateSupplierAsync(new Supplier { Name = "Pre-023 Supplier" });
        var prodId = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Pre-023 Product",
            Sku = "PRE023-1",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = 1_000,
            SellingPriceMinor = 1_500
        }, Array.Empty<string>());
        var purchaseId = await invRepo.RecordPurchaseAsync(
            new Purchase { ReferenceNumber = "PO-PRE023-1", SupplierId = supId },
            new[] { new PurchaseItem { ProductId = prodId, QuantityMilli = 2_000, UnitCostMinor = 1_000 } },
            admin.UserId);

        // Apply 023 via DatabaseMigrationRunner
        var applied = await new DatabaseMigrationRunner(_factory).MigrateAsync();
        Assert.Equal(1, applied);

        await using (var conn = await _factory.OpenConnectionAsync())
        {
            Assert.Equal(1L, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM Purchases WHERE PurchaseId = @Id;", new { Id = purchaseId }));

            var planChecks = new (string Query, string ExpectedIndex)[]
            {
                ("EXPLAIN QUERY PLAN SELECT * FROM ReturnItems WHERE ReturnId = 1;", "idx_returnitems_return"),
                ("EXPLAIN QUERY PLAN SELECT * FROM PurchaseItems WHERE ProductId = 1;", "idx_purchaseitems_product"),
                ("EXPLAIN QUERY PLAN SELECT * FROM StockBatches WHERE PurchaseId = 1;", "idx_batches_purchase"),
                ("EXPLAIN QUERY PLAN SELECT * FROM StockMovements WHERE BatchId = 1;", "idx_movements_batch")
            };

            foreach (var (query, expectedIndex) in planChecks)
            {
                var rows = (await conn.QueryAsync<dynamic>(query)).ToList();
                var details = string.Join(" | ", rows.Select(r => (string)r.detail));
                Assert.Contains(expectedIndex, details, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    // -------------------------------------------------------------------------
    // PUR-005: RecordPurchaseAsync Validation, Explicit Statuses & SupplierInvoice
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Pur005_RecordPurchaseAsync_ValidatesInputs_SetsExplicitStatuses_AndCreatesPayableInvoice()
    {
        var (adminId, _, _, supplierId, productId) = await SeedPurchasingContextAsync();
        var invRepo = new InventoryRepository(_factory);
        var poSvc = new PurchasingService(new PurchasingRepository(_factory));

        // 1. Validation rejections
        await Assert.ThrowsAsync<ValidationException>(() =>
            invRepo.RecordPurchaseAsync(
                new Purchase { ReferenceNumber = "PO-EMPTY", SupplierId = supplierId },
                Array.Empty<PurchaseItem>(),
                adminId));

        await Assert.ThrowsAsync<ValidationException>(() =>
            invRepo.RecordPurchaseAsync(
                new Purchase { ReferenceNumber = "   ", SupplierId = supplierId },
                new[] { new PurchaseItem { ProductId = productId, QuantityMilli = 1_000, UnitCostMinor = 10_000 } },
                adminId));

        await Assert.ThrowsAsync<ValidationException>(() =>
            invRepo.RecordPurchaseAsync(
                new Purchase { ReferenceNumber = "PO-ZERO-QTY", SupplierId = supplierId },
                new[] { new PurchaseItem { ProductId = productId, QuantityMilli = 0, UnitCostMinor = 10_000 } },
                adminId));

        await Assert.ThrowsAsync<ValidationException>(() =>
            invRepo.RecordPurchaseAsync(
                new Purchase { ReferenceNumber = "PO-NEG-QTY", SupplierId = supplierId },
                new[] { new PurchaseItem { ProductId = productId, QuantityMilli = -1_000, UnitCostMinor = 10_000 } },
                adminId));

        await Assert.ThrowsAsync<ValidationException>(() =>
            invRepo.RecordPurchaseAsync(
                new Purchase { ReferenceNumber = "PO-NEG-COST", SupplierId = supplierId },
                new[] { new PurchaseItem { ProductId = productId, QuantityMilli = 1_000, UnitCostMinor = -1 } },
                adminId));

        // 2. Valid purchase records explicit Received/Unpaid status, ReceivedQuantityMilli, and SupplierInvoice
        var qtyMilli = Quantity.ToMilliUnits(5m);
        var unitCost = Money.ToMinorUnits(150m);
        var expectedTotal = Money.ToMinorUnits(750m);

        var purchaseId = await invRepo.RecordPurchaseAsync(
            new Purchase
            {
                ReferenceNumber = "PO-B8-001",
                SupplierId = supplierId,
                Notes = "Direct purchase"
            },
            new[]
            {
                new PurchaseItem
                {
                    ProductId = productId,
                    QuantityMilli = qtyMilli,
                    UnitCostMinor = unitCost,
                    BatchNumber = "B8-LOT-1"
                }
            },
            adminId);

        Assert.True(purchaseId > 0);

        var po = await poSvc.GetOrderByIdAsync(purchaseId);
        Assert.NotNull(po);
        Assert.Equal(PurchaseOrderStatus.Received, po!.Status);
        Assert.Equal(SupplierPaymentStatus.Unpaid, po.PaymentStatus);
        Assert.Equal(0L, po.PaidAmountMinor);
        Assert.Equal(expectedTotal, po.TotalCostMinor);
        Assert.Equal("INV-PO-B8-001", po.SupplierInvoiceNumber);

        var line = Assert.Single(po.Items);
        Assert.Equal(qtyMilli, line.QuantityMilli);
        Assert.Equal(qtyMilli, line.ReceivedQuantityMilli);

        // Matching unpaid SupplierInvoices row created and payable via RecordSupplierPaymentAsync
        var unpaidInvoices = await poSvc.GetInvoicesAsync(supplierId, unpaidOnly: true);
        var invoice = Assert.Single(unpaidInvoices);
        Assert.Equal(purchaseId, invoice.PurchaseId);
        Assert.Equal("INV-PO-B8-001", invoice.InvoiceNumber);
        Assert.Equal(expectedTotal, invoice.TotalAmountMinor);
        Assert.Equal(0L, invoice.PaidAmountMinor);
        Assert.Equal(SupplierPaymentStatus.Unpaid, invoice.Status);

        var paymentId = await poSvc.RecordSupplierPaymentAsync(
            invoice.InvoiceId,
            expectedTotal,
            PaymentMethod.BankTransfer,
            "TXN-B8-01",
            "Full settlement",
            adminId);
        Assert.True(paymentId > 0);

        var paidInvoice = Assert.Single(await poSvc.GetInvoicesAsync(supplierId, unpaidOnly: false));
        Assert.Equal(SupplierPaymentStatus.Paid, paidInvoice.Status);
        Assert.Equal(expectedTotal, paidInvoice.PaidAmountMinor);

        var updatedPo = await poSvc.GetOrderByIdAsync(purchaseId);
        Assert.Equal(SupplierPaymentStatus.Paid, updatedPo!.PaymentStatus);
        Assert.Equal(expectedTotal, updatedPo.PaidAmountMinor);
    }

    [Fact]
    public async Task Pur005_RecordPurchaseAsync_HandlesFreeSample_FractionalQuantity_NegativeTotalCost_AndPartialPaymentRollup()
    {
        var (adminId, _, _, supplierId, productId) = await SeedPurchasingContextAsync();
        var invRepo = new InventoryRepository(_factory);
        var poSvc = new PurchasingService(new PurchasingRepository(_factory));

        // 1. Negative TotalCostMinor rejection on item and purchase
        await Assert.ThrowsAsync<ValidationException>(() =>
            invRepo.RecordPurchaseAsync(
                new Purchase { ReferenceNumber = "PO-NEG-ITOTAL", SupplierId = supplierId },
                new[] { new PurchaseItem { ProductId = productId, QuantityMilli = 1_000, UnitCostMinor = 100, TotalCostMinor = -1 } },
                adminId));

        await Assert.ThrowsAsync<ValidationException>(() =>
            invRepo.RecordPurchaseAsync(
                new Purchase { ReferenceNumber = "PO-NEG-PTOTAL", SupplierId = supplierId, TotalCostMinor = -50 },
                new[] { new PurchaseItem { ProductId = productId, QuantityMilli = 1_000, UnitCostMinor = 100 } },
                adminId));

        // 2. Zero-unit-cost free sample line succeeds
        var freePoId = await invRepo.RecordPurchaseAsync(
            new Purchase { ReferenceNumber = "PO-FREE-SAMPLE", SupplierId = supplierId, Notes = "Free sample" },
            new[] { new PurchaseItem { ProductId = productId, QuantityMilli = 1_500, UnitCostMinor = 0 } },
            adminId);
        var freePo = await poSvc.GetOrderByIdAsync(freePoId);
        Assert.NotNull(freePo);
        Assert.Equal(0L, freePo!.TotalCostMinor);
        Assert.Equal(PurchaseOrderStatus.Received, freePo.Status);

        // 3. Fractional QuantityMilli (1500 = 1.5 units at 2500 minor -> 3750 minor total)
        var fracPoId = await invRepo.RecordPurchaseAsync(
            new Purchase { ReferenceNumber = "PO-FRAC-QTY", SupplierId = supplierId },
            new[] { new PurchaseItem { ProductId = productId, QuantityMilli = 1_500, UnitCostMinor = 2_500 } },
            adminId);
        var fracPo = await poSvc.GetOrderByIdAsync(fracPoId);
        Assert.NotNull(fracPo);
        Assert.Equal(3_750L, fracPo!.TotalCostMinor);
        var fracLine = Assert.Single(fracPo.Items);
        Assert.Equal(3_750L, fracLine.TotalCostMinor);
        Assert.Equal(1_500L, fracLine.ReceivedQuantityMilli);

        // 4. Partial + final settlement rollup
        var fracInv = (await poSvc.GetInvoicesAsync(supplierId, unpaidOnly: true)).Single(i => i.PurchaseId == fracPoId);
        await poSvc.RecordSupplierPaymentAsync(fracInv.InvoiceId, 1_000L, PaymentMethod.Cash, "PART-1", "Partial", adminId);

        var partialInv = (await poSvc.GetInvoicesAsync(supplierId, unpaidOnly: false)).Single(i => i.InvoiceId == fracInv.InvoiceId);
        var partialPo = await poSvc.GetOrderByIdAsync(fracPoId);
        Assert.Equal(SupplierPaymentStatus.Partial, partialInv.Status);
        Assert.Equal(1_000L, partialInv.PaidAmountMinor);
        Assert.Equal(SupplierPaymentStatus.Partial, partialPo!.PaymentStatus);
        Assert.Equal(1_000L, partialPo.PaidAmountMinor);

        await poSvc.RecordSupplierPaymentAsync(fracInv.InvoiceId, 2_750L, PaymentMethod.BankTransfer, "PART-2", "Final", adminId);

        var paidInv = (await poSvc.GetInvoicesAsync(supplierId, unpaidOnly: false)).Single(i => i.InvoiceId == fracInv.InvoiceId);
        var paidPo = await poSvc.GetOrderByIdAsync(fracPoId);
        Assert.Equal(SupplierPaymentStatus.Paid, paidInv.Status);
        Assert.Equal(3_750L, paidInv.PaidAmountMinor);
        Assert.Equal(SupplierPaymentStatus.Paid, paidPo!.PaymentStatus);
        Assert.Equal(3_750L, paidPo.PaidAmountMinor);
    }

    // -------------------------------------------------------------------------
    // SHF-004: RawReceiptTransport TCP Loopback, Temp File, Invalid Target Rejection
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Shf004_RawReceiptTransport_SendsTcpLoopback_WritesTempFile_AndRejectsInvalidTargets()
    {
        var port = GetFreeLoopbackPort();
        using var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();

        var receivedPayloads = new List<byte[]>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var serverTask = Task.Run(async () =>
        {
            for (var i = 0; i < 2; i++)
            {
                using var client = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = client.GetStream();
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms, cts.Token);
                receivedPayloads.Add(ms.ToArray());
            }
        }, cts.Token);

        var payload1 = new byte[] { 0x1B, 0x40, (byte)'S', (byte)'H', (byte)'F', 0x0A };
        var payload2 = new byte[] { 0x1B, 0x40, (byte)'T', (byte)'C', (byte)'P', 0x0A };

        await RawReceiptTransport.SendAsync($"tcp://127.0.0.1:{port}", payload1, cts.Token);
        await RawReceiptTransport.SendAsync($"127.0.0.1:{port}", payload2, cts.Token);
        await serverTask;

        Assert.Equal(2, receivedPayloads.Count);
        Assert.Equal(payload1, receivedPayloads[0]);
        Assert.Equal(payload2, receivedPayloads[1]);

        // Temp file target
        var spoolFile = Path.Combine(_tempDir, "spool", "shift_summary.bin");
        await RawReceiptTransport.SendAsync(spoolFile, payload1, cts.Token);
        Assert.Equal(payload1, await File.ReadAllBytesAsync(spoolFile, cts.Token));

        // Reject empty / whitespace / win: targets
        await Assert.ThrowsAsync<InvalidOperationException>(() => RawReceiptTransport.SendAsync("", payload1, cts.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RawReceiptTransport.SendAsync("   ", payload1, cts.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RawReceiptTransport.SendAsync("win:Microsoft Print to PDF", payload1, cts.Token));
    }

    [Fact]
    public async Task Shf004_RawReceiptTransport_SupportsBracketedIpv6_RejectsInvalidTcpAndUnc_AndDoesNotMisclassifyWindowsDrivePath()
    {
        var payload = new byte[] { 0x1B, 0x40, (byte)'V', (byte)'6', 0x0A };
        using var v6Listener = new TcpListener(IPAddress.IPv6Loopback, 0);
        v6Listener.Start();
        var v6Port = ((IPEndPoint)v6Listener.LocalEndpoint).Port;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var received = new List<byte[]>();
        var serverTask = Task.Run(async () =>
        {
            for (var i = 0; i < 2; i++)
            {
                using var client = await v6Listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = client.GetStream();
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms, cts.Token);
                received.Add(ms.ToArray());
            }
        }, cts.Token);

        await RawReceiptTransport.SendAsync($"[::1]:{v6Port}", payload, cts.Token);
        await RawReceiptTransport.SendAsync($"tcp://[::1]:{v6Port}", payload, cts.Token);
        await serverTask;

        Assert.Equal(2, received.Count);
        Assert.Equal(payload, received[0]);
        Assert.Equal(payload, received[1]);

        // Invalid TCP URLs and invalid UNC share
        await Assert.ThrowsAsync<InvalidOperationException>(() => RawReceiptTransport.SendAsync("tcp://", payload, cts.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RawReceiptTransport.SendAsync("tcp://127.0.0.1:0", payload, cts.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RawReceiptTransport.SendAsync("tcp://127.0.0.1:70000", payload, cts.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RawReceiptTransport.SendAsync("tcp://[::1]:0", payload, cts.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RawReceiptTransport.SendAsync("tcp://[::1]:70000", payload, cts.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RawReceiptTransport.SendAsync(@"\\server", payload, cts.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RawReceiptTransport.SendAsync(@"\\server\", payload, cts.Token));

        // Windows drive path must NOT be misclassified as TCP
        if (!OperatingSystem.IsWindows())
        {
            const string winDriveTarget = @"C:\tmp\receipt.bin";
            try
            {
                await RawReceiptTransport.SendAsync(winDriveTarget, payload, cts.Token);
                Assert.True(File.Exists(winDriveTarget));
            }
            finally
            {
                if (File.Exists(winDriveTarget))
                    File.Delete(winDriveTarget);
            }
        }
    }

    // -------------------------------------------------------------------------
    // UPD-008: Updater Writes Exact ToVersion from PascalCase & camelCase Manifest
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Upd008_UpdaterExecutable_WritesExactToVersion_ForPascalCaseAndCamelCaseLatestVersion(bool pascalCase)
    {
        using var rsa = RSA.Create(2048);
        var pubPem = rsa.ExportSubjectPublicKeyInfoPem();
        var privPem = rsa.ExportPkcs8PrivateKeyPem();

        var caseDir = Path.Combine(_tempDir, pascalCase ? "upd_pascal" : "upd_camel");
        var installDir = Path.Combine(caseDir, "install");
        var dbDir = Path.Combine(caseDir, "db");
        Directory.CreateDirectory(installDir);
        Directory.CreateDirectory(dbDir);
        await File.WriteAllTextAsync(Path.Combine(installDir, "app.dll"), "v1");

        var dbPath = Path.Combine(dbDir, "retailpos.db");
        await new DatabaseMigrationRunner(new SqliteConnectionFactory(dbPath)).MigrateAsync();

        var pkgPath = Path.Combine(caseDir, "pkg.zip");
        using (var ms = new MemoryStream())
        {
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = zip.CreateEntry("app.dll");
                using var w = new StreamWriter(entry.Open(), Encoding.UTF8);
                w.Write("v2");
            }
            await File.WriteAllBytesAsync(pkgPath, ms.ToArray());
        }

        var sha = PackageVerifier.ComputeSha256HexFromFile(pkgPath);
        var sig = Convert.ToBase64String(rsa.SignData(await File.ReadAllBytesAsync(pkgPath), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

        var manifestPath = Path.Combine(caseDir, "manifest.json");
        var pubPath = Path.Combine(caseDir, "pub.pem");
        await File.WriteAllTextAsync(pubPath, pubPem);

        var manifestJson = pascalCase
            ? JsonSerializer.Serialize(new
            {
                Product = "XONIT-RETAIL-POS",
                Channel = "stable",
                LatestVersion = "5.5.1",
                MinimumVersion = "5.0.0",
                ReleaseNotes = "PascalCase test",
                PackageUrl = "https://updates.xonitspace.com/5.5.1.zip",
                Sha256 = sha,
                Signature = sig
            })
            : JsonSerializer.Serialize(new
            {
                Product = "XONIT-RETAIL-POS",
                Channel = "stable",
                latestVersion = "5.5.1",
                MinimumVersion = "5.0.0",
                ReleaseNotes = "camelCase latestVersion test",
                PackageUrl = "https://updates.xonitspace.com/5.5.1.zip",
                Sha256 = sha,
                Signature = sig
            });
        await File.WriteAllTextAsync(manifestPath, manifestJson);

        var updaterDll = typeof(UpdateApplier).Assembly.Location;
        var userDotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        var dotnetExe = File.Exists(userDotnet) ? userDotnet : "dotnet";

        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = dotnetExe,
            ArgumentList =
            {
                "exec",
                updaterDll,
                manifestPath,
                pkgPath,
                pubPath,
                installDir,
                dbPath,
                "--skip-process-check",
                "--from-version",
                "5.3.0"
            },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        });
        Assert.NotNull(proc);
        await proc!.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(0, proc.ExitCode);

        var lastResultPath = Path.Combine(caseDir, "Updates", "last_update_result.json");
        Assert.True(File.Exists(lastResultPath));
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(lastResultPath));
        Assert.Equal("5.5.1", doc.RootElement.GetProperty("ToVersion").GetString());
        Assert.Equal("5.3.0", doc.RootElement.GetProperty("FromVersion").GetString());
        Assert.Equal("succeeded", doc.RootElement.GetProperty("Status").GetString());
    }

    // -------------------------------------------------------------------------
    // INV-004: BlockBatchAsync & UnblockBatchAsync Toggle Batch Status Cleanly
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Inv004_InventoryService_BlockAndUnblockBatchAsync_TogglesStatusCleanly()
    {
        var (adminId, _, _, supplierId, productId) = await SeedPurchasingContextAsync();
        var invRepo = new InventoryRepository(_factory);
        var invSvc = new InventoryService(invRepo);

        var batchId = await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "INV4-BATCH-1",
            ProductId = productId,
            SupplierId = supplierId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10m),
            UnitCostMinor = Money.ToMinorUnits(100m),
            ExpiryDate = DateTime.Today.AddDays(60)
        }, adminId);

        Assert.Equal(BatchStatus.Active, (await invRepo.GetBatchByIdAsync(batchId))!.Status);
        Assert.Equal(Quantity.ToMilliUnits(10m), await invRepo.GetSellableStockMilliAsync(productId, DateTime.Today));

        // Block -> status Blocked & excluded from sellable stock
        await invSvc.BlockBatchAsync(batchId);
        Assert.Equal(BatchStatus.Blocked, (await invRepo.GetBatchByIdAsync(batchId))!.Status);
        Assert.Equal(0L, await invRepo.GetSellableStockMilliAsync(productId, DateTime.Today));

        // Unblock -> status Active & sellable stock restored
        await invSvc.UnblockBatchAsync(batchId);
        Assert.Equal(BatchStatus.Active, (await invRepo.GetBatchByIdAsync(batchId))!.Status);
        Assert.Equal(Quantity.ToMilliUnits(10m), await invRepo.GetSellableStockMilliAsync(productId, DateTime.Today));
    }

    public void Dispose()
    {
        try
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, true);
        }
        catch { }
    }
}

using System.Reflection;
using Dapper;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Backup;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Milestone7ProductionReadinessTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Milestone7ProductionReadinessTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_m7_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task UpgradeFromV1ProductionDatabase_Applies002To010_PreservesAllHistory_AndPassesIntegrityCheck()
    {
        // 1. Seed a genuine V1-only schema using embedded 001_initial_schema.sql
        var asm = typeof(DatabaseMigrationRunner).Assembly;
        const string v1Resource = "RetailPOS.Infrastructure.Migrations.001_initial_schema.sql";
        string v1Sql;
        using (var stream = asm.GetManifestResourceStream(v1Resource)!)
        using (var reader = new StreamReader(stream))
            v1Sql = await reader.ReadToEndAsync();

        var now = "2026-06-01T10:00:00.0000000Z";
        await using (var conn = await _factory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(v1Sql);
            await conn.ExecuteAsync(
                "INSERT INTO DatabaseMigrations (Version, Description, AppliedAtUtc) VALUES ('001', 'initial schema', @Now);",
                new { Now = now });

            // Populate V1 user, product, barcode, supplier, purchase, batch, and completed sale
            var uid = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO Users (Username, DisplayName, PasswordHash, PasswordSalt, HashIterations, IsActive, CreatedAtUtc, UpdatedAtUtc)
                VALUES ('v1admin', 'Legacy Admin', 'h', 's', 10000, 1, @Now, @Now);
                SELECT last_insert_rowid();
                """,
                new { Now = now });

            var pid = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO Products (ProductName, Sku, PrimaryBarcode, CategoryId, UnitId, CostPriceMinor, SellingPriceMinor, ReorderLevelMilli, IsActive, CreatedAtUtc, UpdatedAtUtc)
                VALUES ('Legacy Tea', 'OLD-1', '111222333444', 1, 1, 10000, 15000, 5000, 1, @Now, @Now);
                SELECT last_insert_rowid();
                """,
                new { Now = now });

            var supId = await conn.ExecuteScalarAsync<long>(
                "INSERT INTO Suppliers (Name, IsActive, CreatedAtUtc) VALUES ('Old Supplier', 1, @Now); SELECT last_insert_rowid();",
                new { Now = now });

            var poId = await conn.ExecuteScalarAsync<long>(
                "INSERT INTO Purchases (ReferenceNumber, SupplierId, PurchaseDateUtc, TotalCostMinor, CreatedAtUtc) VALUES ('OLD-PO-1', @SupId, @Now, 100000, @Now); SELECT last_insert_rowid();",
                new { SupId = supId, Now = now });

            await conn.ExecuteAsync(
                "INSERT INTO PurchaseItems (PurchaseId, ProductId, QuantityMilli, UnitCostMinor, TotalCostMinor) VALUES (@PoId, @Pid, 10000, 10000, 100000);",
                new { PoId = poId, Pid = pid });

            await conn.ExecuteAsync(
                """
                INSERT INTO StockBatches (BatchNumber, ProductId, SupplierId, PurchaseId, ReceivedQuantityMilli, RemainingQuantityMilli, UnitCostMinor, ReceivedAtUtc, Status)
                VALUES ('OLD-B1', @Pid, @SupId, @PoId, 10000, 8000, 10000, @Now, 1);
                """,
                new { Pid = pid, SupId = supId, PoId = poId, Now = now });

            var saleId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO Sales (TransactionId, ReceiptNumber, StoreId, TerminalId, IdempotencyKey, SaleDate, CreatedAtUtc, CashierUserId, SubtotalMinor, TotalMinor, TotalCogsMinor, PaidTotalMinor, ChangeMinor, Status)
                VALUES ('old-tx', 'TERM-01-20260601-00001', 'STORE-01', 'TERM-01', 'old-idem', '2026-06-01', @Now, @Uid, 30000, 30000, 20000, 30000, 0, 1);
                SELECT last_insert_rowid();
                """,
                new { Now = now, Uid = uid });

            await conn.ExecuteAsync(
                """
                INSERT INTO SaleItems (SaleId, ProductId, ProductName, Sku, UnitCode, QuantityMilli, UnitPriceMinor, LineTotalMinor, CogsMinor)
                VALUES (@SaleId, @Pid, 'Legacy Tea', 'OLD-1', 'PCS', 2000, 15000, 30000, 20000);
                INSERT INTO Payments (SaleId, Method, AmountMinor, PaidAtUtc)
                VALUES (@SaleId, 1, 30000, @Now);
                """,
                new { SaleId = saleId, Pid = pid, Now = now });
        }

        // 2. Run full migration runner (002 -> latest embedded migration)
        var runner = new DatabaseMigrationRunner(_factory);
        var appliedCount = await runner.MigrateAsync();
        var expectedAfter001 = typeof(DatabaseMigrationRunner).Assembly
            .GetManifestResourceNames()
            .Count(n => n.StartsWith("RetailPOS.Infrastructure.Migrations.", StringComparison.Ordinal)
                     && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase)) - 1;
        Assert.True(appliedCount >= 20, $"Expected at least 20 forward migrations after 001, got {appliedCount}");
        Assert.Equal(expectedAfter001, appliedCount);

        // Idempotent re-run applies 0 migrations
        Assert.Equal(0, await runner.MigrateAsync());

        // 3. Verify all legacy records survived and migrated accurately
        var user = await new UserRepository(_factory).GetByUsernameAsync("v1admin");
        Assert.NotNull(user);
        Assert.Equal("Owner", user!.RoleName);

        var po = Assert.Single(await new PurchasingRepository(_factory).GetPurchaseOrdersAsync());
        Assert.Equal(PurchaseOrderStatus.Received, po.Status);

        var fullPo = await new PurchasingRepository(_factory).GetPurchaseOrderByIdAsync(po.PurchaseId);
        Assert.Equal(10000, fullPo!.Items[0].ReceivedQuantityMilli);

        var sale = await new SalesRepository(_factory).GetByReceiptNumberAsync("TERM-01-20260601-00001");
        Assert.NotNull(sale);
        Assert.Equal(30000, sale!.TotalMinor);
        Assert.Single(sale.Items);
        Assert.Single(sale.Payments);

        var integrity = await new SqliteBackupService(_factory).VerifyIntegrityAsync(_factory.DatabasePath);
        Assert.Equal("ok", integrity);
    }

    [Fact]
    public async Task OnlineBackup_DuringActiveSales_ProducesValidDatabaseSnapshot()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);
        var backupSvc = new SqliteBackupService(_factory);

        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Stress Item",
            Sku = "STR-1",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(100m)
        }, Array.Empty<string>());
        var product = (await prodRepo.GetByIdAsync(pid))!;

        await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "STR-B1",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(200),
            UnitCostMinor = Money.ToMinorUnits(60m)
        }, admin.UserId);

        var backupDir = Path.Combine(_tempDir, "live_backups");
        var salesTask = Task.Run(async () =>
        {
            var checkout = new CheckoutService(salesRepo);
            for (var i = 0; i < 15; i++)
            {
                var cart = new CartService();
                cart.AddProduct(product, Quantity.ToMilliUnits(1));
                await checkout.CompleteCheckoutAsync(
                    cart,
                    new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(100m)) },
                    admin.UserId,
                    "Admin");
            }
        });

        var backupTask = Task.Run(async () =>
        {
            await Task.Delay(5);
            return await backupSvc.CreateBackupAsync(backupDir, "daily");
        });

        await Task.WhenAll(salesTask, backupTask);
        var backup = await backupTask;
        Assert.Equal("ok", backup.IntegrityStatus);
        Assert.True(File.Exists(backup.FilePath));
        Assert.Equal(Quantity.ToMilliUnits(185), await invRepo.GetSellableStockMilliAsync(pid, DateTime.Today));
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

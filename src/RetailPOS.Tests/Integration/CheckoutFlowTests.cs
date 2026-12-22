using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Hardware;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class CheckoutFlowTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public CheckoutFlowTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_pos_checkout_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private sealed class FailingPrinter : IReceiptPrinter
    {
        public Task PrintReceiptAsync(Receipt receipt, CancellationToken cancellationToken = default) =>
            throw new IOException("Printer offline");
        public Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
    }

    [Fact]
    public async Task Checkout_CommitsAtomicallyWithFefoCogs_SplitPayment_Idempotency_AndSurvivesPrintFailure()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("cashier", "Main Cashier", "Pass123!");

        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync()).First(u => u.Code == "PCS").UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);

        var productId = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Sugar 1kg",
            Sku = "GRC-001",
            PrimaryBarcode = "1234567890123",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(200m),
            SellingPriceMinor = Money.ToMinorUnits(250m)
        }, Array.Empty<string>());

        var product = (await prodRepo.GetByIdAsync(productId))!;
        var today = new DateTime(2026, 6, 1);

        // Two batches with different costs for exact COGS verification
        var batchA = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "SUG-A",
            ProductId = productId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(2),
            UnitCostMinor = Money.ToMinorUnits(180m),
            ExpiryDate = today.AddDays(10)
        }, admin.UserId);
        var batchB = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "SUG-B",
            ProductId = productId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(5),
            UnitCostMinor = Money.ToMinorUnits(210m),
            ExpiryDate = today.AddDays(30)
        }, admin.UserId);

        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(4)); // 4 * 250 = 1000
        cart.SetBillDiscount(DiscountType.Percentage, 10m); // -100 -> total 900

        // Split payment: Cash 500 + Card 500 = 1000 -> change 100
        var checkout = new CheckoutService(salesRepo, new FailingPrinter());
        var result = await checkout.CompleteCheckoutAsync(
            cart,
            new[]
            {
                new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(500m)),
                new CheckoutPaymentInput(PaymentMethod.Card, Money.ToMinorUnits(500m), "CARD-4242")
            },
            admin.UserId,
            "Main Cashier",
            idempotencyKey: "IDEM-001",
            localNow: today.AddHours(10));

        // Sale succeeds even though printer threw IOException
        Assert.NotNull(result.PrintError);
        Assert.Equal(Money.ToMinorUnits(900m), result.Sale.TotalMinor);
        Assert.Equal(Money.ToMinorUnits(100m), result.Sale.ChangeMinor);
        // COGS = 2 * 180 + 2 * 210 = 360 + 420 = 780
        Assert.Equal(Money.ToMinorUnits(780m), result.Sale.TotalCogsMinor);

        // Batch A depleted, Batch B reduced to 3
        Assert.Equal(0, (await invRepo.GetBatchByIdAsync(batchA))!.RemainingQuantityMilli);
        Assert.Equal(BatchStatus.Depleted, (await invRepo.GetBatchByIdAsync(batchA))!.Status);
        Assert.Equal(Quantity.ToMilliUnits(3), (await invRepo.GetBatchByIdAsync(batchB))!.RemainingQuantityMilli);

        // Idempotency: re-submitting same key returns existing sale ID without double-deducting stock
        var duplicate = await salesRepo.CommitSaleAtomicAsync(new Sale
        {
            TransactionId = Guid.NewGuid().ToString("N"),
            ReceiptNumber = "DUP-REC",
            IdempotencyKey = "IDEM-001",
            SaleDateLocal = today.ToString("yyyy-MM-dd"),
            CashierUserId = admin.UserId
        }, today);
        Assert.Equal(result.Sale.SaleId, duplicate);
        Assert.Equal(Quantity.ToMilliUnits(3), (await invRepo.GetBatchByIdAsync(batchB))!.RemainingQuantityMilli);

        // ESC/POS formatting produces valid bytes and text for 58mm and 80mm
        result.Receipt.PaperWidth = PaperWidth.Mm58;
        var text58 = EscPosReceiptFormatter.FormatPlainText(result.Receipt);
        Assert.Contains("Sugar 1kg", text58);
        var escBytes = EscPosReceiptFormatter.BuildEscPosBytes(result.Receipt);
        Assert.Equal(0x1B, escBytes[0]);
        Assert.Equal(0x40, escBytes[1]);

        // Hold & resume cart round-trip
        var heldId = await salesRepo.HoldCartAsync(new HeldCart
        {
            Label = "Customer #1",
            CartJson = cart.Serialize(),
            CashierUserId = admin.UserId
        });
        var heldList = await salesRepo.GetHeldCartsAsync();
        Assert.Single(heldList);
        var resumed = new CartService();
        resumed.LoadFromJson(heldList[0].CartJson);
        Assert.Single(resumed.Lines);
        Assert.Equal(Money.ToMinorUnits(900m), resumed.CalculateTotals().TotalMinor);
        await salesRepo.DeleteHeldCartAsync(heldId);
        Assert.Empty(await salesRepo.GetHeldCartsAsync());

        // Customer return: acceptable item restocks, damaged item does NOT restock
        await salesRepo.RecordReturnAsync(new ReturnRecord
        {
            ReturnNumber = "RET-001",
            ReturnType = ReturnType.Customer,
            SaleId = result.Sale.SaleId,
            ReturnDateLocal = today.ToString("yyyy-MM-dd"),
            CreatedByUserId = admin.UserId,
            TotalRefundMinor = Money.ToMinorUnits(500m),
            Reason = "Customer changed mind",
            Items = new List<ReturnItem>
            {
                new()
                {
                    ProductId = productId,
                    BatchId = batchB,
                    QuantityMilli = Quantity.ToMilliUnits(1),
                    UnitAmountMinor = Money.ToMinorUnits(250m),
                    LineTotalMinor = Money.ToMinorUnits(250m),
                    InspectionStatus = ItemInspectionStatus.Acceptable
                },
                new()
                {
                    ProductId = productId,
                    BatchId = batchB,
                    QuantityMilli = Quantity.ToMilliUnits(1),
                    UnitAmountMinor = Money.ToMinorUnits(250m),
                    LineTotalMinor = Money.ToMinorUnits(250m),
                    InspectionStatus = ItemInspectionStatus.Damaged
                }
            }
        });
        // Batch B went from 3 -> 4 (only acceptable item restocked)
        Assert.Equal(Quantity.ToMilliUnits(4), (await invRepo.GetBatchByIdAsync(batchB))!.RemainingQuantityMilli);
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

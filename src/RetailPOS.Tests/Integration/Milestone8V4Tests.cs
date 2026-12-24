using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Hardware;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Milestone8V4Tests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Milestone8V4Tests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_v4_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task BarcodeEngine_ParsesStandard_Weighted_AndPriceEmbeddedBarcodes()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var rules = await new BarcodeRuleRepository(_factory).GetAllAsync();

        // Standard formats
        Assert.Equal("EAN-13", BarcodeEngine.Parse("4791234567890", rules).Format);
        Assert.Equal("EAN-8", BarcodeEngine.Parse("12345678", rules).Format);
        Assert.Equal("UPC-A", BarcodeEngine.Parse("012345678905", rules).Format);
        Assert.Equal("Internal", BarcodeEngine.Parse("SKU-ABC-1", rules).Format);

        // Weighted EAN-13 (prefix 20, PLU 12345, weight 01250 = 1.250 kg)
        var w = BarcodeEngine.Parse("2012345012500", rules);
        Assert.True(w.IsValid);
        Assert.Equal("EmbeddedWeight", w.Format);
        Assert.Equal("12345", w.LookupCode);
        Assert.Equal(1250L, w.EmbeddedQuantityMilli);

        // Price-embedded EAN-13 (prefix 21, PLU 54321, price 02500 = Rs. 25.00)
        var p = BarcodeEngine.Parse("2154321025000", rules);
        Assert.True(p.IsValid);
        Assert.Equal("EmbeddedPrice", p.Format);
        Assert.Equal("54321", p.LookupCode);
        Assert.Equal(2500L, p.EmbeddedPriceMinor);

        // Zero value safely rejected
        var bad = BarcodeEngine.Parse("2012345000000", rules);
        Assert.False(bad.IsValid);
    }

    [Fact]
    public void PromotionEngine_EvaluatesBuyXGetY_TimeWindow_Coupons_Stacking_AndMaxCap()
    {
        var now = new DateTime(2026, 12, 24, 18, 30, 0); // 18:30 local
        var lines = new[]
        {
            new PromoCartLineInput(1, 10, "Juice", Money.ToMinorUnits(200m), Quantity.ToMilliUnits(3)) // Gross 600
        };

        var buy2Get1 = new AdvancedPromotion
        {
            PromotionId = 1,
            Name = "Buy 2 Get 1 Juice",
            Priority = 50,
            Stackable = false,
            StartTime = "17:00",
            EndTime = "20:00",
            IsActive = true,
            Conditions = { new PromotionCondition { ConditionType = PromotionConditionType.Category, CategoryId = 10 } },
            Rewards = { new PromotionReward { RewardType = PromotionRewardType.BuyXGetY, BuyQuantityMilli = 2000, GetQuantityMilli = 1000 } }
        };

        var exclusiveLowerPrio = new AdvancedPromotion
        {
            PromotionId = 2,
            Name = "10% Exclusive",
            Priority = 10,
            Stackable = false,
            PromotionType = DiscountType.Percentage,
            DiscountValue = 10m,
            IsActive = true
        };

        var stackableCouponPromo = new AdvancedPromotion
        {
            PromotionId = 3,
            Name = "VIP Coupon Rs 50",
            Priority = 5,
            Stackable = true,
            PromotionType = DiscountType.FixedAmount,
            DiscountValue = 50m,
            IsActive = true
        };
        var coupons = new[]
        {
            new PromotionCoupon { CouponId = 9, PromotionId = 3, CouponCode = "SAVE50", UsageLimit = 5, UsedCount = 0, ExpiryDate = "2027-01-01", IsActive = true }
        };

        // Inside window + valid coupon: Buy2Get1 (200) + stackable SAVE50 (50) = 250; exclusiveLowerPrio skipped!
        var res = PromotionEngine.Evaluate(lines, new[] { buy2Get1, exclusiveLowerPrio, stackableCouponPromo }, now, enteredCouponCode: "save50", coupons: coupons);
        Assert.Equal(Money.ToMinorUnits(250m), res.TotalDiscountMinor);
        Assert.Equal(Money.ToMinorUnits(350m), res.FinalTotalMinor);
        Assert.Equal(2, res.AppliedPromotions.Count);

        // Outside happy-hour window (12:00): Buy2Get1 skipped, 10% Exclusive applies (60) + SAVE50 (50) = 110
        var midday = new DateTime(2026, 12, 24, 12, 0, 0);
        var resMid = PromotionEngine.Evaluate(lines, new[] { buy2Get1, exclusiveLowerPrio, stackableCouponPromo }, midday, enteredCouponCode: "SAVE50", coupons: coupons);
        Assert.Equal(Money.ToMinorUnits(110m), resMid.TotalDiscountMinor);
    }

    [Fact]
    public async Task Hardware_LossPrevention_AndEditionFeatures_WorkEndToEnd()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var owner = await auth.CreateInitialAdminAsync("owner", "Owner", "Pass123!");

        // Cash drawer pulse + TSPL label output
        var drawerFile = Path.Combine(_tempDir, "drawer.bin");
        await new EscPosCashDrawer(drawerFile).OpenDrawerAsync();
        Assert.Equal(EscPosCashDrawer.StandardKickCommand, await File.ReadAllBytesAsync(drawerFile));

        var tspl = BarcodeLabelFormatter.BuildTsplCommand(new BarcodeLabelRequest("Sugar 1kg", "SUG-1", "4790001234567", 25000), 2);
        Assert.Contains("BARCODE", tspl);
        Assert.Contains("PRINT 2,1", tspl);

        // Hardware device registry & log
        var hwRepo = new HardwareDeviceRepository(_factory);
        var devId = await hwRepo.AddDeviceAsync(new HardwareDevice { DeviceName = "Counter Printer", DeviceType = HardwareDeviceType.ReceiptPrinter, ConnectionType = "USB", PortName = "USB001" });
        await hwRepo.LogEventAsync(devId, "TestPrint", "OK", "Success");
        Assert.Single(await hwRepo.GetRecentLogsAsync());

        // Loss prevention exception workflow
        var lpRepo = new LossPreventionRepository(_factory);
        var evtId = await lpRepo.RecordEventAsync(new SecurityEvent
        {
            EventType = "PriceOverride",
            UserId = owner.UserId,
            TerminalId = "TERM-01",
            AmountMinor = 15000,
            Reason = "Damaged package markdown",
            Severity = SecurityEventSeverity.Medium
        });
        await lpRepo.ReviewEventAsync(evtId, SecurityReviewStatus.Resolved, owner.UserId, "Verified damaged box");
        var resolved = Assert.Single(await lpRepo.GetEventsAsync(SecurityReviewStatus.Resolved));
        Assert.Equal(SecurityReviewStatus.Resolved, resolved.ReviewStatus);
        Assert.Single(await lpRepo.GetReviewsAsync(evtId));

        // Commercial edition matrix
        Assert.False(EditionFeatures.SupportsAdvancedPromotions(CommercialEdition.Essential));
        Assert.True(EditionFeatures.SupportsAdvancedPromotions(CommercialEdition.Professional));
        Assert.True(EditionFeatures.SupportsCustomTemplates(CommercialEdition.Enterprise));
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

using System.Text.Json;
using RetailPOS.Application.Authorization;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Backup;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Hardware;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.E2E.Tests;

/// <summary>
/// Full end-to-end "Supermarket Day-in-the-Life" test exercising every core workflow
/// from an empty SQLite database through closing, Z-report, compliance export, and backup.
/// </summary>
public sealed class FullStoreDayE2ETests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;

    public FullStoreDayE2ETests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_e2e_day_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "retailpos.db");
        _factory = new SqliteConnectionFactory(_dbPath);
    }

    [Fact]
    public async Task CompleteSupermarketDayLifecycle_RunsEndToEndWithZeroDataLoss()
    {
        // 1. Fresh DB migrations (001 through 020)
        await new DatabaseMigrationRunner(_factory).MigrateAsync();

        var userRepo = new UserRepository(_factory);
        var auditRepo = new AuditLogRepository(_factory);
        var settingsRepo = new SettingsRepository(_factory);
        var rpRepo = new RolePermissionRepository(_factory);
        var catRepo = new CategoryRepository(_factory);
        var unitRepo = new UnitRepository(_factory);
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);
        var reportRepo = new ReportRepository(_factory);
        var custRepo = new CustomerRepository(_factory);
        var cashRepo = new CashSessionRepository(_factory);
        var poRepo = new PurchasingRepository(_factory);
        var financeRepo = new FinanceRepository(_factory);
        var promoRepo = new PromotionRepository(_factory);
        var ejRepo = new ElectronicJournalRepository(_factory);
        var zRepo = new ZReportRepository(_factory, ejRepo);
        var muRepo = new MultiUnitAndBundleRepository(_factory);
        var lpRepo = new LossPreventionRepository(_factory);
        var backupSvc = new SqliteBackupService(_factory);

        var hasher = new Pbkdf2PasswordHasher(10_000);
        var authSvc = new AuthService(userRepo, hasher, auditRepo);
        var permSvc = new PermissionService(rpRepo);
        var empSvc = new EmployeeService(userRepo, rpRepo, hasher, auditRepo);
        var prodSvc = new ProductService(prodRepo, catRepo, unitRepo);
        var invSvc = new InventoryService(invRepo, prodRepo);
        var salesReturnSvc = new SalesReturnService(salesRepo, invRepo);
        var custSvc = new CustomerService(custRepo);
        var cashSvc = new CashSessionService(cashRepo);
        var poSvc = new PurchasingService(poRepo);
        var financeSvc = new FinanceService(financeRepo);

        // 2. First-run setup, admin auth, employee creation, RBAC verification
        Assert.True(await authSvc.RequiresInitialSetupAsync());
        var admin = await authSvc.CreateInitialAdminAsync("owner", "Store Owner", "OwnerPass!23");
        Assert.False(string.IsNullOrWhiteSpace(admin.RecoveryCode));
        Assert.False(await authSvc.RequiresInitialSetupAsync());

        var roles = await rpRepo.GetRolesAsync();
        var ownerRole = Assert.Single(roles, r => r.Name == "Owner");
        var cashierRole = Assert.Single(roles, r => r.Name == "Cashier");
        await rpRepo.AssignUserRoleAsync(admin.UserId, ownerRole.RoleId);

        var cashierId = await empSvc.CreateEmployeeAsync("kamal", "Kamal Perera", "Cashier!23", cashierRole.RoleId, "0779990001", null, "Cashier", 0m, admin.UserId);
        var cashier = await authSvc.LoginAsync("kamal", "Cashier!23");
        Assert.True(await permSvc.HasPermissionAsync(cashier.UserId, PermissionKeys.PosSell));
        Assert.False(await permSvc.HasPermissionAsync(cashier.UserId, PermissionKeys.PosVoidSale));
        Assert.True(await permSvc.HasPermissionAsync(admin.UserId, PermissionKeys.PosVoidSale));

        // 3. Configure business details, bill template, drawer & daily backup settings
        var logoPath = Path.Combine(_tempDir, "store_logo.png");
        await File.WriteAllBytesAsync(logoPath, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        await settingsRepo.SetValueAsync("store.name", "XONIT Flagship Supermarket");
        await settingsRepo.SetValueAsync("store.tagline", "Freshness Every Day");
        await settingsRepo.SetValueAsync("store.tin", "123456789");
        await settingsRepo.SetValueAsync("store.code", "XFSM");
        await settingsRepo.SetValueAsync("store.brn", "PV-556677");
        await settingsRepo.SetValueAsync("store.phone", "011-2345678");
        await settingsRepo.SetValueAsync("store.email", "sales@xonit.lk");
        await settingsRepo.SetValueAsync("store.website", "www.xonit.lk");
        await settingsRepo.SetValueAsync("store.address", "100 Galle Road\nColombo 03");
        await settingsRepo.SetValueAsync("store.logo_path", logoPath);
        await settingsRepo.SetValueAsync("store.footer_message", "Thank you for shopping!");
        await settingsRepo.SetValueAsync("store.return_policy", "Exchange within 7 days.");
        await settingsRepo.SetValueAsync("drawer.target", "COM3");
        await settingsRepo.SetValueAsync("display.auto_open", "true");
        await settingsRepo.SetValueAsync("backup.auto_daily_enabled", "true");

        var profile = new StoreProfile(
            StoreName: "XONIT Flagship Supermarket",
            Tagline: "Freshness Every Day",
            Address: "100 Galle Road\nColombo 03",
            Phone: "011-2345678",
            Email: "sales@xonit.lk",
            Website: "www.xonit.lk",
            RegistrationNo: "PV-556677",
            Tin: "123456789",
            LogoPath: logoPath,
            PaperWidth: PaperWidth.Mm80,
            FooterMessage: "Thank you for shopping!",
            ReturnPolicy: "Exchange within 7 days.");

        // 4. Product onboarding + duplicate barcode guard + zero-stock check + multi-unit + bundle
        var catId = await prodSvc.CreateCategoryAsync("Beverages E2E");
        var pcsUnitId = (await prodSvc.GetUnitsAsync()).First(u => u.Code == "PCS").UnitId;

        var teaId = await prodSvc.CreateProductAsync(new Product
        {
            ProductName = "Ceylon Gold Tea 400g",
            Sku = "E2E-TEA-01",
            PrimaryBarcode = "4792024000018",
            CategoryId = catId,
            UnitId = pcsUnitId,
            CostPriceMinor = Money.ToMinorUnits(700m),
            SellingPriceMinor = Money.ToMinorUnits(900m),
            ReorderLevelMilli = Quantity.ToMilliUnits(3)
        });

        // Duplicate barcode MUST be rejected ("Item already added")
        await Assert.ThrowsAsync<DuplicateKeyException>(() => prodSvc.CreateProductAsync(new Product
        {
            ProductName = "Duplicate Tea",
            Sku = "E2E-TEA-DUP",
            PrimaryBarcode = "4792024000018",
            CategoryId = catId,
            UnitId = pcsUnitId,
            CostPriceMinor = Money.ToMinorUnits(700m),
            SellingPriceMinor = Money.ToMinorUnits(900m)
        }));

        // Zero-stock item has 0 sellable stock before batch/GRN receive
        Assert.Equal(0L, await invRepo.GetSellableStockMilliAsync(teaId, DateTime.Today));

        // Multi-unit CASE barcode conversion (1 CASE = 12 PCS)
        var convId = await muRepo.AddUnitConversionAsync(teaId, pcsUnitId, "4792024000018C", 12_000, Money.ToMinorUnits(10_200m), isDefaultPurchase: true);
        Assert.Equal(24_000, await muRepo.ConvertToBaseQuantityMilliAsync(convId, 2_000));
        var byCaseBarcode = await prodSvc.LookupByBarcodeAsync("4792024000018C");
        Assert.NotNull(byCaseBarcode);
        Assert.Equal(teaId, byCaseBarcode!.ProductId);

        // Bundle product (Gift Pack = 2x Tea)
        var packId = await prodSvc.CreateProductAsync(new Product
        {
            ProductName = "Tea Gift Pack",
            Sku = "E2E-PACK-01",
            CategoryId = catId,
            UnitId = pcsUnitId,
            SellingPriceMinor = Money.ToMinorUnits(1750m)
        });
        await muRepo.AddBundleComponentAsync(packId, teaId, 2_000);
        Assert.Single(await muRepo.GetBundleComponentsAsync(packId));

        // 5. Supplier -> PO -> GRN + expired batch exclusion + FEFO ordering
        var today = DateTime.Today;
        var supId = await invRepo.CreateSupplierAsync(new Supplier { Name = "Ceylon Tea Estate" });
        var poId = await poSvc.CreateDraftOrderAsync(
            new PurchaseOrder { ReferenceNumber = "PO-E2E-1", SupplierId = supId },
            new[] { new PurchaseOrderItem { ProductId = teaId, QuantityMilli = Quantity.ToMilliUnits(10), UnitCostMinor = Money.ToMinorUnits(680m) } },
            admin.UserId);
        await poSvc.ApproveOrderAsync(poId, admin.UserId);
        var po = (await poSvc.GetOrderByIdAsync(poId))!;
        await poSvc.ReceiveGoodsAsync(
            poId, "INV-TEA-01",
            new[] { new GoodsReceiptItemInput(po.Items[0].PurchaseItemId, teaId, Quantity.ToMilliUnits(10), Money.ToMinorUnits(680m), "TEA-EARLY", today.AddDays(15)) },
            admin.UserId);
        Assert.Equal(PurchaseOrderStatus.Received, (await poSvc.GetOrderByIdAsync(poId))!.Status);

        // Add expired batch — must NOT count as sellable stock!
        await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "TEA-EXPIRED",
            ProductId = teaId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(5),
            UnitCostMinor = Money.ToMinorUnits(600m),
            ExpiryDate = today.AddDays(-2)
        }, admin.UserId);
        Assert.Equal(Quantity.ToMilliUnits(10), await invRepo.GetSellableStockMilliAsync(teaId, today));

        // 6. Customer with 9-digit VAT TIN, search by TIN, credit limit
        var custId = await custSvc.CreateCustomerAsync(new Customer
        {
            FullName = "Nimal Enterprises (Pvt) Ltd",
            Phone = "0771112222",
            TinNumber = "987654321",
            IsVatRegistered = true,
            CreditLimitMinor = Money.ToMinorUnits(5000m)
        });
        var foundByTin = await custSvc.SearchAsync("987654321");
        Assert.Single(foundByTin);
        Assert.Equal("987654321", foundByTin[0].TinNumber);
        Assert.True(foundByTin[0].IsVatRegistered);

        // 7. Shift open + Cash In + Expense recording
        var shiftId = await cashSvc.OpenShiftAsync("TERM-01", cashier.UserId, Money.ToMinorUnits(5000m));
        await cashSvc.RecordCashInOutAsync(shiftId, isCashIn: true, Money.ToMinorUnits(1000m), "Extra float", cashier.UserId);
        var expCatId = await financeSvc.CreateExpenseCategoryAsync("Utilities");
        await financeSvc.RecordExpenseAsync(new Expense
        {
            CategoryId = expCatId,
            Category = "Utilities",
            AmountMinor = Money.ToMinorUnits(500m),
            PaymentMethod = PaymentMethod.Cash,
            ExpenseDateLocal = today.ToString("yyyy-MM-dd"),
            Description = "Ice bags",
            CreatedByUserId = cashier.UserId
        }, shiftId);

        // 8. Hold & resume cart + live promotion + coupon + split-tender checkout + Tax Invoice serial
        var tea = (await prodRepo.GetByIdAsync(teaId))!;
        var cart = new CartService();
        cart.AddProduct(tea, Quantity.ToMilliUnits(3)); // 3 * 900 = 2700
        cart.SetCustomer(custId, "Nimal Enterprises (Pvt) Ltd");
        var heldId = await salesRepo.HoldCartAsync(new HeldCart { Label = "E2E Hold", CartJson = cart.Serialize(), CashierUserId = cashier.UserId });
        var heldList = await salesRepo.GetHeldCartsAsync();
        Assert.Contains(heldList, h => h.HeldCartId == heldId);
        var resumedCart = new CartService();
        resumedCart.LoadFromJson(heldList.First(h => h.HeldCartId == heldId).CartJson);
        await salesRepo.DeleteHeldCartAsync(heldId);
        Assert.Single(resumedCart.Lines);

        var promoId = await promoRepo.CreateAsync(new AdvancedPromotion
        {
            Name = "E2E Tea Promo",
            PromotionType = DiscountType.Percentage,
            DiscountValue = 10m,
            MinBillMinor = Money.ToMinorUnits(1000m),
            IsActive = true
        });
        await promoRepo.CreateCouponAsync(promoId, "TEA10", usageLimit: 50);
        var promos = await promoRepo.GetAllAsync(activeOnly: true);
        var coupons = await promoRepo.GetCouponsAsync();
        var eval = PromotionEngine.Evaluate(
            new[] { new PromoCartLineInput(tea.ProductId, tea.CategoryId, tea.ProductName, tea.SellingPriceMinor, Quantity.ToMilliUnits(3)) },
            promos, DateTime.Now, null, "TEA10", coupons);
        Assert.Equal(Money.ToMinorUnits(270m), eval.TotalDiscountMinor); // 10% of 2700
        resumedCart.SetBillDiscount(DiscountType.FixedAmount, Money.FromMinorUnits(eval.TotalDiscountMinor));

        var checkoutSvc = new CheckoutService(salesRepo, storeName: profile.StoreName, storeProfile: profile);
        // Payable = 2700 - 270 = 2430. Split: 1000 Cash + 1430 Customer Credit
        var saleRes = await checkoutSvc.CompleteCheckoutAsync(
            resumedCart,
            new[]
            {
                new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(1000m)),
                new CheckoutPaymentInput(PaymentMethod.CustomerCredit, Money.ToMinorUnits(1430m))
            },
            cashier.UserId,
            cashier.DisplayName,
            customerId: custId,
            cashSessionId: shiftId,
            localNow: today.AddHours(11));

        saleRes.Receipt.CustomerName = foundByTin[0].FullName;
        saleRes.Receipt.CustomerPhone = foundByTin[0].Phone;
        saleRes.Receipt.CustomerTin = foundByTin[0].TinNumber;
        saleRes.Receipt.IsTaxInvoice = true;
        saleRes.Receipt.TaxInvoiceSerial = await zRepo.AllocateMonthlyTaxInvoiceSerialAsync(today, "XFSM");

        var receiptText = EscPosReceiptFormatter.FormatPlainText(saleRes.Receipt);
        Assert.Contains("TAX INVOICE", receiptText);
        Assert.Contains("XFSM_00001", receiptText);
        Assert.Contains("987654321", receiptText);
        Assert.Contains("XONIT FLAGSHIP SUPERMARKET", receiptText);
        Assert.Contains("PV-556677", receiptText);
        Assert.Contains("Exchange within 7 days", receiptText);

        // Append to tamper-evident EJ & record promo usage
        await ejRepo.AppendAsync("Sale", "TERM-01", cashier.UserId, saleRes.Sale.ReceiptNumber, new { saleRes.Sale.TotalMinor });
        await promoRepo.RecordSaleApplicationsAsync(saleRes.Sale.SaleId, eval.AppliedPromotions);

        // Stock reduced from 10 -> 7
        Assert.Equal(Quantity.ToMilliUnits(7), await invRepo.GetSellableStockMilliAsync(teaId, today));

        // 9. Customer credit payment collection & statement ledger
        var newBalance = await custSvc.CollectCreditPaymentAsync(
            custId, Money.ToMinorUnits(430m), PaymentMethod.Cash, "CR-REC-1", "Partial settle", cashier.UserId, shiftId);
        Assert.Equal(Money.ToMinorUnits(1000m), newBalance);
        Assert.Equal(2, (await custSvc.GetLedgerAsync(custId)).Count);

        // 10. Recent bills lookup + Void second sale restoring exact stock + Return 1 unit on first sale
        var secondCart = new CartService();
        secondCart.AddProduct(tea, Quantity.ToMilliUnits(2)); // 1800
        var voidCandidate = await checkoutSvc.CompleteCheckoutAsync(
            secondCart,
            new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(1800m)) },
            cashier.UserId, cashier.DisplayName, cashSessionId: shiftId, localNow: today.AddHours(12));
        Assert.Equal(Quantity.ToMilliUnits(5), await invRepo.GetSellableStockMilliAsync(teaId, today));

        var recentBills = await salesRepo.GetByDateRangeAsync(today.AddDays(-30).ToString("yyyy-MM-dd"), today.ToString("yyyy-MM-dd"), 50);
        Assert.Equal(2, recentBills.Count);

        await salesRepo.VoidSaleAtomicAsync(voidCandidate.Sale.SaleId, "Wrong item scanned", admin.UserId, today, shiftId);
        await lpRepo.RecordEventAsync(new SecurityEvent
        {
            EventType = "VoidSale", UserId = admin.UserId, TerminalId = "TERM-01",
            RelatedEntityType = "Sale", RelatedEntityId = voidCandidate.Sale.ReceiptNumber,
            AmountMinor = voidCandidate.Sale.TotalMinor, Reason = "Wrong item scanned", Severity = SecurityEventSeverity.High
        });
        await ejRepo.AppendAsync("VoidSale", "TERM-01", admin.UserId, voidCandidate.Sale.ReceiptNumber, new { Reason = "Wrong item scanned" });
        Assert.Equal(Quantity.ToMilliUnits(7), await invRepo.GetSellableStockMilliAsync(teaId, today));

        // Partial return of 1 unit from first sale
        await salesReturnSvc.ProcessCustomerReturnAsync(
            saleRes.Sale,
            saleRes.Sale.Items[0],
            Quantity.ToMilliUnits(1),
            ItemInspectionStatus.Acceptable,
            reason: "Customer changed mind",
            userId: admin.UserId,
            localDate: today);
        Assert.Equal(Quantity.ToMilliUnits(8), await invRepo.GetSellableStockMilliAsync(teaId, today));

        // 11. X-Report, shift close, Z-Report, EJ verify, RAMIS JSON, CSV & HTML exports
        var todayStr = today.ToString("yyyy-MM-dd");
        var expectedCash = await cashSvc.GetExpectedCashAsync(shiftId);
        var xRep = await zRepo.BuildXReportAsync(todayStr, shiftId);
        Assert.Equal(1, xRep.VoidCount);
        Assert.True(xRep.GrossSalesMinor > 0);

        await cashSvc.CloseShiftAsync(shiftId, expectedCash, "Balanced close");
        var zRep = await zRepo.CloseAndSaveZReportAsync(todayStr, "TERM-01", shiftId, admin.UserId, expectedCash, expectedCash);
        Assert.Equal(0L, zRep.VarianceMinor);

        var ejCheck = await ejRepo.VerifyChainAsync();
        Assert.True(ejCheck.IsValid, ejCheck.Error);
        Assert.True(ejCheck.EntriesChecked >= 3);

        var kpis = await reportRepo.GetKpisForRangeAsync(todayStr, todayStr, today);
        Assert.True(kpis.TransactionCount >= 1);

        var vat = TaxCalculator.Calculate(saleRes.Sale.TotalMinor, TaxCalculator.StandardVatBasisPoints, isTaxInclusive: true);
        var ramisJson = new RamisComplianceExporter().ExportJsonBundle(new[]
        {
            new FiscalInvoicePayload(profile.StoreName, profile.Tin!, foundByTin[0].FullName, foundByTin[0].TinNumber,
                saleRes.Receipt.TaxInvoiceSerial!, saleRes.Sale.ReceiptNumber, todayStr,
                vat.NetExclVatMinor, vat.VatMinor, vat.GrossInclVatMinor, "LKR", "GENESIS")
        }, DateTime.UtcNow);
        using (var doc = JsonDocument.Parse(ramisJson))
            Assert.Equal("IRD-RAMIS-1.0", doc.RootElement.GetProperty("SchemaVersion").GetString());

        var csvPath = Path.Combine(_tempDir, "sales.csv");
        CsvExportService.WriteCsvFile(csvPath, new[] { "Receipt", "Total" }, new[] { new[] { saleRes.Sale.ReceiptNumber, Money.Format(saleRes.Sale.TotalMinor) } });
        Assert.True(File.Exists(csvPath));

        var htmlPath = Path.Combine(_tempDir, "sales.html");
        HtmlReportExporter.WriteHtmlFile(htmlPath, HtmlReportExporter.BuildTableReportHtml(
            profile.StoreName, profile.Tin, "E2E Daily Sales", todayStr,
            new[] { "Receipt", "Total" },
            new[] { new[] { saleRes.Sale.ReceiptNumber, Money.Format(saleRes.Sale.TotalMinor) } },
            new[] { ("Revenue", Money.Format(kpis.RevenueMinor)) }));
        Assert.Contains("123456789", await File.ReadAllTextAsync(htmlPath));

        // 12. Daily backup + Encrypted backup + Decrypt + SQLite integrity_check
        var dailyDir = Path.Combine(_tempDir, "backups_daily");
        var backupRec = await backupSvc.CreateBackupAsync(dailyDir, "daily");
        Assert.Equal("ok", backupRec.IntegrityStatus);
        Assert.True(backupSvc.HasBackupForDate(dailyDir, "daily", DateTime.UtcNow));

        var encPath = backupRec.FilePath + ".xnbk";
        var decPath = Path.Combine(_tempDir, "restored_test.db");
        EncryptedBackupService.EncryptFile(backupRec.FilePath, encPath, "E2E-Strong-Key!2026");
        EncryptedBackupService.DecryptFile(encPath, decPath, "E2E-Strong-Key!2026");
        Assert.Equal("ok", await backupSvc.VerifyIntegrityAsync(decPath));

        // Confirm audit logs & loss prevention records persisted
        Assert.NotEmpty(await auditRepo.GetRecentAsync(50));
        Assert.NotEmpty(await lpRepo.GetEventsAsync(limit: 20));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }
}

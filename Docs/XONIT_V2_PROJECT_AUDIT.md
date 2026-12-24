# XONIT POS 2.0 — Project Audit Report

**Audit Date:** 2026-12-24  
**Scope:** Implementation Task 001 (V2 Plan §11) — Read-only source code, database, build, and test audit  
**Baseline Solution:** `Standalone-POS/XONIT.RetailPOS.sln` (.NET 8 SDK `8.0.428`, WinForms, SQLite, Dapper, Serilog, xUnit)  
**Code Changes Made:** None (strictly audit & preparation only)

---

## 1. Build, Test & Benchmark Baseline

### Restore & Build
Command executed: `dotnet restore Standalone-POS/XONIT.RetailPOS.sln` → `dotnet build Standalone-POS/XONIT.RetailPOS.sln --no-restore -c Debug`

| Project | Target Framework | Output | Result |
| --- | --- | --- | --- |
| `RetailPOS.Core` | `net8.0` | `RetailPOS.Core.dll` | Succeeded (0 warnings, 0 errors) |
| `RetailPOS.Application` | `net8.0` | `RetailPOS.Application.dll` | Succeeded (0 warnings, 0 errors) |
| `RetailPOS.Infrastructure` | `net8.0` | `RetailPOS.Infrastructure.dll` | Succeeded (0 warnings, 0 errors) |
| `RetailPOS.Desktop` | `net8.0-windows` | `XONIT.RetailPOS.dll` | Succeeded (0 warnings, 0 errors) |
| `RetailPOS.Updater` | `net8.0` | `RetailPOS.Updater.dll` | Succeeded (0 warnings, 0 errors) |
| `RetailPOS.Tests` | `net8.0` | `RetailPOS.Tests.dll` | Succeeded (0 warnings, 0 errors) |

- **Total build time:** 5.55 s (0 warnings, 0 errors)
- **Observation:** `src/RetailPOS.Updater/obj/project.assets.json` was absent before `dotnet restore`; restoring recreated it in 2 ms.
- **Sandbox note:** NuGet restore requires access to `%APPDATA%\NuGet\NuGet.Config`, which is restricted inside standard sandbox execution.

### Test & Benchmark Results
Command executed: `dotnet test Standalone-POS/XONIT.RetailPOS.sln --no-build -c Debug --verbosity normal`

- **Total tests:** 39
- **Passed:** 39
- **Failed:** 0
- **Skipped:** 0
- **Total test run duration:** 5.60 s (xUnit execution 4.84 s)

Key timing observations from test output:
- `CatalogBenchmarkTests.LargeCatalog_50000Products_BarcodeLookupAndSearchMeetTargets`: **~4 s** total (includes inserting 50,000 products + 50,000 barcodes in one transaction, verifying indexed barcode lookup **< 200 ms**, and paginated search **< 1,000 ms**). Exact per-query millisecond timings and memory/CPU metrics are not logged by the test yet.
- `CheckoutFlowTests.Checkout_CommitsAtomicallyWithFefoCogs_SplitPayment_Idempotency_AndSurvivesPrintFailure`: **217 ms**.
- `CatalogBenchmarkTests.AtomicCheckout_RollsBackCompletelyOnInsufficientStock`: **250 ms**.
- `InventoryFefoTests.FefoOrdering_AllocatesEarliestExpiryFirst_AndExcludesExpiredAndBlocked`: **229 ms**.
- `InventoryFefoTests.StockAndExpiryFiltersAndAlertSummary_ReturnExpectedBuckets`: **172 ms**.
- `ReportRepositoryTests.DashboardKpisAndReports_ComputeCanonicalGrossProfitAndLosses`: **315 ms**.
- `CommercialFeaturesTests.BackupAndRestore_PreservesDataWithValidIntegrityCheck`: **176 ms**.
- `CommercialFeaturesTests.LicenseVerifier_AcceptsValidSignature_RejectsTamperedOrWrongInstallation`: **415 ms**.
- `AuthServiceTests`: **182 ms** / **89 ms** (note: tests lower PBKDF2 iterations from default `210,000` to `10,000` for speed).

> **Note:** Memory usage, CPU usage, HDD I/O, and physical legacy Windows 10 22H2 (4 GB RAM, Core i3 2nd Gen) measurements were **not** captured in this audit and remain open (see V1 roadmap item 8.3 and V2 Milestone 7).

---

## 2. Six-Project Source Inventory

| Project | Files | Key Types |
| --- | --- | --- |
| `RetailPOS.Core` | 15 `.cs` | Entities (`Category`, `Unit`, `Product`, `ProductBarcode`, `Supplier`, `Purchase`, `PurchaseItem`, `StockBatch`, `StockMovement`, `Sale`, `SaleItem`, `SaleBatchAllocation`, `Payment`, `ReturnRecord`, `ReturnItem`, `HeldCart`, `User`, `AppSetting`, `AuditLog`, `BackupRecord`, `UpdateHistoryRecord`), Enums (`BatchStatus`, `ExpiryStatus`, `StockMovementType`, `PaymentMethod`, `DiscountType`, `ReturnType`, `ItemInspectionStatus`, `SaleStatus`, `PaperWidth`, `StockStatusFilter`, `ExpiryFilterOption`), `Money`, `Quantity`, `DomainExceptions`, DTOs, repository & hardware interfaces |
| `RetailPOS.Application` | 5 `.cs` | `AuthService`, `CartService`, `CheckoutService`, `InventoryService`, `ProductService` |
| `RetailPOS.Infrastructure` | 15 `.cs` | `AppDataPaths`, `DatabaseMigrationRunner`, `SqliteConnectionFactory`, `SqliteBackupService`, `EscPosReceiptFormatter`, `EscPosReceiptPrinter`, `ScaleProtocolParser`, `NullWeighingScale`, `PoleDisplayFormatter`, `MemoryCustomerDisplay`, `PosLoggerFactory`, `LicenseVerifier`, `Pbkdf2PasswordHasher`, `InventoryRepository`, `StockMovementRepository`, `CategoryRepository`, `UnitRepository`, `ProductRepository`, `ReportRepository`, `SalesRepository`, `SettingsRepository`, `AuditLogRepository`, `UserRepository` |
| `RetailPOS.Desktop` | 13 `.cs` | `Program`, `AppServices`, `XonitTheme`, `LoginForm`, `SetupAdminForm`, `MainForm`, `PaymentDialog`, `ReceiptPreviewDialog`, `PosView`, `ProductsView`, `InventoryView`, `RestockingView`, `ReportsView`, `SettingsView` |
| `RetailPOS.Updater` | 2 `.cs` | `Program`, `PackageVerifier` |
| `RetailPOS.Tests` | 11 `.cs` | `CoreDomainTests`, `HardwareAdaptersTests`, `AuthServiceTests`, `CheckoutFlowTests`, `CommercialFeaturesTests`, `DatabaseMigrationTests`, `InventoryFefoTests`, `ProductServiceTests`, `ReportRepositoryTests`, `SystemInfrastructureTests`, `CatalogBenchmarkTests` |

Packaging / CI files:
- `database/migrations/001_initial_schema.sql` (embedded into `RetailPOS.Infrastructure` assembly)
- `installer/XONIT.RetailPOS.iss` (Inno Setup script storing runtime data in `{commonappdata}\XONIT\RetailPOS`)
- `scripts/publish-win-x64.ps1` (self-contained win-x64 publish with ReadyToRun for Desktop + Updater)
- `.github/workflows/ci.yml` (restore, build Release, test, publish artifact)

---

## 3. Existing Feature Verification Matrix

Status definitions per V2 Plan §11:
- **Fully implemented and tested** — Code complete, wired end-to-end, covered by passing automated tests.
- **Implemented but incomplete** — Working core code exists, but missing validations, edge cases, or full workflow scope.
- **Partially wired** — Infrastructure/service exists, but UI or startup path does not fully connect it.
- **Not implemented** — Not present in codebase (schema placeholder or V2 requirement only).
- **Requires testing** — Code exists with no automated test coverage or needs real-hardware validation.

| Feature | Classification | Evidence & Notes |
| --- | --- | --- |
| **Authentication** (setup, login, change password, recovery, lockout) | Fully implemented and tested | `AuthService.cs`, `UserRepository.cs`, `Pbkdf2PasswordHasher.cs`, `LoginForm.cs`, `SetupAdminForm.cs`; 2 passing integration tests. Single-admin only; no roles/permissions yet. |
| **Session inactivity lock** | Implemented but incomplete | `MainForm.cs` locks after 15 min, but does not update `_currentUser` after re-login and only listens to `MainForm` `KeyDown`/`MouseMove` (misses child control clicks). |
| **Product management** (CRUD, categories, multiple barcodes, soft delete, search, pagination) | Implemented but incomplete | `ProductService.cs`, `ProductRepository.cs`, `ProductsView.cs`; tested end-to-end (`ProductServiceTests`). Clearing `PrimaryBarcode` leaves stale `IsPrimary=1` row in `Barcodes`. No image/brand/tax/wholesale/CSV import/export/price history. |
| **POS checkout** (scan, cart, qty, discounts, atomic commit, idempotency) | Implemented but incomplete | `CartService.cs`, `CheckoutService.cs`, `SalesRepository.cs`, `PosView.cs`; tested (`CheckoutFlowTests`, `CatalogBenchmarkTests`). Idempotency hit does not hydrate `sale.SaleId`/`ReceiptNumber`/`TotalCogsMinor`. Receipt numbering uses `COUNT(*)` outside transaction. No void, no customer selection, no price override. |
| **Held carts & crash recovery** | Fully implemented and tested | `HeldCarts` table + `SalesRepository.HoldCartAsync`/`GetHeldCartsAsync`/`DeleteHeldCartAsync` (tested in `CheckoutFlowTests`) and `active_cart.json` snapshot recovery in `PosView.cs` (recovery dialog itself not automated-tested). |
| **Payments** (Cash, Card, Split) | Implemented but incomplete | `PaymentDialog` records Cash/Card/Split lines and change. **Defect:** Cash `Payment.AmountMinor` stores tendered cash *including change*, overstating cash totals in `ReportRepository.GetPaymentReportAsync`. No bank transfer, customer credit, or store credit. |
| **FEFO stock allocation** | Fully implemented and tested | `InventoryService.CalculateFefoAllocation` + `SalesRepository.CommitSaleAtomicAsync` + `InventoryRepository.GetSellableBatchesFefoAsync`; tested (`InventoryFefoTests`, `CheckoutFlowTests`). Expired/blocked batches excluded; oldest-received tie-break. |
| **Expiry alerts & batch operations** | Implemented but incomplete | `InventoryService` + `InventoryRepository.SearchBatchesAsync` support all buckets (tested). **UI defect:** `InventoryView` calls `GetExpiryAlertsAsync(365, DateTime.Today)`, hiding non-expiring batches and batches expiring >365 days out. |
| **Purchase orders & suppliers** | Implemented but incomplete | `RestockingView.cs` + `InventoryRepository.RecordPurchaseAsync` immediately creates stock batches and movements in one step. No PO draft/approval/partial receiving/GRN/supplier invoice/payable workflow. Product dropdown capped at 100 items; single line item per dialog. |
| **Customer returns** | Implemented but incomplete | `SalesRepository.RecordReturnAsync` restocks acceptable items and skips damaged/expired (tested in `CheckoutFlowTests`). Missing returned-quantity limit check, `FullyReturned` status transition, discount-prorated refund calculation, and original `SaleBatchAllocations` lookup. |
| **Supplier returns** | Implemented but incomplete | `SalesRepository.RecordReturnAsync` + `RestockingView.OpenSupplierReturnAsync`. Does not prevent negative batch quantity; UI dropdown hides no-expiry/>365d batches. No automated test for supplier return path. |
| **Reports & dashboard KPIs** | Implemented but incomplete | `ReportRepository.cs` + `ReportsView.cs`; KPIs/loss report tested (`ReportRepositoryTests`). `GetDailySalesReportAsync` and `GetProductSalesReportAsync` ignore returns; cash payment report includes change; KPI row always uses `DateTime.Today` regardless of date filter; no CSV/Excel/PDF export or printing; no direct profit/net profit with expenses. |
| **Backup & restore** | Implemented but incomplete | `SqliteBackupService.cs` uses WAL-safe `BackupDatabase` + `PRAGMA integrity_check` (tested in `CommercialFeaturesTests`). Missing daily auto-backup scheduler, retention cleanup, pre-migration backup, and restore connection flushing. |
| **License verification** | Partially wired | `LicenseVerifier.cs` RSA-SHA256 logic is implemented and tested (`CommercialFeaturesTests`). However, `SettingsView.ActivateLicenseAsync` only saves raw JSON to `AppSettings` without calling `Verify`, and startup never checks license status. |
| **Receipt printing (ESC/POS)** | Partially wired | `EscPosReceiptFormatter` + `EscPosReceiptPrinter` tested (`HardwareAdaptersTests`). `AppServices` constructs `new CheckoutService(Sales)` with **no printer** and **default store name**, so auto-printing on checkout never triggers; printing works only via Settings test print or clicking Print in `ReceiptPreviewDialog`. No Windows print-driver/spooler adapter. |
| **Weighing scale & customer display** | Partially wired | `ScaleProtocolParser` and `PoleDisplayFormatter` are implemented and unit tested. Live serial port drivers do not exist (`NullWeighingScale` and `MemoryCustomerDisplay` only). |
| **Standalone updater (`RetailPOS.Updater`)** | Implemented but incomplete / Requires testing | `PackageVerifier.cs` implements SHA-256 + RSA-SHA256 verification. **Gaps:** No automated tests; no HTTP download; raw `File.Copy` DB backup (unsafe with WAL); no binary backup or automatic rollback; no migration execution or `UpdateHistory` logging; no running-process guard. |
| **Expenses** | Not implemented (schema only) | `Expenses` table exists in `001_initial_schema.sql`; no entity, repository, service, or UI exists. |
| **Customers / Loyalty / Credit** | Not implemented | Not in schema or code. |
| **Cash sessions / Cash drawer / Financial accounts** | Not implemented | Not in schema or code. |
| **Employees / Roles / Permissions / Approvals** | Not implemented | Only flat `Users` table with no role/permission tables. |
| **Stock counts & transfers** | Not implemented | Not in schema or code. |
| **Promotions / Bundles / Wholesale / Price history** | Not implemented | Not in schema or code. |
| **Legacy Windows hardware validation** | Requires testing | Listed as open item 8.3 in `Docs/DEVELOPMENT_ROADMAP.md`. |

---

## 4. Identified Bugs, Integrity Risks & Technical Debt

### High Severity (Financial / Stock Integrity / Security)

| ID | Area | File & Lines | Description |
| --- | --- | --- | --- |
| **BUG-01** | Returns | `SalesRepository.cs:305-450` | `RecordReturnAsync` does not validate that cumulative returned quantity ≤ original `SaleItem.QuantityMilli`. Items can be returned repeatedly. |
| **BUG-02** | Returns | `SalesRepository.cs:403-412` | Supplier return deducts `RemainingQuantityMilli - @Qty` with no lower-bound check; can produce **negative stock**. |
| **BUG-03** | Returns | `InventoryView.cs:237-239` | Customer return dialog computes refund from `UnitPriceMinor` (ignoring item/bill discounts) and assigns `BatchId = batches.FirstOrDefault()?.BatchId` instead of reading the original sale's `SaleBatchAllocations`. |
| **BUG-04** | Payments / Reports | `PosDialogs.cs:139-143`, `ReportRepository.cs:143-159` | Over-tendered cash payments store full cash tendered (including change given) in `Payments.AmountMinor`. `GetPaymentReportAsync` therefore overstates Cash totals by total change given. |
| **BUG-05** | Reports | `ReportRepository.cs:30-80`, `88-141` | `GetDailySalesReportAsync` and `GetProductSalesReportAsync` ignore returns entirely. `GetDashboardKpisAsync` subtracts returns from revenue but does **not** reverse COGS for restocked returned items, understating gross profit. |
| **BUG-06** | Checkout | `SalesRepository.cs:79-89` | On `IdempotencyKey` hit, `CommitSaleAtomicAsync` returns `existingId` without populating `sale.SaleId`, `sale.ReceiptNumber`, or `sale.TotalCogsMinor`. Caller receives an inaccurate `Sale` object. |
| **BUG-07** | Checkout | `SalesRepository.cs:60-68`, `CheckoutService.cs:58` | Receipt number uses `SELECT COUNT(*) ... + 1` **outside** the atomic commit transaction; susceptible to collisions under concurrent submissions or after any row deletion. |
| **BUG-08** | Security | `MainForm.cs:152-163` | `LockSession()` ignores `login.AuthenticatedUser` on unlock and never updates `_currentUser`. Must be fixed before adding multi-user roles in V2. |
| **BUG-09** | Updater | `RetailPOS.Updater/Program.cs:41-50` | Uses raw `File.Copy` for DB backup (WAL-unsafe), does not back up binaries, does not roll back on extract failure, does not run migrations, and does not check if `XONIT.RetailPOS.exe` is running. |

### Medium Severity (Incomplete Wiring / UX / Accuracy)

| ID | Area | File & Lines | Description |
| --- | --- | --- | --- |
| **BUG-10** | Inventory UI | `InventoryView.cs:101`, `RestockingView.cs:172` | Both screens call `GetExpiryAlertsAsync(365, DateTime.Today)`, hiding batches with `ExpiryDate IS NULL` and batches expiring >365 days out. Users cannot view/adjust/return non-expiring stock from the UI. |
| **BUG-11** | Licensing | `SettingsView.cs:212-218`, `Program.cs` | `LicenseVerifier.Verify` is never called during activation or startup; arbitrary JSON can be saved as a "license." |
| **BUG-12** | Printing | `AppServices.cs:58` | `CheckoutService` is instantiated without `IReceiptPrinter`, store name, or configured `StoreId`/`TerminalId`. Automatic post-checkout printing never runs, and `StoreName` always defaults to `"XONIT Retail Store"`. |
| **BUG-13** | Receipt Reprint | `PosView.cs:368` | Reprint dialog passes `_cashier.DisplayName` (current user) instead of the original sale's cashier name. |
| **BUG-14** | Product Barcodes | `ProductRepositories.cs:350-390` | Updating a product to clear `PrimaryBarcode` sets `Products.PrimaryBarcode = NULL` but leaves the previous barcode row marked `IsPrimary = 1` in `Barcodes`. |
| **BUG-15** | Returns Status | `SalesRepository.cs:438` | `RecordReturnAsync` always sets `SaleStatus.PartiallyReturned`, never `FullyReturned`. |
| **BUG-16** | Reports UI | `ReportsView.cs:122` | KPI strip always queries `DateTime.Today` regardless of the selected `FROM`/`TO` date range. |
| **BUG-17** | Reports Precision | `ReportRepository.cs:169` | `GetLossReportAsync` uses floating-point SQL division `ROUND(ABS(...) * UnitCostMinor / 1000.0)` instead of integer-safe scaling. |
| **BUG-18** | Backup Restore | `SqliteBackupService.cs:55-70` | `RestoreBackupAsync` copies into a pooled connection without clearing connection pools or creating a safety backup of the live DB first; restoring also overwrites `BackupHistory`. |
| **BUG-19** | Dropdown Caps | `InventoryView.cs:274`, `RestockingView.cs:112` | Product pickers in Receive Batch and Purchase Order dialogs fetch only page 1 with `PageSize = 100`, making products beyond #100 unreachable in large catalogs. |
| **BUG-20** | Session Lock UX | `MainForm.cs:133-147` | Inactivity timer resets only on `MainForm.KeyDown` and `MouseMove`, missing mouse activity on child controls. |

### Low Severity (Technical Debt / Architecture / Docs)

| ID | Area | File & Lines | Description |
| --- | --- | --- | --- |
| **TD-01** | Layering | `ReportsView.cs`, `InventoryView.cs`, `RestockingView.cs`, `ProductsView.cs` | WinForms controls call repositories directly (`_services.Inventory`, `_services.Sales`, `_services.Products`, `_services.Reports`) instead of going exclusively through application services (violates V2 Rule 3). |
| **TD-02** | Performance | `ProductRepositories.cs:128-146`, `200-220` | `ProductSelectSql` runs a correlated `StockBatches` subquery per product row; leading-wildcard `LIKE '%term%'` bypasses `idx_products_name` B-tree index; `SearchAsync` repeats the correlated subquery in `COUNT(*)`. |
| **TD-03** | UI Rendering | `*View.cs` | Grids clear and re-add rows without `SuspendLayout`/`ResumeLayout` or `DoubleBuffered`, risking flicker on older hardware. |
| **TD-04** | Time Determinism | `InventoryRepositories.cs:85` | `GetBatchesExpiringBeforeAsync` uses `DateTime.Today` directly instead of accepting `todayLocal`. |
| **TD-05** | Docs Drift | `README.md:47` | Still states *"Currently initializing Milestone 1 — Foundation"* while `DEVELOPMENT_ROADMAP.md` marks Milestones 1–7 and 8.1–8.2 complete. |
| **TD-06** | Enum Consistency | `PosEnums.cs` | `PaymentMethod.Split = 3` is defined in enum, unused in `Payments` rows (split checkout writes separate `Cash` and `Card` rows — preferred, but enum comment/usage should be clarified). |
| **TD-07** | Error Handling | `PosView.cs:436-464`, `Pbkdf2PasswordHasher.cs:36` | Empty `catch { }` blocks swallow snapshot recovery errors silently. `VerifySecret` does not guard against corrupt Base64 strings. |
| **TD-08** | Missing Tests | `RetailPOS.Tests` | No tests for `RetailPOS.Updater`, concurrent last-unit checkout race, supplier return negative-stock protection, or customer return over-return validation. |

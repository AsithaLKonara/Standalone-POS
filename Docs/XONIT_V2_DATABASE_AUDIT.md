# XONIT POS 2.0 — Database Audit Report

**Audit Date:** 2026-12-24  
**Source of Truth:** `Standalone-POS/database/migrations/001_initial_schema.sql` (334 lines)  
**Database Engine:** SQLite (WAL mode, `PRAGMA foreign_keys = ON`, `PRAGMA synchronous = NORMAL`, `PRAGMA busy_timeout = 5000`)  
**Migration Strategy:** Versioned SQL scripts embedded in `RetailPOS.Infrastructure` (`RetailPOS.Infrastructure.Migrations.<version>_<description>.sql`), executed inside per-migration transactions by `DatabaseMigrationRunner`.

---

## 1. Conventions & Existing Strengths

- **Money:** Stored as `INTEGER` minor units (scale `100`, e.g. `12550` = Rs. `125.50`). Zero floating-point columns in schema.
- **Quantities:** Stored as `INTEGER` milli-units (scale `1000`, e.g. `1250` = `1.250 kg`). Supports whole and decimal units accurately.
- **Timestamps:** UTC ISO-8601 `TEXT` (`"O"` format) for audit/history columns; local business date `YYYY-MM-DD` `TEXT` (`SaleDate`, `ReturnDate`, `ExpenseDate`, `ExpiryDate`, `ManufacturingDate`) for deterministic reporting and expiry comparison.
- **Case-insensitive identifiers:** `COLLATE NOCASE` on `Categories.Name`, `Units.Code`, `Products.Sku`, `Barcodes.Barcode`, `Users.Username`.
- **Snapshot isolation on sales:** `SaleItems` copies `ProductName`, `Sku`, `UnitCode`, and `UnitPriceMinor` at time of sale so future catalog edits never alter historical receipts.
- **Batch-level COGS traceability:** `SaleBatchAllocations` links each `SaleItem` to the exact `StockBatch` rows consumed and their `UnitCostMinor`.
- **Idempotency:** `Sales.IdempotencyKey` has a `UNIQUE` constraint preventing duplicate sale creation.

---

## 2. Actual Existing Schema Inventory (21 Tables)

| # | Table | PK | Foreign Keys | Key Unique/Indexes | Seeded Data / Notes |
| --- | --- | --- | --- | --- | --- |
| 1 | `DatabaseMigrations` | `Version` | — | — | Tracks applied migration versions (`001`) |
| 2 | `Categories` | `CategoryId` | — | `UNIQUE Name NOCASE` | Seeded: `General` |
| 3 | `Units` | `UnitId` | — | `UNIQUE Code NOCASE` | Seeded: `PCS`, `KG`, `G`, `L`, `ML`, `PKT`, `BOX` (missing V2 `BOTTLE`, `PACK`, `DOZEN`) |
| 4 | `Products` | `ProductId` | `CategoryId → Categories`, `UnitId → Units` | `UNIQUE idx_products_sku`, `idx_products_name`, `idx_products_category` | Soft delete via `IsActive` |
| 5 | `Barcodes` | `BarcodeId` | `ProductId → Products (ON DELETE CASCADE)` | `UNIQUE idx_barcodes_code`, `idx_barcodes_product` | Supports multiple barcodes per product |
| 6 | `Suppliers` | `SupplierId` | — | — | Soft delete via `IsActive` |
| 7 | `Purchases` | `PurchaseId` | `SupplierId → Suppliers` | `UNIQUE ReferenceNumber` | No PO status, invoice #, or payable tracking yet |
| 8 | `PurchaseItems` | `PurchaseItemId` | `PurchaseId → Purchases`, `ProductId → Products` | *(missing index on `PurchaseId`)* | Stores optional batch/mfg/expiry dates |
| 9 | `StockBatches` | `BatchId` | `ProductId → Products`, `SupplierId → Suppliers`, `PurchaseId → Purchases` | `idx_batches_product`, `idx_batches_expiry`, `idx_batches_fefo(ProductId, Status, ExpiryDate, ReceivedAtUtc)` | Status: `1=Active, 2=Blocked, 3=Expired, 4=Depleted` |
| 10 | `StockMovements` | `MovementId` | `ProductId → Products`, `BatchId → StockBatches` | `idx_movements_product`, `idx_movements_date` | *(missing FK on `CreatedByUserId`)* |
| 11 | `Users` | `UserId` | — | `UNIQUE Username NOCASE` | Stores PBKDF2 hash/salt/iterations + recovery hash/salt + lockout state |
| 12 | `Sales` | `SaleId` | `CashierUserId → Users` | `UNIQUE TransactionId`, `UNIQUE ReceiptNumber`, `UNIQUE IdempotencyKey`, `idx_sales_date`, `idx_sales_created` | `StoreId`/`TerminalId` default `'STORE-01'`/`'TERM-01'` |
| 13 | `SaleItems` | `SaleItemId` | `SaleId → Sales`, `ProductId → Products` | `idx_saleitems_sale`, `idx_saleitems_product` | Snapshot + `CogsMinor` |
| 14 | `SaleBatchAllocations` | `AllocationId` | `SaleItemId → SaleItems`, `BatchId → StockBatches` | `idx_allocations_saleitem` | *(missing index on `BatchId`)* |
| 15 | `Payments` | `PaymentId` | `SaleId → Sales` | `idx_payments_sale` | Method: `1=Cash, 2=Card, 3=Split` |
| 16 | `Returns` | `ReturnId` | `SaleId → Sales`, `SupplierId → Suppliers`, `CreatedByUserId → Users` | `UNIQUE ReturnNumber`, `idx_returns_date` | `ReturnType`: `1=Customer, 2=Supplier` |
| 17 | `ReturnItems` | `ReturnItemId` | `ReturnId → Returns`, `ProductId → Products`, `SaleItemId → SaleItems`, `BatchId → StockBatches` | *(missing indexes on `ReturnId`, `SaleItemId`)* | `InspectionStatus`: `1=Acceptable, 2=Damaged, 3=Expired` |
| 18 | `HeldCarts` | `HeldCartId` | `CashierUserId → Users` | — | Stores serialized `CartState` JSON |
| 19 | `AppSettings` | `Key` | — | — | Key-value config table |
| 20 | `Expenses` | `ExpenseId` | *(missing FKs)* | *(missing index on `ExpenseDate`)* | Schema-only today; no code references it |
| 21 | `UpdateHistory` | `UpdateId` | — | — | Schema-only today; updater does not write to it |
| 22 | `AuditLogs` | `AuditLogId` | *(missing FK on `UserId`)* | `idx_auditlogs_created` | Used by `AuthService` |
| 23 | `BackupHistory` | `BackupId` | — | — | Used by `SqliteBackupService` |

*(Total: **23 tables** including `DatabaseMigrations`.)*

---

## 3. Actual ER Diagram (Current Schema)

```mermaid
erDiagram
    CATEGORIES ||--o{ PRODUCTS : categorizes
    UNITS ||--o{ PRODUCTS : measures
    PRODUCTS ||--o{ BARCODES : has_barcodes
    PRODUCTS ||--o{ STOCK_BATCHES : stocked_in
    PRODUCTS ||--o{ STOCK_MOVEMENTS : tracks_qty
    SUPPLIERS ||--o{ PURCHASES : supplies
    SUPPLIERS ||--o{ STOCK_BATCHES : sourced_from
    PURCHASES ||--o{ PURCHASE_ITEMS : contains
    PURCHASES ||--o{ STOCK_BATCHES : creates
    PRODUCTS ||--o{ PURCHASE_ITEMS : ordered_in
    STOCK_BATCHES ||--o{ STOCK_MOVEMENTS : mutated_by
    USERS ||--o{ SALES : rings_up
    USERS ||--o{ HELD_CARTS : holds
    USERS ||--o{ RETURNS : processes
    SALES ||--o{ SALE_ITEMS : contains
    SALES ||--o{ PAYMENTS : paid_by
    SALES ||--o{ RETURNS : may_have
    SALE_ITEMS ||--o{ SALE_BATCH_ALLOCATIONS : allocated_from
    STOCK_BATCHES ||--o{ SALE_BATCH_ALLOCATIONS : consumed_by
    PRODUCTS ||--o{ SALE_ITEMS : sold_as
    RETURNS ||--o{ RETURN_ITEMS : contains
    PRODUCTS ||--o{ RETURN_ITEMS : returned_as
    SALE_ITEMS ||--o{ RETURN_ITEMS : references
    STOCK_BATCHES ||--o{ RETURN_ITEMS : restocks_or_deducts
    SUPPLIERS ||--o{ RETURNS : receives_return
```

---

## 4. Mapping V2 Plan Logical Names → Actual Tables (No Duplicates!)

Per V2 Plan §4.3, we **MUST reuse** existing tables instead of creating duplicates:

| V2 Plan Logical Name | Actual Existing Table | Action for V2 |
| --- | --- | --- |
| `ProductBarcodes` | `Barcodes` | **Reuse** |
| `PurchaseOrders` | `Purchases` | **Extend** (`ALTER TABLE` to add `Status`, `ApprovedByUserId`, `ApprovedAtUtc`, `SupplierInvoiceNumber`, `DueDate`, `PaidAmountMinor`, `PaymentStatus`, `UpdatedAtUtc`) |
| `SalesReturns` | `Returns` | **Extend** (add `ApprovedByUserId`, `RefundMethod`, `Notes`, `StoreCreditAmountMinor`) |
| `SalesReturnItems` | `ReturnItems` | **Extend** (add `CogsReversedMinor`) |
| `SchemaMigrations` | `DatabaseMigrations` | **Reuse** |
| `Settings` | `AppSettings` | **Reuse** |
| `Employees` | `Users` | **Extend** (add `RoleId`, `EmployeeCode`, `Phone`, `Email`, `PinHash`, `PinSalt`, `MaxDiscountPercent`, `HireDate`, `IsSystemAccount`) |
| `Expenses` | `Expenses` | **Extend** (add `CategoryId`, `AccountId`, `PaymentMethod`, `ReferenceNumber`, `AttachmentPath`, `IsRecurring`, `Status`, `ApprovedByUserId`, `UpdatedAtUtc`) |

---

## 5. Schema Gaps & Financial Integrity Issues

1. **No `Sequences` / atomic receipt counter table:** Current receipt numbers rely on `SELECT COUNT(*) FROM Sales`. V2 should add a transactional `DocumentSequences` table (`Key`, `Prefix`, `NextNumber`, `UpdatedAtUtc`) incremented inside the checkout/PO/return transaction.
2. **Over-tendered cash vs net cash payment:** `Payments` stores raw tendered cash without distinguishing `TenderedAmountMinor` from `AppliedAmountMinor` (or change). Adding `TenderedAmountMinor` (or storing net `AmountMinor` = applied amount and keeping `ChangeMinor` on `Payments`/`Sales`) fixes cashbook reconciliation and payment reports.
3. **No sale void tracking:** Completed sales cannot be voided via a controlled workflow (`SaleStatus` lacks `Voided = 4`, and `Sales` lacks `VoidedAtUtc`, `VoidedByUserId`, `VoidReason`).
4. **No tax modeling:** `Products` lacks `TaxRateId` / `TaxInclusive`; `Sales` and `SaleItems` lack `TaxRateBasisPoints` and `TaxAmountMinor`.
5. **No customer, credit ledger, or loyalty tables:** `Customers`, `CustomerAccounts`, `CustomerLedger`, `LoyaltyAccounts`, `LoyaltyTransactions` are completely absent.
6. **No cash drawer / financial account tables:** `FinancialAccounts`, `CashSessions`, `CashMovements`, `SupplierInvoices`, `SupplierPayments` are completely absent.
7. **No RBAC tables:** `Roles`, `Permissions`, `RolePermissions`, `Approvals` are completely absent.
8. **No GRN separation from PO:** Currently `Purchases` immediately adds `StockBatches`. V2 needs `GoodsReceipts` and `GoodsReceiptItems` so POs never raise stock before receiving.
9. **No physical inventory count / stock transfer tables:** `StockCounts`, `StockCountItems`, `StockTransfers`, `StockTransferItems`, `Locations` are absent.
10. **No pricing/promotions/bundles:** `ProductPriceHistory`, `Promotions`, `PromotionRules`, `PromotionProducts`, `ProductBundles` are absent.
11. **Missing `CHECK` constraints:**
    - `StockBatches.RemainingQuantityMilli >= 0` (prevents DB-level negative stock, catches BUG-02 even if application logic fails).
    - `Products.SellingPriceMinor >= 0`, `CostPriceMinor >= 0`.
    - `Payments.AmountMinor >= 0`.
12. **Missing secondary indexes:**
    - `PurchaseItems(PurchaseId)`
    - `ReturnItems(ReturnId)`, `ReturnItems(SaleItemId)`
    - `SaleBatchAllocations(BatchId)`
    - `Sales(CashierUserId)`, `Sales(Status)`
    - `Expenses(ExpenseDate)`
    - `Returns(SaleId)`
    - Covering index `Products(IsActive, CategoryId, ProductName COLLATE NOCASE)`
13. **Missing FKs on legacy columns:** `Expenses.CreatedByUserId`, `StockMovements.CreatedByUserId`, `AuditLogs.UserId` lack formal foreign keys (can be handled cleanly when extending tables in SQLite or validated in services).
14. **Missing V2 units:** Seed `BOTTLE`, `PACK`, `DOZEN` in migration `009` (or `002`) with `INSERT OR IGNORE`.

---

## 6. Proposed Sequential Migration Plan (002 → 011)

All migrations will be added under `database/migrations/` (auto-embedded by `RetailPOS.Infrastructure.csproj`), tested against both fresh DBs and populated V1 DB copies, and wrapped in SQLite transactions.

| Migration | File | Scope | Reuses / Extends |
| --- | --- | --- | --- |
| **002** | `002_roles_permissions_and_sequences.sql` | `Roles`, `Permissions`, `RolePermissions`, `ApprovalRequests`, `DocumentSequences`, extend `Users` (`RoleId`, `EmployeeCode`, `Phone`, `Email`, `PinHash`, `PinSalt`, `MaxDiscountPercent`), seed 6 roles & granular permissions, assign existing admin user to `Owner` role | Extends `Users` |
| **003** | `003_finance_accounts_and_cash_sessions.sql` | `FinancialAccounts` (seed Main Cash Drawer, Bank/Card), `CashSessions`, `CashMovements`, extend `Payments` (`TenderedAmountMinor`, `AccountId`), extend `Sales` (`CashSessionId`, `TaxTotalMinor`, `VoidedAtUtc`, `VoidedByUserId`, `VoidReason`, `CustomerId`) | Extends `Payments`, `Sales` |
| **004** | `004_customers_credit_and_ledger.sql` | `CustomerGroups`, `Customers`, `CustomerAccounts`, `CustomerLedger` (credit sales, payments, adjustments) | New tables |
| **005** | `005_purchasing_grn_and_payables.sql` | Extend `Purchases` (PO workflow status/approval), `GoodsReceipts`, `GoodsReceiptItems`, `SupplierInvoices`, `SupplierPayments`, `SupplierProductCatalog` | Extends `Purchases`, `PurchaseItems` |
| **006** | `006_expenses_enhancement.sql` | `ExpenseCategories` (seed Rent, Electricity, Salaries, Transport, Maintenance, Misc), extend `Expenses` (`CategoryId`, `AccountId`, `PaymentMethod`, `ReferenceNumber`, `IsRecurring`, `Status`, `ApprovedByUserId`, `AttachmentPath`) | Extends `Expenses` |
| **007** | `007_returns_and_refunds_extension.sql` | Extend `Returns` (`ApprovedByUserId`, `RefundMethod`, `Notes`), extend `ReturnItems` (`CogsReversedMinor`), add `Refunds` table (linked to `Returns`, `Sales`, `FinancialAccounts`, `CashSessions`) | Extends `Returns`, `ReturnItems` |
| **008** | `008_stock_counts_and_transfers.sql` | `StockLocations` (seed Main Store, Backroom), `StockCounts`, `StockCountItems`, `StockTransfers`, `StockTransferItems`, optional `LocationId` on `StockBatches` | Extends `StockBatches` |
| **009** | `009_catalog_pricing_and_tax.sql` | `TaxRates`, `ProductPriceHistory`, extend `Products` (`Description`, `Brand`, `WholesalePriceMinor`, `TaxRateId`, `TaxInclusive`, `MaxStockLevelMilli`, `ImagePath`, `TrackExpiry`, `IsFavorite`, `IsBundle`), seed `BOTTLE`/`PACK`/`DOZEN` units | Extends `Products`, `Units` |
| **010** | `010_loyalty_promotions_and_bundles.sql` | `LoyaltyAccounts`, `LoyaltyTransactions`, `Promotions`, `PromotionRules`, `PromotionProducts`, `ProductBundles`, `ProductBundleItems` | New tables |
| **011** | `011_reporting_indexes_and_fts.sql` | Performance indexes (`PurchaseItems`, `ReturnItems`, `SaleBatchAllocations`, `Sales`, `Expenses`, `Returns`, `Products`), optional FTS5/prefix optimization check for 50k+ product search | Indexes / optimizations |

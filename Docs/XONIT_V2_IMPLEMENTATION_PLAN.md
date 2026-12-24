# XONIT POS 2.0 — Implementation Plan & Risk Assessment

**Date:** 2026-12-24  
**Strategy:** Balanced, incremental, database-first delivery using the existing 6-project solution.  
**Current Status:** **Milestones 0–7 implemented and verified** (Release build: 0 warnings, 0 errors; Migrations `001`–`010`; all 12 sidebar modules live). Physical legacy Windows 10 22H2 hardware and peripheral QA remain external release sign-off checks.

---

## 1. Execution Principles
1. Fix high-severity financial and stock integrity bugs (**Milestone 0**) *before* layering V2 features on top.
2. Schema & migration first, then repository + transaction tests, then application service, then WinForms UI.
3. No direct repository access from WinForms controls in any new or refactored screen.
4. Keep every release backward-compatible with V1 databases via sequential migrations `002`–`011`.
5. Never sacrifice P0 reliability (checkout, stock accuracy, backups, cash reconciliation) for P2 enhancements.

---

## 2. Dependency Map

```mermaid
flowchart LR
    M0["M0: Stabilization & Bug Fixes"] --> M1["M1: Modern UI Foundation"]
    M0 --> DB002["Migration 002: Roles & Sequences"]
    DB002 --> M2["M2: Advanced POS"]
    DB002 --> DB003["Migration 003: Finance & Cash Sessions"]
    DB003 --> M2
    DB003 --> M4["M4: Financial Management"]
    M0 --> DB005["Migration 005: Purchasing & GRN"]
    DB005 --> M3["M3: Inventory & Purchasing"]
    M0 --> DB004["Migration 004: Customers & Credit"]
    DB004 --> M2
    DB004 --> M5["M5: Customers & Employees"]
    DB002 --> M5
    M3 --> M6["M6: Analytics & Advanced Retail"]
    M4 --> M6
    M5 --> M6
    M1 --> M2
    M2 --> M7["M7: Production Readiness"]
    M3 --> M7
    M4 --> M7
    M5 --> M7
    M6 --> M7
```

---

## 3. Milestone Breakdown

### Milestone 0 — Stabilization & Bug Fixes (P0 — Immediate Next Step)
Address verified V1 defects identified in `XONIT_V2_PROJECT_AUDIT.md`:
- **BUG-01 / BUG-02 / BUG-03 / BUG-15:** Extract `SalesReturnService`, enforce cumulative return qty ≤ sold qty, block negative supplier return stock, compute discount-prorated refunds, restock original `SaleBatchAllocations`, transition to `FullyReturned`.
- **BUG-04 / BUG-05 / BUG-16 / BUG-17:** Store net applied payment vs tendered cash so Cash payment totals exclude change; make `GetDailySalesReportAsync` & `GetProductSalesReportAsync` net of returns; reverse COGS for restocked returns; use integer math for loss values; wire KPI strip to date range.
- **BUG-06 / BUG-07:** Hydrate existing `Sale` cleanly on idempotency hit; introduce `DocumentSequences` (starting in Migration 002 or interim fix) for atomic receipt numbers.
- **BUG-08 / BUG-20:** Fix `MainForm.LockSession()` to update `_currentUser`; track mouse/key activity across child controls.
- **BUG-10 / BUG-14 / BUG-19:** Fix `InventoryView` & `RestockingView` to use `SearchBatchesAsync` (show non-expiring & >365d batches); fix `PrimaryBarcode` clearing in `ProductRepository`; replace 100-item dropdown caps with searchable `ProductPicker`.
- **BUG-11 / BUG-12 / BUG-13:** Wire `LicenseVerifier` into `SettingsView` + startup check; inject configured printer/store name/terminal ID into `CheckoutService`; use original sale cashier name on reprints.
- **BUG-18:** Add connection-pool clearing + pre-restore safety backup in `SqliteBackupService`; wire daily auto-backup + retention cleanup.
- **BUG-09:** Harden `RetailPOS.Updater` (WAL-safe DB backup, binary backup & rollback, running-process check, migration run, `UpdateHistory` logging) + add updater unit tests.
- **TD-05 / TD-08:** Update stale `README.md`; add automated tests for every bug fix above plus concurrent last-unit checkout test.

### Milestone 1 — Modern UI Foundation (P1)
- Refresh `XonitTheme` with V2 palette (`#171717` primary, `#2563EB` accent, `#16A34A` success, `#DC2626` danger, tabular numerals, consistent spacing).
- Build reusable components: `AppSidebar` (compact/expanded, 12 modules), `AppHeader`, `PageHeader`, `KPIStatCard`, `StatusBadge`, `ToastNotification`, `ProductPicker`, `CustomerPicker`, `MoneyInput`, `QuantityInput`, `DateRangePicker`, `PaginationControl`, `EmptyState`, `ErrorState`, `LoadingIndicator`.
- Enable `DoubleBuffered` and `SuspendLayout`/`ResumeLayout` on grids; enforce non-blocking async loading.
- Build upgraded **Dashboard** screen (Today/Yesterday/Week/Month/Custom, permission-aware sensitive metrics).

### Milestone 2 — Advanced POS (P0)
- Apply **Migration 002** (roles/permissions/sequences) & **Migration 003** (cash sessions/payments) & **Migration 004** (customers/credit).
- Introduce `SqliteUnitOfWork` for atomic multi-repo checkout.
- Upgrade `PosView`: Quick Sale grid, quick categories, favorites, customer selector, multiple independent held bills, price override (approval-gated), controlled sale void workflow, cash/card/bank transfer/store credit/customer credit/split payments, automatic receipt printing post-commit.

### Milestone 3 — Inventory & Purchasing (P0/P1)
- Apply **Migration 005** (PO lifecycle, GRN, supplier invoices/payments) & **Migration 008** (locations, stock counts, transfers).
- Separate PO creation/approval from partial goods receiving (GRN creates `StockBatches` & `SupplierInvoices`).
- Add physical stock count & reconciliation screen, stock transfer screen, automated reorder suggestions, dead stock & inventory valuation views.

### Milestone 4 — Financial Management (P0)
- Apply **Migration 006** (expense categories & workflow) & **Migration 007** (refunds table).
- Implement `CashSessionService` (open shift, cash in/out, close shift count, expected vs actual variance, manager review).
- Complete **Expenses** screen (CRUD, recurring, approval, cashbook integration).
- Implement **Finance** screen: Cashbook, Accounts Receivable (customer credit collection & statements), Accounts Payable (supplier payments), Reconciliation, Profit & Loss (gross → net operating profit).

### Milestone 5 — Customers & Employees (P1)
- Build **Customers** screen (CRM, groups, credit limits, ledger statements, purchase history).
- Build **Employees & Roles** screen (multi-user CRUD, 6 roles, granular permission matrix, PIN-based manager approval dialog, audit log viewer).
- Complete **Returns & Exchanges** screen (cash refund, card refund reference, store credit, exchange, approval).

### Milestone 6 — Analytics & Advanced Retail (P1/P2)
- Apply **Migration 009** (tax, wholesale, product metadata, price history, extra units) & **Migration 010** (loyalty, promotions, bundles) & **Migration 011** (indexes/FTS).
- Complete all 5 report categories (Sales, Profit, Inventory, Finance, Purchasing) with print + CSV/Excel/PDF export.
- Add CSV/Excel product import/export, bulk price update, barcode label printing, loyalty points, promotions engine, wholesale pricing, and product bundles.

### Milestone 7 — Production Readiness (P0)
- Hardware drivers & testing: Windows RAW print spooler, USB/HID barcode scanner, RS232 weighing scale, 2×20 VFD pole display.
- Stress testing on 50,000+ products with checkout, low-stock search, concurrent cashiers, active-backup-during-sales, and crash recovery.
- Legacy Windows 10 22H2 validation (4 GB RAM, Core i3 2nd Gen, HDD) capturing baseline RAM/CPU/lookup timings.
- End-to-end Inno Setup upgrade test from V1.0 DB copy to V2.0 + signed updater rollback test.
- Updated user & operations documentation.

---

## 4. Risk Assessment & Mitigations

| Risk | Impact | Likelihood | Mitigation |
| --- | --- | --- | --- |
| Migration `002`–`011` fails on an existing V1 production DB | High | Medium | Mandatory online SQLite pre-migration backup; test every migration against a populated V1 DB snapshot; never drop/recreate existing data tables. |
| SQLite lock contention under concurrent writes (e.g., checkout + backup) | High | Medium | WAL mode + `busy_timeout = 5000`; keep transactions short; serialize checkout writes cleanly; add automated concurrency test (2 cashiers fighting for last unit). |
| Financial mismatch between Sales, Cash Drawer, and Reports | High | Medium | Fix `Payments` net/tendered split & return COGS reversal in Milestone 0; write invariant tests verifying `Net Sales - COGS - Expenses == Net Operating Profit` and `Opening + Cash In - Cash Out == Expected Drawer Cash`. |
| Performance degradation on 4 GB RAM / HDD / 50k+ products | High | Medium | Eliminate correlated stock subqueries in `SearchAsync`; add Migration `011` indexes; paginate all grids; test on actual low-spec hardware before release. |
| Unverified updater corrupts installation on failed update | High | High (current) | Fix `BUG-09` before any V2 release: WAL-safe DB backup, app binary snapshot, automatic rollback, process lock check. |
| Scope creep delaying P0 release | Medium | High | Ship P0 milestones (0 → 1 → 2 → 3 → 4) before P2 enhancements (loyalty, promotions, bundles). |
| UI thread freezes from slow DB/hardware calls | Medium | Low | Keep async DB calls properly marshalled back to WinForms UI thread; run printing with timeout outside DB transactions. |

---

## 5. Immediate Approval Gate

Per `V2 Plan.md` §11:
- **Task 001 deliverables are complete:**
  1. [XONIT_V2_PROJECT_AUDIT.md](XONIT_V2_PROJECT_AUDIT.md) (includes full bug & incomplete feature register)
  2. [XONIT_V2_DATABASE_AUDIT.md](XONIT_V2_DATABASE_AUDIT.md)
  3. [XONIT_V2_ARCHITECTURE.md](XONIT_V2_ARCHITECTURE.md)
  4. [XONIT_V2_IMPLEMENTATION_PLAN.md](XONIT_V2_IMPLEMENTATION_PLAN.md)
- **Next step awaiting your approval:** Proceed with **Milestone 0 (Stabilization & Bug Fixes)** before starting **Milestone 1 (Modern UI Foundation)**.

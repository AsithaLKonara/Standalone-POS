# XONIT POS 2.0 — Architecture Document

**Date:** 2026-12-24  
**Baseline:** Verified 6-project .NET 8 / WinForms / SQLite / Dapper solution (`XONIT.RetailPOS.sln`)

---

## 1. Current Architecture (As-Built)

```mermaid
flowchart TD
    subgraph Desktop["RetailPOS.Desktop (WinForms, net8.0-windows)"]
        Forms["Forms: SetupAdmin, Login, MainForm, PaymentDialog, ReceiptPreviewDialog"]
        Views["Views: PosView, ProductsView, InventoryView, RestockingView, ReportsView, SettingsView"]
        Theme["XonitTheme"]
        AppSvc["AppServices (Composition Root)"]
    end

    subgraph App["RetailPOS.Application (net8.0)"]
        Services["AuthService · ProductService · CartService · CheckoutService · InventoryService"]
    end

    subgraph Infra["RetailPOS.Infrastructure (net8.0)"]
        Repos["User · Settings · AuditLog · Category · Unit · Product · Inventory · StockMovement · Sales · Report"]
        Db["SqliteConnectionFactory (WAL) · DatabaseMigrationRunner · AppDataPaths"]
        Sys["Pbkdf2PasswordHasher · LicenseVerifier · SqliteBackupService · PosLoggerFactory"]
        Hw["EscPosReceiptFormatter · EscPosReceiptPrinter · ScaleProtocolParser · PoleDisplayFormatter"]
    end

    subgraph Core["RetailPOS.Core (net8.0)"]
        Domain["Entities · Enums · DTOs · Exceptions · Money · Quantity · Interfaces"]
    end

    subgraph Updater["RetailPOS.Updater (net8.0 CLI)"]
        Upd["Program · PackageVerifier"]
    end

    DB[("SQLite retailpos.db\nC:\\ProgramData\\XONIT\\RetailPOS\\")]

    Forms --> AppSvc
    Views --> AppSvc
    Views -. "TD-01: direct repo calls" .-> Repos
    AppSvc --> Services
    AppSvc --> Repos
    Services --> Domain
    Repos --> Db
    Db --> DB
    Sys --> DB
    Hw --> Domain
    Updater --> DB
```

### Observed Architectural Strengths
1. Clean 6-project dependency direction (`Core` has zero external NuGet dependencies; `Application` depends only on `Core`).
2. Lightweight composition root (`AppServices`) keeps startup fast and memory low for 4 GB RAM PCs.
3. Parameterized Dapper SQL everywhere — no raw string interpolation of user input.
4. Explicit integer-scaled arithmetic (`Money` ×100, `Quantity` ×1000) prevents floating-point rounding drift.
5. Runtime data properly isolated under `C:\ProgramData\XONIT\RetailPOS\`.

### Observed Architectural Weaknesses
1. **Direct repository access from UI** (`TD-01`): `ProductsView`, `InventoryView`, `RestockingView`, and `ReportsView` call infrastructure repositories directly (`_services.Inventory`, `_services.Sales`, `_services.Reports`, `_services.Products`), bypassing application-layer validation and authorization.
2. **Missing transaction coordinator abstraction**: Multi-repository workflows (e.g., credit sale updating `Sales` + `StockBatches` + `CustomerLedger` + `CashMovements`, or GRN updating `GoodsReceipts` + `StockBatches` + `SupplierInvoices`) cannot safely share a single SQLite transaction without a unit-of-work/connection-scoped transaction helper.
3. **No authorization / approval layer**: Business operations have no `IPermissionService` or manager PIN/approval gate.
4. **No `ReportingService`**: `ReportRepository` lives directly in `Infrastructure` and is not backed by an interface method for most queries (`IReportRepository` only exposes `GetDashboardKpisAsync`).
5. **Unwired desktop composition**: `AppServices` constructs `CheckoutService` without printer or store settings, does not initialize `LicenseVerifier`, and does not schedule daily backups.
6. **Hardware layer lacks real serial/driver adapters**: `IWeighingScale` and `ICustomerDisplay` only have null/memory implementations, and `EscPosReceiptPrinter` writes raw files instead of also supporting Windows raw spooler printing.

---

## 2. Target V2 Architecture (Incremental Evolution — No Rewrite)

We retain the exact same 6 projects, runtime (.NET 8), UI (WinForms), DB (SQLite), and data access (Dapper).

### 2.1 Application Services & Authorization Additions

```text
RetailPOS.Application/
├── Authorization/
│   ├── PermissionKeys.cs           # String constants (pos.sell, pos.price_override, finance.expenses, ...)
│   ├── CurrentSessionContext.cs    # Active User, Role, resolved PermissionSet, active CashSessionId
│   ├── PermissionService.cs        # Checks granular permissions (never hardcoded role names)
│   └── ApprovalService.cs          # Manager PIN/password approval workflow + audit log entry
├── Services/
│   ├── AuthService.cs              # [Extend] multi-user CRUD, PIN support, role assignment
│   ├── ProductService.cs           # [Extend] wholesale, tax, price history, CSV import/export, bundles
│   ├── CartService.cs              # [Extend] customer attachment, price override, promotion calc, tax calc
│   ├── CheckoutService.cs          # [Extend] credit/bank/store credit, cash session hook, auto-print, void
│   ├── InventoryService.cs         # [Extend] all-batch search, stock count/reconciliation, stock transfers
│   ├── CustomerService.cs          # [New] CRM, groups, statements
│   ├── CustomerCreditService.cs    # [New] credit limit checks, balance, payment collection
│   ├── LoyaltyService.cs           # [New] earn/redeem points ledger
│   ├── SupplierService.cs          # [New] supplier CRUD, catalog, balances
│   ├── PurchasingService.cs        # [New] PO draft/approve/cancel, reorder suggestions
│   ├── GoodsReceiptService.cs      # [New] partial receiving, GRN → StockBatches + SupplierInvoice
│   ├── SupplierPaymentService.cs   # [New] payables, payments, supplier return credits
│   ├── CashSessionService.cs       # [New] open/close shift, cash in/out, expected vs actual variance
│   ├── ExpenseService.cs           # [New] categories, recurring, approval, cashbook integration
│   ├── FinanceService.cs           # [New] cashbook, receivables/payables summary, P&L
│   ├── SalesReturnService.cs       # [New] replaces direct repo calls; qty validation, discount proration, refunds
│   ├── StockCountService.cs        # [New] physical count sessions & reconciliation adjustments
│   ├── PromotionService.cs         # [New] rule evaluation engine
│   ├── ReportingService.cs         # [New] canonical facade for all 5 report categories + CSV/HTML/print export
│   ├── LicenseService.cs           # [New] wraps LicenseVerifier + startup/activation enforcement
│   └── BackupSchedulerService.cs   # [New] automated daily backup, retention policy, pre-migration backup
```

### 2.2 New Infrastructure Repository Interfaces & Implementations

- `ICustomerRepository` / `CustomerRepository`
- `ISupplierRepository` / `SupplierRepository` *(extracted from `IInventoryRepository`)*
- `IPurchasingRepository` / `PurchasingRepository`
- `IGoodsReceiptRepository` / `GoodsReceiptRepository`
- `IFinanceRepository` / `FinanceRepository` *(accounts, cashbook, expenses, P&L)*
- `ICashSessionRepository` / `CashSessionRepository`
- `IRoleRepository` / `RoleRepository` & `IPermissionRepository` / `PermissionRepository`
- `IReturnsRepository` / `ReturnsRepository` *(extracted from `ISalesRepository`)*
- `IStockCountRepository` / `StockCountRepository`
- `IStockTransferRepository` / `StockTransferRepository`
- `IPromotionRepository` / `PromotionRepository`
- `IDocumentSequenceRepository` / `DocumentSequenceRepository`
- `IUnitOfWork` / `SqliteUnitOfWork` *(lightweight helper wrapping a single `SqliteConnection` + `SqliteTransaction` so multi-repo workflows commit atomically)*

### 2.3 Target Checkout Transaction Flow

```mermaid
flowchart TD
    A["Checkout Request (Cart, Payments, Customer?, CashSessionId?)"] --> B["Validate Cart, Permissions, Discounts, Credit Limit"]
    B --> C["Begin SQLite Transaction (SqliteUnitOfWork)"]
    C --> D["Check IdempotencyKey (return hydrated existing Sale if found)"]
    D --> E["Allocate ReceiptNumber via DocumentSequences"]
    E --> F["Insert Sales Header + SaleItems (price & tax snapshots)"]
    F --> G["Allocate FEFO Batches (exclude expired/blocked)"]
    G --> H["Insert SaleBatchAllocations + Decrement StockBatches + Insert StockMovements"]
    H --> I["Insert Payments (net applied amount + tendered amount) & Update CashMovements (cash only)"]
    I --> J["If Credit Sale: Insert CustomerLedger debit & update CustomerAccounts"]
    J --> K["If Loyalty Customer: Record LoyaltyTransactions"]
    K --> L["Commit SQLite Transaction"]
    L --> M["Post-Commit: Print Receipt (ESC/POS or spooler) — failure NEVER rolls back sale"]
    M --> N["Display Success / Reprint option on print warning"]
```

### 2.4 Hardware & Commercial Hardening
- **Receipt printing:** Add Windows RAW spooler adapter alongside `EscPosReceiptPrinter` (file/port), load paper width + printer target + store profile dynamically from `AppSettings`.
- **Serial scale & pole display:** Add lightweight `System.IO.Ports.SerialPort` adapters wrapping existing `ScaleProtocolParser` and `PoleDisplayFormatter` with manual fallback on disconnect.
- **Updater:** Switch DB backup to SQLite online backup API (`SqliteConnection.BackupDatabase`), add app-directory snapshot + rollback on failure, check running process mutex/lock, run `DatabaseMigrationRunner`, and log results into `UpdateHistory`.
- **UI Design System (`RetailPOS.Desktop`):** Evolve `XonitTheme` into reusable controls (`AppSidebar` with compact/expanded mode, `AppHeader`, `PageHeader`, `KPIStatCard`, `StatusBadge`, `ToastNotification`, `ProductPicker`, `CustomerPicker`, `DateRangePicker`, `PaginationControl`, `MoneyInput`, `QuantityInput`, `EmptyState`, `ErrorState`, `LoadingIndicator`) with double-buffered grids and zero blocking DB work on the UI thread.

### 2.5 Performance Constraints (Low-Spec Windows Target)
- Keep `DataGridView` double-buffered + `SuspendLayout`/`ResumeLayout` + pagination (50 rows/page).
- Replace correlated per-row stock subqueries on search paths with indexed joins or batch aggregation for the current page IDs only.
- Cache small, mostly-static lookup tables (`Units`, `Categories`, `TaxRates`, `Permissions`, `AppSettings`) in memory with invalidation on write.
- Keep SQLite write transactions short; never perform file I/O, printing, or UI prompts inside an open DB transaction.
- Maintain `net8.0` / `net8.0-windows` with ReadyToRun publishing and no heavy runtime frameworks.

# XONIT Retail POS — Technical Architecture

## 1. Architectural Principles

1. **Single computer first, LAN-API ready:** All business logic sits in `RetailPOS.Application` and depends only on interfaces in `RetailPOS.Core`. Data access is isolated behind repository interfaces in `RetailPOS.Infrastructure`.
2. **No UI dependencies in Core/Application:** `RetailPOS.Core` and `RetailPOS.Application` must never reference WinForms or SQLite.
3. **Never share SQLite over a network drive:** Future multi-terminal support will place an ASP.NET Core Web API in front of a central DB server without rewriting business logic or UI contracts.
4. **Offline-first & atomic:** Every checkout and stock operation runs in an explicit SQLite transaction. Printing errors never roll back committed sales.
5. **Independent updater:** `RetailPOS.Updater` runs as a separate process, verifies SHA-256 + digital signature, backs up the DB, applies updates/migrations, and rolls back on failure.

## 2. Technology Stack

| Layer | Technology |
| --- | --- |
| Language | C# |
| UI Framework | WinForms (Light theme, native controls, virtualized grids) |
| Database | SQLite (WAL mode, foreign keys ON, busy timeout) |
| Data Access | Dapper + `Microsoft.Data.Sqlite` |
| Logging | Serilog (local rolling files) |
| Security | PBKDF2 password hashing via .NET cryptographic APIs |
| Serialization | `System.Text.Json` |
| Testing | xUnit |
| Installer | Inno Setup |

## 3. Solution Layout

- `src/RetailPOS.Core` — Entities, DTOs, Enums, Exceptions, Interfaces (`IProductRepository`, `ISalesRepository`, `IInventoryRepository`, `IStockMovementRepository`, `IReportRepository`, `IUserRepository`, `IBarcodeScanner`, `IReceiptPrinter`, `IWeighingScale`, `ICustomerDisplay`, etc.)
- `src/RetailPOS.Application` — Use cases, business services, validators, mappings
- `src/RetailPOS.Infrastructure` — Database connection factory, migration runner, Dapper repositories, hardware adapters, PBKDF2 security, licensing, backup/restore, update client
- `src/RetailPOS.Desktop` — WinForms desktop shell, light theme, navigation, POS & management forms
- `src/RetailPOS.Updater` — Standalone signed release downloader, verifier, installer, and recovery tool
- `src/RetailPOS.Tests` — Unit, integration, and performance tests
- `database/migrations` — Version-controlled SQL migration scripts

## 4. Database Rules

1. Primary keys and foreign keys on all relational tables; enforce `PRAGMA foreign_keys = ON;`.
2. Enable `PRAGMA journal_mode = WAL;` and configure busy timeout.
3. Unique indexes on SKUs and barcodes.
4. Never delete completed sales; use soft deletion (`IsActive`) for products with history.
5. Snapshot `ProductName`, `Sku`, `UnitPriceMinor`, and batch `UnitCostMinor` in `SaleItems` / `SaleBatchAllocations`.
6. **Financial Precision:** Use `decimal` in C# and store monetary values as **64-bit integer minor units** (`long`) in SQLite (e.g. `Rs. 250.00` → `25000`). Store quantities as scaled integer milli-units (`long`, scale `1000`, e.g. `1.250 kg` → `1250`) to eliminate floating-point rounding errors.
7. Store all timestamps in UTC (ISO-8601); compute business reporting dates in local time.
8. Include multi-terminal readiness columns on transactions: `StoreId`, `TerminalId`, `TransactionId`, `ReceiptNumber`, `IdempotencyKey`, `CreatedAtUtc`.
9. Use indexed queries and pagination — never load all products into memory.

### Core Table Groups

- **Product management:** `Products`, `Categories`, `Barcodes`, `Units`
- **Inventory:** `StockBatches`, `StockMovements`, `Suppliers`, `Purchases`, `PurchaseItems`
- **Sales:** `Sales`, `SaleItems`, `SaleBatchAllocations`, `Payments`, `Returns`, `ReturnItems`, `HeldCarts`
- **System:** `Users`, `AppSettings`, `Expenses`, `DatabaseMigrations`, `UpdateHistory`, `AuditLogs`, `BackupHistory`

### Required Indexes

- `idx_products_name` on `Products(ProductName)`
- `idx_barcodes_code` on `Barcodes(Barcode)` (unique)
- `idx_products_sku` on `Products(Sku)` (unique)
- `idx_batches_product` on `StockBatches(ProductId)`
- `idx_batches_expiry` on `StockBatches(ExpiryDate)`
- `idx_sales_date` on `Sales(SaleDate)`
- `idx_movements_product` on `StockMovements(ProductId)`

## 5. UI Design System (Light Only)

| Token | Hex |
| --- | --- |
| Primary | `#155EEF` |
| Dark Navy | `#102A56` |
| Background | `#F7F9FC` |
| Surface | `#FFFFFF` |
| Main Text | `#172033` |
| Secondary Text | `#667085` |
| Success | `#12B76A` |
| Warning | `#F79009` |
| Danger | `#D92D20` |
| Border | `#E4E7EC` |

## 6. Security & Backup Rules

- Never store plaintext or recoverable passwords; use PBKDF2 with random salt and high iteration count.
- Throttle failed login attempts.
- Store runtime DB, backups, logs, config, and updates under `C:\ProgramData\XONIT\RetailPOS\`.
- Always back up SQLite using the SQLite Online Backup API (WAL-safe), never by raw file copy while running.
- Reject updates with invalid SHA-256 or digital signature; always back up DB before running update migrations.

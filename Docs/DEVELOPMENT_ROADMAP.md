# XONIT Retail POS — Development Roadmap

Execution discipline: **one task at a time** — design completely (requirement, rationale, current state, best approach) → implement → test → commit before starting the next task.

## Milestone 1 — Foundation (P0)

- [x] **1.1** Initialize repository, core docs, `.gitignore`, and .NET solution structure (`Core`, `Application`, `Infrastructure`, `Desktop`, `Updater`, `Tests`)
- [ ] **1.2** Core domain entities, enums, exceptions, money/quantity value helpers, and repository/hardware interfaces
- [ ] **1.3** SQLite connection factory (WAL, foreign keys, busy timeout), app data paths, and version-controlled migration runner with initial schema (`001_initial_schema.sql`)
- [ ] **1.4** Security service (PBKDF2 password hashing, recovery codes, failed login throttling) and `UserRepository` / `AuthService`
- [ ] **1.5** Logging setup (Serilog), `AppSettings` repository, and `AuditLog` repository
- [ ] **1.6** WinForms shell (`RetailPOS.Desktop`): XONIT light theme, login form, first-run admin setup, main navigation shell

## Milestone 2 — Product Management (P0)

- [ ] **2.1** Categories & Units repositories and services
- [ ] **2.2** Product CRUD + multiple barcodes + SKU/barcode uniqueness validation + soft delete
- [ ] **2.3** Indexed product search & pagination (verified for large catalogs)
- [ ] **2.4** Products WinForms screen

## Milestone 3 — POS & Checkout (P0 — Core Release Blocker)

- [ ] **3.1** Barcode scanner input handler & cart state service (add/remove/qty/discounts/recovery)
- [ ] **3.2** Atomic checkout service & `SalesRepository` (cash, card, split, change, idempotency key, snapshots)
- [ ] **3.3** Held carts (hold/resume) and unfinished cart recovery
- [ ] **3.4** Receipt model, ESC/POS formatter (58mm/80mm), and receipt reprint lookup
- [ ] **3.5** POS WinForms screen with F1–F12 / Esc keyboard workflow

## Milestone 4 — Inventory & Batches (P0)

- [ ] **4.1** Suppliers, Purchases, `StockBatches`, and `StockMovements` repositories
- [ ] **4.2** FEFO batch allocation engine (with oldest-received fallback and expired/blocked exclusion)
- [ ] **4.3** Expiry status calculator & alerts (Expired / Critical / Warning / Upcoming / Normal) + loss recording
- [ ] **4.4** Customer returns & supplier returns workflows
- [ ] **4.5** Inventory & Restocking WinForms screens

## Milestone 5 — Reports & Analytics (P0)

- [ ] **5.1** Canonical `ReportRepository` & `ReportService` (dashboard KPIs, gross profit from actual batch COGS)
- [ ] **5.2** All 9 reports (Sales, Product Sales, Profit, Payment, Inventory, Expiry, Stock Movement, Returns, Loss)
- [ ] **5.3** Reports & Dashboard WinForms screens

## Milestone 6 — Hardware Integration

- [ ] **6.1** Thermal printer adapter (ESC/POS + Windows driver, test print, 58mm/80mm)
- [ ] **6.2** Weighing scale adapter (RS232/serial protocol + manual fallback)
- [ ] **6.3** Pole/customer display adapter (serial/VFD)
- [ ] **6.4** Settings WinForms screen (printer, scale, display, backup)

## Milestone 7 — Commercial Features

- [ ] **7.1** Lifetime license verification & offline activation (signed license)
- [ ] **7.2** SQLite WAL-safe online backup & restore (daily auto, manual, USB, retention, integrity check)
- [ ] **7.3** `RetailPOS.Updater` (download, SHA-256 + signature verification, DB backup, migrate, rollback)
- [ ] **7.4** Inno Setup installer & uninstaller scripts

## Milestone 8 — Testing & Release

- [ ] **8.1** Large-scale DB benchmark tests (50,000+ products, barcode lookup < 200ms, checkout < 500ms)
- [ ] **8.2** Power-interruption / atomic transaction integrity & update recovery tests
- [ ] **8.3** Legacy Windows 10 22H2 (4 GB RAM, i3 2nd Gen, HDD) validation & pilot release

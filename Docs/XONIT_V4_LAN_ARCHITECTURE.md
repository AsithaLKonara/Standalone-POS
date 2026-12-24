# XONIT 4.0 — LAN Multi-Terminal Architecture Contract

This document defines the deployment boundary between **Standalone** mode (shipped today with local SQLite) and future **LAN Multi-Terminal** mode per `V3 plan.md` §3.4.

## Key Rule
- **Never** point multiple POS terminals at one SQLite file over a Windows SMB/network share.
- Standalone and LAN share the exact same `RetailPOS.Core` entities, value objects (`Money`, `Quantity`), and `RetailPOS.Application` rules (`BarcodeEngine`, `PromotionEngine`, `InventoryService.CalculateFefoAllocation`, `SalesReturnService`).

## Ready-Today Foundations in v4.0.0
1. **Terminal Identity (`Terminals` table, Migration `011`)** — `TerminalCode`, `TerminalName`, `DeploymentMode` (`Standalone` | `LAN`), `LastSeenAtUtc`.
2. **Idempotent Checkout (`Sales.IdempotencyKey` UNIQUE)** — Duplicate retries over unstable LAN links return the existing committed `Sale` without double-deducting stock.
3. **Atomic Transactions (`BEGIN IMMEDIATE`)** — Sale header, FEFO batch allocations, payments, cash movements, and credit ledger entries commit or roll back together.
4. **Role & Permission Enforcement (`Roles`, `Permissions`, `RolePermissions`)** — Granular keys ready for token-authenticated API endpoints.

## Planned LAN Server Host (ASP.NET Core REST API)
- Owns the authoritative database (evaluate PostgreSQL or SQL Server Express for >2 concurrent high-throughput counters).
- Minimal API surface mirroring application services:
  - `POST /api/auth/login`
  - `GET  /api/products/lookup?barcode=...`
  - `POST /api/sales/checkout` *(requires `IdempotencyKey` + `TerminalCode`)*
  - `POST /api/sales/{id}/void`
  - `POST /api/returns`
  - `POST /api/sessions/open` / `POST /api/sessions/{id}/close`
  - `GET  /api/health`
- Scheduled server-side online backups; standalone mode remains fully operational offline with zero internet dependency.

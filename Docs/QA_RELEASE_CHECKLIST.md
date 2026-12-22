# XONIT Retail POS — Legacy Hardware QA & Release Checklist (Task 8.3)

Run this checklist on physical Windows hardware before shipping v1.0.0 to a pilot supermarket.

## Target Minimum Hardware

- [ ] CPU: Intel Core i3 2nd Generation
- [ ] RAM: 4 GB
- [ ] Storage: Mechanical HDD
- [ ] OS: Windows 10 22H2 x64 (compatibility target) and Windows 10 Enterprise/LTSC or Windows 11
- [ ] Peripherals: USB HID barcode scanner, 80mm thermal printer (and optional 58mm, RS232 scale, VFD pole display)

## Automated Checks (Already Verified in CI / xUnit)

- [x] Core domain math (minor-unit money, milli-unit quantity, FEFO, expiry statuses)
- [x] SQLite WAL mode, `PRAGMA foreign_keys = ON`, idempotent migrations
- [x] PBKDF2 auth, recovery code, 5-attempt lockout throttling
- [x] Multi-barcode product CRUD, unique SKU/barcode, soft delete
- [x] Atomic checkout with FEFO batch COGS, split payment, idempotency key, print-failure isolation
- [x] Customer return (acceptable restocked, damaged NOT restocked)
- [x] Canonical `Gross Profit = Net Sales - Actual COGS` & loss reporting
- [x] Offline RSA lifetime license verifier & WAL-safe online backup/restore
- [x] 50,000-product catalog benchmark (barcode lookup < 200 ms, atomic rollback on insufficient stock)

## Physical Windows QA Sign-Off

- [ ] Installer (`installer/XONIT.RetailPOS.iss`) installs cleanly under `Program Files` and creates data under `C:\ProgramData\XONIT\RetailPOS\`
- [ ] Application startup time < 5 seconds on HDD / 4 GB RAM
- [ ] Idle RAM < 150 MB; typical working RAM < 250 MB
- [ ] USB HID barcode scanner adds items directly without manual search
- [ ] 58mm & 80mm thermal receipts print cleanly (including reprint marker)
- [ ] Power-loss test during checkout leaves DB intact (`PRAGMA integrity_check = ok`)
- [ ] USB backup & restore recovers a clean database
- [ ] Update package with invalid SHA-256 or signature is rejected
- [ ] Offline activation works with internet disconnected
- [ ] Pilot supermarket completes a full day of real transactions offline

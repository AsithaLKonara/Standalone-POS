# XONIT Retail POS — Project Specification (v1.0)

## 1. Product Definition

| Attribute | Decision |
| --- | --- |
| Product Name | XONIT Retail POS |
| Product Type | Standalone desktop POS |
| Target Platform | Windows 10 (22H2 compatibility target; Enterprise/LTSC officially supported) & Windows 11 |
| Deployment | Self-contained x64, single terminal initially |
| Future Deployment | Multiple LAN terminals via ASP.NET Core Web API |
| Licensing | Lifetime license (offline-first verification) |
| Connectivity | Offline-first (internet never required for checkout) |
| UI Theme | Light only |
| Minimum Hardware | 4 GB RAM, Intel Core i3 2nd Gen, HDD supported |
| Product Images | Not supported in v1 |

**Primary Objective:** Fast checkout, accurate inventory, simple reporting, and dependable hardware integration with minimum resource consumption.

## 2. In-Scope Modules (v1.0)

1. **POS (P0):** Product search (name, SKU, barcode), automatic HID barcode scanning, cart management (add/remove/update, whole & decimal quantities), item-level and bill-level discounts, cash/card/split payments, automatic change calculation, atomic checkout transaction, thermal receipt printing (58mm/80mm), reprint from transaction search, hold/resume carts, unfinished cart recovery.
2. **Products (P0):** Product CRUD, unique SKU, primary + multiple barcodes per product, categories, units, cost/selling price, reorder level, active/soft-delete status. Fully offline lookup.
3. **Inventory & Batches (P0):** Stock batches (batch number, product, optional supplier, purchase reference, received/remaining qty, unit cost, optional mfg/expiry dates, received date, status). Operations: purchase receipt, sale, customer return (after inspection), supplier return, damaged goods, expired goods, manual adjustment. Every operation creates a `StockMovements` record. FEFO (First Expired, First Out) allocation; fallback to oldest received batch when no expiry date exists.
4. **Expiry Management:** Automatic status calculation:
   - `Expired`: expiry date < today
   - `Critical`: within 7 days
   - `Warning`: within 30 days
   - `Upcoming`: within 60 days
   - `Normal`: > 60 days
   Prevent selling blocked or expired batches. Record expired goods as inventory losses.
5. **Returns:**
   - **Customer returns:** search original receipt, partial returns, reason, refund calculation, item inspection, restock only acceptable goods, linked to original sale.
   - **Supplier returns:** select supplier & batch, quantity, reason, reduce batch qty, preserve history.
6. **Reports & Analytics (P0):** Dashboard KPIs (today's revenue, transaction count, gross profit, discounts, returns, low-stock count, expiry alerts) and 9 filterable reports (Sales, Product Sales, Profit, Payment, Inventory, Expiry, Stock Movement, Returns, Loss).
   - Canonical formula: `Gross Profit = Net Sales - Actual COGS` (actual batch costs consumed). Damaged/expired inventory reported separately as inventory loss.
7. **Settings & Hardware:** Thermal printer (58mm/80mm, ESC/POS or Windows driver), USB HID barcode scanner, serial/RS232 weighing scale (with manual fallback), serial/VFD pole display, automatic daily & manual SQLite backup/restore, configurable backup path (including USB).
8. **Account & Licensing:** Single administrator account (PBKDF2 hashed password, change password, session, inactivity auto-lock, recovery code, failed login throttling). Lifetime license with offline & optional online activation, signed license file, no expiry blocking.

## 3. Explicitly Excluded from v1.0

- Product images and image galleries
- Multi-branch management
- Cloud-dependent checkout
- Customer loyalty programs
- Advanced CRM
- Employee attendance and payroll
- Accounting ledger and complex financial statements
- Online ordering and e-commerce
- Subscription-dependent functionality
- AI features
- Heavy dashboard animations

## 4. POS Keyboard Shortcuts (Defaults)

| Shortcut | Action |
| --- | --- |
| `F1` | Product search |
| `F2` | Quantity |
| `F3` | Discount |
| `F4` | Hold cart |
| `F5` | Resume cart |
| `F6` | Payment |
| `F8` | Reprint receipt |
| `F12` | Complete checkout |
| `Esc` | Cancel current dialog |

## 5. Checkout Processing Sequence

1. Validate cart.
2. Validate stock availability (excluding blocked/expired batches).
3. Calculate item discounts.
4. Calculate bill discount.
5. Calculate total.
6. Receive payment (cash/card/split).
7. Allocate sold quantities to stock batches (FEFO).
8. Record sale and sale items (with name, SKU, price, and cost snapshots).
9. Record payment(s).
10. Record stock movements and batch allocations.
11. Commit database transaction atomically.
12. Print receipt (printing failure **must never** reverse a completed sale; offer reprint).

## 6. Performance Acceptance Targets

- Startup: < 5 seconds
- Local barcode lookup: < 200 ms
- POS cart update: < 100 ms
- Checkout DB processing: < 500 ms (excluding printing)
- Idle RAM: < 150 MB; Typical working RAM: < 250 MB
- Test scale: 50,000+ products and large transaction history on target legacy hardware

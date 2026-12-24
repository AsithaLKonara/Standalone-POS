# XONIT 3.0
## Premium Supermarket Management & Point of Sale System

**Product positioning:** Professional retail operations software for supermarkets, grocery stores and growing retail businesses.

**Product promise:** Fast billing. Accurate stock. Controlled pricing. Accountable operations.

**Tagline:** *More Control. Faster Checkout. Smarter Retail.*

---

# 1. Product vision and scope

XONIT 3.0 will be a premium Windows-based retail POS and management platform designed around four priorities:

1. **Fast checkout:** reliable barcode billing, keyboard-first workflows and minimal cashier interaction.
2. **Accurate inventory:** controlled stock movements, purchasing, returns, stock counts and traceability.
3. **Advanced commercial control:** promotions, price rules, discounts and margin protection.
4. **Operational accountability:** cashier sessions, permissions, audit trails, exception monitoring and loss prevention.

### Deployment model

| Mode | Description |
|---|---|
| Standalone | One Windows computer, local SQLite database, no internet required |
| LAN mode | One local store server/database with multiple POS terminals |
| Optional cloud services | Licensing, updates and future integrations; never required for core billing |

**Important:** Standalone and LAN must use the same business rules and application services. Do not build two separate POS applications.

### Target customers

- Medium and large grocery shops
- Professional supermarkets
- Mini supermarket chains operating independently
- Retail businesses requiring multiple checkout counters
- Stores that need reliable offline billing and better stock control

---

# 2. Premium feature architecture

## Module A — Advanced POS & Checkout

### A1. Professional checkout workspace

- High-speed barcode scanning.
- Product search by name, barcode, SKU and category.
- Keyboard shortcuts for common operations.
- Quick quantity and price entry with permission checks.
- Multiple payment methods in one transaction.
- Cash, card, bank transfer and other configurable payment types.
- Split payments.
- Discounts by amount or percentage.
- Customer selection and customer-specific pricing.
- Park, retrieve and cancel held bills.
- Reprint receipts with permission and audit logging.
- Return and exchange workflows.
- Cashier shift/session integration.
- Configurable receipt templates.

### A2. Barcode engine

Support:

- Standard EAN-8 and EAN-13.
- UPC-A and UPC-E where required.
- Internal/custom product barcodes.
- Weighted product barcodes.
- Price-embedded barcodes.
- PLU-based products.
- Configurable barcode prefixes and parsing rules.

Create a dedicated **Barcode Processing Engine**.

It should:

1. Receive the scanner input.
2. Identify the barcode format.
3. Apply the relevant parsing rule.
4. Extract product identifier, quantity or price.
5. Validate the result.
6. Return a normalized product scan result to the POS.

Do not hardcode supermarket-specific barcode formats into the checkout screen.

### A3. Hardware-assisted checkout

- USB/HID barcode scanners.
- Serial barcode scanners where necessary.
- Digital weighing scales.
- Thermal receipt printers.
- Cash drawers.
- Customer-facing displays.
- Barcode label printers.

Each device must have a configuration and diagnostic screen.

---

## Module B — Advanced Promotions & Pricing Engine

This is one of the main premium differentiators.

### B1. Promotion types

| Promotion | Example |
|---|---|
| Percentage discount | 10% off |
| Fixed discount | Rs. 100 off |
| Buy X Get Y | Buy 2, get 1 |
| Quantity discount | 5% off when buying 5 |
| Mix & Match | Any 3 selected products for Rs. 500 |
| Bundle | Bread + butter package |
| Category promotion | Discount on beverages |
| Time-based promotion | Evening special |
| Customer-group promotion | Member-only price |
| Coupon promotion | Scan or enter coupon |
| Product-specific offer | Promotional price on one SKU |

### B2. Promotion management

Each promotion should support:

- Name and description.
- Start and end dates.
- Start and end times.
- Active/inactive status.
- Applicable products.
- Applicable categories.
- Minimum purchase quantity/value.
- Customer eligibility.
- Usage limits.
- Per-customer limits.
- Coupon codes.
- Priority and stacking rules.
- Branch/store scope, reserved for future expansion.
- Maximum discount limits.
- Created-by and approved-by records.

### B3. Promotion calculation engine

Build a separate service:

`PromotionEngine`

Expected responsibilities:

- Identify eligible promotions.
- Calculate discounts.
- Resolve promotion priority.
- Apply stacking rules.
- Prevent duplicate application.
- Calculate final payable amount.
- Return a detailed discount breakdown.
- Record the promotions applied to each sale line.

The cashier must see exactly why a discount was applied.

### B4. Promotion safety rules

- Never allow a promotion to produce an invalid negative selling price.
- Prevent accidental duplicate discounts.
- Define whether promotions apply before or after manual discounts.
- Require approval for exceptional overrides.
- Preserve the applied promotion details in completed sales.
- Do not recalculate historical transactions using current promotion rules.

### B5. Promotion reporting

- Promotion usage.
- Discount value given.
- Sales generated during promotions.
- Units sold.
- Product-level promotional performance.
- Gross profit after discount.
- Promotion costs.
- Coupon usage and expiry.

**Premium feature:** Promotion Simulator. Allow an authorized manager to test a proposed promotion against sample quantities and product costs before activating it.

---

## Module C — Inventory, Purchasing & Stock Control

The existing inventory foundations should be extended rather than replaced without a technical reason.

### C1. Product management

- Product name, SKU and barcode.
- Multiple barcodes per product.
- Category and brand.
- Cost price and selling price.
- Wholesale and retail pricing.
- Minimum selling price.
- Tax configuration where applicable.
- Unit of measurement.
- Multiple units and conversion ratios.
- Supplier association.
- Reorder level.
- Active/inactive status.
- Product image.
- Batch and expiry tracking where required.

### C2. Stock management

- Goods receiving.
- Purchase orders.
- Supplier invoices.
- Stock adjustments.
- Damaged stock.
- Expired stock.
- Internal consumption.
- Stock counts.
- Stock variance reports.
- Stock movement history.
- Negative-stock prevention settings.
- Batch-level stock tracking.
- Expiry notifications.
- Inventory valuation.

### C3. Supplier management

- Supplier profiles.
- Supplier contact information.
- Supplier product catalogue.
- Purchase history.
- Previous purchase prices.
- Supplier balances.
- Payment records.
- Outstanding purchase orders.

### C4. Stock integrity

Every stock-changing operation must create a traceable stock movement.

Never update stock quantities silently.

The system must be able to explain:

- What changed?
- Which product changed?
- How much changed?
- Why did it change?
- Which user performed it?
- Which transaction caused it?

---

## Module D — Hardware Integration Framework

Build a reusable hardware abstraction layer instead of connecting individual devices directly to form code.

### D1. Device support

| Device | Priority |
|---|---|
| USB/HID barcode scanner | P0 |
| ESC/POS thermal printer | P0 |
| Cash drawer | P0 |
| USB/serial weighing scale | P1 |
| Barcode label printer | P1 |
| Customer display | P1 |
| Additional printer models | P2 |

P0 means required for the initial premium release. P1 and P2 can follow after the core devices are stable.

### D2. Hardware architecture

Create interfaces such as:

- `IBarcodeScanner`
- `IReceiptPrinter`
- `ICashDrawer`
- `IWeighingScale`
- `ILabelPrinter`
- `ICustomerDisplay`

Provide separate implementations for supported device protocols.

### D3. Hardware configuration

Each device should have:

- Device type.
- Connection type.
- Port or device identifier.
- Driver/protocol configuration.
- Default device setting.
- Connection status.
- Test operation.
- Error details.
- Last successful communication.

### D4. Hardware reliability

- Printer disconnection must not silently lose a completed sale.
- A completed sale must be stored before receipt printing is attempted.
- Failed receipt printing should allow a controlled reprint.
- Cash drawer opening must be logged.
- Scale readings must be validated.
- Device timeouts must not freeze the POS interface.
- Hardware failures must produce actionable error messages.

---

## Module E — Loss Prevention & Security

This module should help owners identify unusual activity and investigate exceptions. It must not automatically accuse employees of wrongdoing.

### E1. Permission-based controls

Configure permissions for:

- Manual price changes.
- Discounts above a threshold.
- Voiding sale lines.
- Cancelling completed/held bills.
- Returns and refunds.
- Stock adjustments.
- Opening cash drawers.
- Changing product costs.
- Editing completed purchase records.
- Reprinting receipts.
- Changing system settings.

Support manager approval for sensitive operations.

### E2. Exception monitoring

Monitor and report:

- Excessive discounts.
- Frequent voids.
- Repeated refunds.
- Unusual price overrides.
- Repeated cancelled transactions.
- Large stock adjustments.
- Cash session discrepancies.
- Unusual wastage.
- Negative-stock attempts.
- Repeated receipt reprints.
- Operations outside configured business hours.

### E3. Exception review workflow

Every exception should include:

- Event type.
- User.
- Date and time.
- Terminal.
- Related sale or stock movement.
- Amount or quantity involved.
- Reason entered by the user.
- Review status.
- Reviewer.
- Review notes.

Review statuses:

`New → Under Review → Resolved / Escalated / Dismissed`

### E4. Audit logging

Audit logs should be append-only from the application perspective.

Capture:

- User login/logout.
- Product changes.
- Price changes.
- Permission changes.
- Sales voids.
- Returns.
- Discounts.
- Stock adjustments.
- Cash session changes.
- System configuration changes.

Do not store passwords, card secrets or unnecessary personal information in audit records.

---

## Module F — Cash Management & Reconciliation

- Cashier opening balance.
- Cashier closing balance.
- Cash sales.
- Card sales.
- Other payment totals.
- Cash in/out.
- Petty cash.
- Expected cash.
- Actual cash.
- Cash variance.
- Shift summary.
- Manager approval.
- Cash session history.

A cashier must not be able to silently modify a closed cash session.

---

## Module G — Reports & Management Dashboard

This is a professional operational dashboard, not an AI or predictive analytics module.

### Dashboard KPIs

- Today's sales.
- Gross profit.
- Number of transactions.
- Average bill value.
- Cash/card payment breakdown.
- Low-stock products.
- Expiring stock.
- Outstanding supplier balances.
- Cash session discrepancies.
- Discounts and refunds.

### Reports

- Daily sales.
- Monthly sales.
- Product sales.
- Category sales.
- Gross profit.
- Payment methods.
- Cashier performance.
- Returns and refunds.
- Discounts.
- Purchase history.
- Supplier balances.
- Stock valuation.
- Stock movement.
- Stock adjustment.
- Expiry and wastage.
- Audit and exception reports.

All reports should support date filtering, search, print and export to PDF/Excel where appropriate.

---

# 3. Technical architecture

## 3.1 Proposed solution structure

Preserve the existing six-project architecture where practical.

| Project | Responsibility |
|---|---|
| RetailPOS.Core | Entities, domain rules, value objects |
| RetailPOS.Application | Use cases, interfaces, validation, services |
| RetailPOS.Infrastructure | SQLite, Dapper, hardware, external integrations |
| RetailPOS.Desktop | WinForms UI |
| RetailPOS.Updater | Application update process |
| RetailPOS.Tests | Unit, integration and regression tests |

Recommended additional logical modules:

- Pricing and Promotions.
- Barcode Processing.
- Hardware Integration.
- Loss Prevention.
- Cash Management.
- Reporting.
- LAN Communication.

These can initially be implemented as folders/namespaces within the existing projects. Do not split into more deployable projects unless there is a genuine architectural need.

## 3.2 Technology baseline

| Area | Proposed technology |
|---|---|
| Runtime | .NET 8 baseline, subject to support/lifecycle review |
| Desktop UI | WinForms |
| Database | SQLite for standalone |
| Data access | Dapper |
| Logging | Serilog |
| Testing | xUnit |
| Installer | Inno Setup |
| LAN API | ASP.NET Core |
| Communication | REST initially; SignalR for live updates if needed |
| Serialization | System.Text.Json |
| Reporting | PDF and Excel export libraries selected after licensing review |

Use exact dependency versions in the project and maintain a dependency update policy.

## 3.3 Architectural requirements

- Keep business logic outside WinForms forms.
- Use dependency injection.
- Use interfaces for persistence and hardware.
- Use database transactions for sales and stock operations.
- Use asynchronous operations for I/O.
- Apply structured logging.
- Use explicit validation.
- Centralize error handling.
- Use database migrations.
- Use decimal-safe monetary calculations.
- Store timestamps consistently, preferably UTC internally, with local display.
- Store currency explicitly; configure Sri Lankan Rupees as the default deployment currency.
- Never use floating-point arithmetic for money.

## 3.4 LAN deployment architecture

**Recommended model:** One local store server and multiple desktop POS clients.

- The server owns the authoritative store database.
- POS terminals connect over the local network.
- Sales are committed by the server.
- Each terminal has a unique identity.
- Users are authenticated and authorized.
- Communication is secured.
- Server backups are scheduled.
- A temporary network failure must not create duplicate sales.

Do not attempt simultaneous multi-process writes to one SQLite database file over a network share.

For LAN mode, use a server-hosted database service. SQLite can remain the standalone database; a server database such as PostgreSQL or SQL Server Express should be evaluated for multi-terminal operation. The final choice must be validated against expected terminal count, workload and deployment support.

**Offline policy:** Standalone mode remains fully functional without the internet. LAN mode requires the local server for shared transactions. Do not promise automatic offline multi-terminal synchronization in 3.0 unless a conflict-safe design is implemented and tested.

---

# 4. Proposed database extensions

These are logical schema proposals. Exact table names, foreign keys and migration numbers must be reconciled against the actual current database before implementation.

## 4.1 Promotion tables

### `Promotions`

- Id
- Name
- Description
- PromotionType
- StartDate
- EndDate
- StartTime
- EndTime
- Priority
- IsActive
- Stackable
- MaximumDiscount
- CreatedBy
- CreatedAt
- UpdatedAt

### `PromotionConditions`

- Id
- PromotionId
- ConditionType
- ProductId
- CategoryId
- MinimumQuantity
- MinimumAmount
- CustomerGroupId
- ConditionValue

### `PromotionRewards`

- Id
- PromotionId
- RewardType
- RewardProductId
- DiscountValue
- RewardQuantity
- MaximumRewardQuantity

### `PromotionCoupons`

- Id
- PromotionId
- CouponCode
- UsageLimit
- PerCustomerLimit
- UsedCount
- ExpiryDate
- IsActive

### `SalePromotionApplications`

- Id
- SaleId
- SaleItemId
- PromotionId
- CouponId
- DiscountAmount
- AppliedAt

Historical transactions must retain the exact applied discount values and promotion references.

## 4.2 Barcode tables

### `ProductBarcodes`

- Id
- ProductId
- Barcode
- BarcodeType
- IsPrimary
- IsActive
- CreatedAt

### `BarcodeRules`

- Id
- Name
- Prefix
- TotalLength
- ProductCodeStart
- ProductCodeLength
- ValueStart
- ValueLength
- ValueType
- DecimalPlaces
- IsActive

Rules should be configurable and validated to avoid ambiguous parsing.

## 4.3 Hardware tables

### `HardwareDevices`

- Id
- DeviceName
- DeviceType
- ConnectionType
- PortName
- ConfigurationJson
- IsEnabled
- IsDefault
- LastConnectedAt
- CreatedAt

### `HardwareDeviceLogs`

- Id
- DeviceId
- EventType
- Status
- ErrorMessage
- OccurredAt

Do not store sensitive device credentials in plain text.

## 4.4 Loss prevention tables

### `SecurityEvents`

- Id
- EventType
- UserId
- TerminalId
- RelatedEntityType
- RelatedEntityId
- Amount
- Quantity
- Reason
- Severity
- OccurredAt

### `SecurityReviews`

- Id
- SecurityEventId
- ReviewStatus
- ReviewedBy
- ReviewNotes
- ReviewedAt

### `ApprovalRequests`

- Id
- RequestType
- RequestedBy
- ApprovedBy
- RelatedEntityType
- RelatedEntityId
- RequestedValue
- ApprovalStatus
- Reason
- CreatedAt
- ApprovedAt

## 4.5 Cash session extensions

### `CashSessions`

- Id
- TerminalId
- CashierId
- OpeningAmount
- ExpectedClosingAmount
- ActualClosingAmount
- Variance
- Status
- OpenedAt
- ClosedAt
- ApprovedBy

### `CashMovements`

- Id
- CashSessionId
- MovementType
- Amount
- Reason
- CreatedBy
- CreatedAt

## 4.6 Hardware and terminal identity

### `Terminals`

- Id
- TerminalCode
- TerminalName
- DeploymentMode
- IsActive
- LastSeenAt
- CreatedAt

Each transaction should be traceable to a terminal and cashier.

## 4.7 Database design rules

- Primary keys and foreign keys on all relevant tables.
- Appropriate indexes for barcode, SKU, dates, product and transaction lookups.
- Unique constraints for active barcode values where business rules permit.
- Use database transactions for related changes.
- Use migration version tracking.
- Add rollback or recovery procedures.
- Preserve historical sales and stock records.
- Do not delete financial history to correct mistakes; use reversal transactions.
- Add automated migration tests against both clean and upgraded databases.

---

# 5. UI/UX direction — Premium XONIT experience

The UI must look and behave like a professional retail product, not a basic data-entry application.

## 5.1 Visual identity

Recommended design direction:

- Dark charcoal navigation.
- Clean light workspace.
- Restrained accent color.
- Consistent typography.
- Modern icons.
- Clear status indicators.
- Consistent spacing and alignment.
- Professional tables and dialogs.
- Minimal decorative gradients and visual clutter.

The interface should communicate reliability and speed, not simply look flashy.

## 5.2 Main application layout

**Left navigation**

- Dashboard
- POS
- Products
- Inventory
- Purchases
- Suppliers
- Customers
- Promotions
- Cash Management
- Reports
- Loss Prevention
- Users & Permissions
- Hardware
- Settings

**Top bar**

- Store name.
- Current terminal.
- Logged-in user.
- Cash session status.
- Notifications.
- Date and time.
- Quick search.

## 5.3 Dashboard

Use a professional management layout with:

- KPI cards.
- Sales chart.
- Payment breakdown.
- Low-stock alerts.
- Expiry alerts.
- Cash discrepancies.
- Recent transactions.
- Security exceptions.

Avoid overcrowding the dashboard. Users should be able to understand the store's current operating status quickly.

## 5.4 POS workspace

The POS screen is the most important screen in the product.

Recommended structure:

- Large barcode/search input at the top.
- Product results area.
- Cart occupying the main workspace.
- Clearly visible quantity and unit price.
- Prominent discount information.
- Large total payable.
- Payment controls.
- Customer selection.
- Held bill access.
- Cashier and session status.

Keyboard-first operation is mandatory. A cashier should not need to use a mouse for every transaction.

## 5.5 Promotions workspace

Provide:

- Promotion list.
- Promotion creation wizard.
- Product/category selection.
- Date and time scheduling.
- Eligibility rules.
- Coupon management.
- Stacking and priority settings.
- Promotion simulator.
- Performance reports.

Use a clear summary before a promotion is activated.

## 5.6 Hardware workspace

Provide:

- Connected devices.
- Device status.
- Connection settings.
- Test printer.
- Test barcode scanner.
- Test cash drawer.
- Test scale.
- Receipt preview.
- Error history.

## 5.7 Loss prevention workspace

Provide:

- New exceptions.
- Severity filters.
- User filters.
- Date filters.
- Review status.
- Related transaction details.
- Review and resolution actions.

Make the audit trail easy to inspect.

## 5.8 UX quality requirements

- Consistent loading indicators.
- No frozen interface during long operations.
- Clear validation messages.
- Confirmation for destructive actions.
- Keyboard navigation.
- High-DPI support.
- Responsive resizing for common desktop resolutions.
- Accessible text contrast.
- Consistent date, currency and number formatting.

---

# 6. Commercial editions

The product should have three editions, with a clear upgrade path.

## XONIT Essential

**Target:** Small and medium retail shops.

Includes:

- POS billing.
- Products and categories.
- Basic inventory.
- Purchasing and suppliers.
- Customers.
- Cash management.
- Standard reports.
- Basic user permissions.
- Receipt printing.
- Standalone deployment.

## XONIT Professional

**Target:** Growing supermarkets and professional retail stores.

Everything in Essential, plus:

- Advanced promotion engine.
- Coupon management.
- Advanced barcode rules.
- Hardware integration pack.
- Weighing scale support.
- Customer display support.
- Advanced stock controls.
- Detailed audit logs.
- Loss prevention.
- Approval workflows.
- Advanced reports.
- Optional LAN multi-terminal capability.

<badge color="success">Recommended main edition</badge>

## XONIT Enterprise

**Target:** High-volume supermarkets and larger retail operations.

Everything in Professional, plus:

- Higher terminal limits.
- Advanced hardware configurations.
- Custom report templates.
- Advanced security and approval policies.
- Priority support.
- Deployment assistance.
- Data migration assistance.
- Custom integrations, subject to scope.
- Advanced LAN deployment configuration.
- Service-level support options.

**Scope clarification:** Multi-branch head office management, mobile stock management and AI forecasting are not committed XONIT 3.0 features. They should be separately scoped for a future release.

## Commercial add-ons

- Additional POS terminal licenses.
- Additional hardware setup.
- Custom receipt design.
- Custom reports.
- Data migration.
- Installation and training.
- Annual maintenance.
- Priority technical support.
- Custom integrations.

## Pricing strategy

Do not compete only on a low one-time license fee.

Use a combination of:

1. Initial software license.
2. Installation and configuration fee.
3. Additional terminal fee.
4. Annual support and maintenance.
5. Optional customization and integration fees.

Before setting final Sri Lankan market prices, calculate development recovery, support workload, travel/installation costs, hardware compatibility costs and competitor pricing. Do not advertise unlimited support unless it is commercially sustainable.

---

# 7. Non-functional requirements

| Area | Requirement |
|---|---|
| Reliability | No lost completed sales |
| Data integrity | Atomic sale, payment and stock transactions |
| Performance | Barcode response target under 200 ms on supported hardware, excluding device/network latency |
| Startup | Target under 5 seconds on supported hardware |
| Offline | Standalone billing and management without internet |
| Security | Role-based access and approval controls |
| Audit | Traceable sensitive operations |
| Backup | Scheduled and manual backups |
| Recovery | Tested restore process |
| Updates | Versioned migrations and safe application updates |
| Usability | Keyboard-first checkout |
| Compatibility | Documented Windows versions and hardware matrix |

These are acceptance targets to validate through testing, not guaranteed performance claims before benchmarking.

## Backup and recovery

- Automatic scheduled backups.
- Manual backup.
- Backup verification.
- Restore wizard.
- Backup history.
- Safe backup during database activity.
- Clear warning when the latest backup is old or failed.

A backup is not considered reliable until a restore test succeeds.

---

# 8. Phased coding-agent implementation plan

The coding agent must work incrementally. It must inspect the current codebase before changing it.

## Phase 0 — Existing system audit

**Goal:** Establish the real baseline.

Tasks:

1. Inspect the complete solution and project references.
2. Inspect database schema and migrations.
3. Map existing entities, repositories and services.
4. Map existing POS, stock, purchase and sales workflows.
5. Identify duplicated business logic.
6. Review existing tests.
7. Identify security and data-integrity risks.
8. Document missing functionality.
9. Produce a dependency map.
10. Propose a migration strategy.

**Deliverables:**

- Architecture audit.
- Database schema report.
- Existing-feature inventory.
- Technical debt list.
- XONIT 3.0 implementation backlog.

**Acceptance:** No implementation begins until the audit identifies what already exists and what must actually be added.

## Phase 1 — Foundation and database integrity

**Goal:** Prepare the existing application for new modules.

Tasks:

- Strengthen domain/application boundaries.
- Standardize validation and error handling.
- Establish migration conventions.
- Add terminal identity.
- Improve audit logging.
- Add regression tests.
- Verify backup and restore.
- Establish shared money and date handling.

**Acceptance:**

- Existing sales still work.
- Existing database upgrades safely.
- No historical transactions are lost.
- Tests pass against a clean database and an upgraded database.

## Phase 2 — Advanced POS and barcode engine

Tasks:

- Implement barcode processing service.
- Add multiple product barcodes.
- Add configurable barcode parsing rules.
- Add keyboard-first POS workflows.
- Improve held bill handling.
- Add robust payment handling.
- Add transaction-level validation.

**Acceptance:**

- Normal barcodes work.
- Configured embedded barcodes work.
- Invalid barcode formats fail safely.
- Checkout remains responsive.
- Duplicate sales are prevented.

## Phase 3 — Promotions and pricing

Tasks:

1. Implement promotion domain model.
2. Add promotion database migrations.
3. Implement promotion conditions.
4. Implement reward calculations.
5. Implement promotion priority and stacking.
6. Integrate the engine with POS.
7. Add coupons.
8. Add promotion management UI.
9. Add promotion simulator.
10. Add promotion reporting.

**Acceptance:**

- Promotion calculations are deterministic.
- No invalid negative totals.
- Historical sale discounts remain unchanged.
- Promotion conflicts follow documented rules.
- All major promotion types have automated tests.

## Phase 4 — Hardware integration

Tasks:

- Implement hardware abstraction interfaces.
- Add USB/HID scanner support.
- Add ESC/POS printer support.
- Add cash drawer control.
- Add scale integration.
- Add label printer support.
- Add customer display support.
- Add device configuration UI.
- Add device diagnostic tools.

**Acceptance:**

- Hardware failures do not lose sales.
- Devices can be tested independently.
- Supported device models are documented.
- Printer failures can be recovered without duplicate billing.

## Phase 5 — Loss prevention and security

Tasks:

- Review and improve permission system.
- Implement approval requests.
- Implement security event recording.
- Add exception detection rules.
- Add exception review workflow.
- Add audit history screens.
- Add cashier and manager reports.
- Protect completed financial records.

**Acceptance:**

- Sensitive actions are permission-controlled.
- Exceptions are traceable.
- Review history is retained.
- Authorized managers can investigate events.
- The system does not automatically label employees as fraudulent.

## Phase 6 — Cash management and management reporting

Tasks:

- Complete cashier opening and closing.
- Implement cash movement records.
- Add expected/actual reconciliation.
- Add variance reporting.
- Add management dashboard.
- Add sales, profit and inventory reports.
- Add PDF/Excel export.

**Acceptance:**

- Cash session totals reconcile with transactions.
- Payment methods are separately reported.
- Reports match source transaction totals.

## Phase 7 — LAN multi-terminal deployment

Tasks:

- Design server-hosted database access.
- Implement authenticated LAN API.
- Implement terminal registration.
- Implement client/server communication.
- Implement concurrent transaction handling.
- Add server health checks.
- Add backup and recovery for the server.
- Test network interruption scenarios.
- Add terminal management.

**Acceptance:**

- Multiple terminals can transact safely.
- Duplicate transactions are prevented.
- Concurrent stock changes are controlled.
- LAN operation does not depend on cloud connectivity.
- Standalone mode remains supported.

## Phase 8 — Premium UI redesign

Tasks:

- Establish design system.
- Redesign navigation.
- Redesign dashboard.
- Redesign POS.
- Redesign product and inventory screens.
- Redesign promotions workspace.
- Redesign hardware configuration.
- Redesign loss prevention workspace.
- Improve dialogs, tables and reports.
- Validate keyboard navigation and high-DPI scaling.

**Acceptance:**

- Consistent visual design.
- No critical workflow regressions.
- Cashiers can complete common billing tasks quickly.
- Management functions are easy to navigate.

## Phase 9 — QA, release and commercialization

Tasks:

- Unit tests.
- Integration tests.
- Database migration tests.
- Hardware tests.
- LAN stress tests.
- Backup/restore tests.
- Security review.
- Performance testing.
- Installer testing.
- Upgrade testing.
- User acceptance testing.
- Documentation.
- Release packaging.

**Deliverables:**

- XONIT 3.0 release candidate.
- Installer.
- License and activation workflow.
- User manual.
- Administrator manual.
- Hardware compatibility list.
- Troubleshooting guide.
- Release notes.
- Support and maintenance policy.

---

# 9. Coding-agent working rules

The coding agent must follow these rules throughout the project.

1. Inspect before modifying.
2. Never rewrite working modules without a documented reason.
3. Never assume a database table exists; inspect migrations.
4. Never create a second implementation of existing business logic.
5. Keep business rules out of WinForms forms.
6. Use database transactions for financial and inventory operations.
7. Add tests for every new business rule.
8. Add migrations rather than manually changing production databases.
9. Preserve backward compatibility where possible.
10. Do not remove existing functionality without approval.
11. Do not mark a feature complete until its acceptance criteria pass.
12. Document hardware models and protocols actually tested.
13. Never hardcode license secrets or credentials.
14. Do not silently swallow exceptions.
15. Report changed files, migrations, tests and known limitations after every task.

### Required response from the agent after each phase

- What was inspected.
- What was implemented.
- Files changed.
- Database changes.
- Tests added.
- Test results.
- Known issues.
- Manual testing required.
- Remaining work.

---

# 10. Release acceptance checklist

XONIT 3.0 should not be released until all of the following are satisfied:

- [ ] Existing core sales and inventory functionality preserved.
- [ ] Standalone installation works without internet.
- [ ] Database migration and rollback/recovery procedures tested.
- [ ] Barcode engine supports documented formats.
- [ ] Promotion engine passes calculation tests.
- [ ] Discounts and approvals are traceable.
- [ ] Supported printers work reliably.
- [ ] Cash drawer and scale integrations tested.
- [ ] Hardware errors do not lose transactions.
- [ ] Loss prevention events are recorded correctly.
- [ ] Permissions protect sensitive operations.
- [ ] Cash sessions reconcile.
- [ ] Reports match transaction data.
- [ ] Backup and restore verified.
- [ ] LAN multi-terminal tests pass.
- [ ] Installer and updater tested.
- [ ] User and administrator documentation completed.
- [ ] Commercial edition restrictions and licensing tested.

---

# 11. Final product strategy

XONIT 3.0 should be sold on three clear strengths:

**1. Professional checkout:** Fast, reliable billing with proper hardware support.

**2. Commercial control:** Promotions, pricing rules, inventory integrity and cash reconciliation.

**3. Business accountability:** Permissions, approvals, audit history and loss prevention.

The premium value does not come from having the largest number of menu items. It comes from making the important retail workflows reliable, fast and easy to control.

**Recommended build order:** Foundation → POS/barcode → promotions → hardware → loss prevention → cash/reporting → LAN → UI polish → release.

**Commercial recommendation:** Make XONIT Professional the flagship edition. Essential creates an entry point, while Enterprise captures higher-value deployments, installation and support work.

**Future roadmap:** AI/business intelligence, Android companion, multi-branch head office and online ordering should be evaluated for XONIT 4.0 rather than delaying the 3.0 release.

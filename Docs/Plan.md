# **XONIT Retail POS — Technical Specification & Development Plan**



Approved product direction

Windows Desktop



The recommended product is a lightweight, offline-first supermarket POS designed for older Windows computers, with a lifetime licensing model and an architecture that can eventually support multiple checkout terminals.

The most important architectural decision is this:

**Build a single-computer POS first, but design the application around a local database and service layer that can later be moved behind a local-network API without rewriting the entire application.**

That gives XONIT a commercially viable first product without overengineering the initial release.

## **1. Product definition**

# **XONIT Retail POS**

Product specification v1.0

[SmartPoint PDV - Sistema de PDV Moderno e Fácil](https://images.openai.com/static-rsc-4/1tNSjjg-Qb1D1D_Yo-RHTXyqm71LYp1N-N1-9krx3VzWfMXdmqH6WIDQnrRio9nV0G5HLVoq6jbyQENvoBiBQKXHer-9DotmFv6Ei3vKx4f88s0kAcup_TGPRZSyPZB2qN3cwULL7KS4sOPx7A2csn-IUTU2oJezH7tT-VCSRko?purpose=inline)

[smartpointpdv.com.br](https://smartpointpdv.com.br/?utm_source=chatgpt.com)

| Specification     | Decision                  |
| ----------------- | ------------------------- |
| Product type      | Standalone desktop POS    |
| Platform          | Windows 10 and Windows 11 |
| Framework         | C# / .NET 10 LTS          |
| UI                | Windows Forms             |
| Database          | SQLite                    |
| Deployment        | Single terminal initially |
| Future deployment | Multiple LAN terminals    |
| Licensing         | Lifetime license          |
| Operation         | Offline-first             |
| UI theme          | Light only                |
| Target RAM        | 4 GB                      |
| Target CPU        | Intel Core i3 2nd Gen     |
| Storage           | HDD supported             |
| Product images    | Not supported             |

**Primary objective:** Fast checkout, accurate inventory, simple reporting and dependable hardware integration with minimum resource consumption.

## **2. Scope and feature requirements**

The first release should contain six main areas.

| Module    | Included functionality                        |
| --------- | --------------------------------------------- |
| POS       | Search, barcode, cart, discounts, checkout    |
| Products  | Product registration, SKU, barcode, pricing   |
| Inventory | Stock, batches, expiry, restocking, returns   |
| Reports   | Sales, profit, losses, stock analytics        |
| Settings  | Printer, scale, display, backup               |
| Account   | Single administrator login, password recovery |

### **Features explicitly excluded from v1**

- Product images and image galleries.
- Multi-branch management.
- Cloud-dependent checkout.
- Customer loyalty programs.
- Advanced CRM.
- Employee attendance and payroll.
- Accounting ledger and complex financial statements.
- Online ordering and e-commerce.
- Subscription-dependent functionality.
- AI features.
- Heavy dashboard animations.

This is important: don't let the first release turn into a full ERP.

## **3. Technology stack — final selection**

I recommend the following implementation stack.

| Layer             | Technology                            | Reason                             |
| ----------------- | ------------------------------------- | ---------------------------------- |
| Language          | C#                                    | Native Windows development         |
| Framework         | .NET 10 LTS                           | Modern runtime and performance     |
| Desktop UI        | WinForms                              | Lightweight native controls        |
| Database          | SQLite                                | No database server                 |
| ORM/data access   | Dapper                                | Lightweight SQL access             |
| SQLite provider   | Microsoft.Data.Sqlite                 | Native SQLite integration          |
| Logging           | Serilog                               | Local diagnostic logs              |
| Validation        | FluentValidation or manual validation | Input validation                   |
| Password security | PBKDF2                                | Secure password hashing            |
| JSON              | System.Text.Json                      | Configuration and update manifests |
| Installer         | Inno Setup                            | Windows installation               |
| Updates           | Custom updater                        | Developer-managed releases         |
| Testing           | xUnit                                 | Automated testing                  |

### **Important Windows compatibility decision**

There is one compatibility issue worth addressing before development.

Microsoft currently lists .NET 10 support on Windows 10 only for Enterprise and LTSC editions. Windows 10 Home and Pro reached end of support on October 14, 2025.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://learn.microsoft.com\&sz=32)

Microsoft Learn+1



Therefore, I recommend:

- Make Windows 10 22H2 x64 Home/Pro a compatibility testing target.
- Make Windows 10 Enterprise/LTSC and Windows 11 the supported deployment targets where applicable.
- Explicitly test the .NET 10 application on the older Windows 10 machines you intend to sell to.
- Warn customers that unsupported Windows installations carry OS security risks.

See Microsoft's [.NET Windows compatibility matrix](https://learn.microsoft.com/dotnet/core/install/windows?utm_source=chatgpt.com) and [Windows 10 lifecycle](https://learn.microsoft.com/en-us/lifecycle/products/windows-10-home-and-pro?utm_source=chatgpt.com).

.NET 10 is an LTS release with support currently scheduled through November 14, 2028.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://dotnet.microsoft.com\&sz=32)

.NET+1



I would use a self-contained x64 deployment so customers do not need to install the .NET runtime separately.

## **4. Functional specifications**

### **4.1 POS module**

Critical — P0

The checkout interface should be the primary screen when the application opens.

**Required functionality**

| Feature        | Specification                     |
| -------------- | --------------------------------- |
| Product search | Name, SKU, barcode                |
| Barcode input  | Automatic scanner input           |
| Cart           | Add, remove, update quantity      |
| Quantity       | Whole and decimal quantities      |
| Pricing        | Selling price from product        |
| Discount       | Item-level and bill-level         |
| Payments       | Cash, card, split payment         |
| Change         | Automatic cash change calculation |
| Checkout       | Atomic transaction                |
| Receipt        | Thermal receipt printing          |
| Reprint        | Search previous transactions      |
| Cart recovery  | Recover unfinished checkout       |
| Hold cart      | Save and resume a cart            |

**Checkout keyboard shortcuts**

| Shortcut | Action                |
| -------- | --------------------- |
| F1       | Product search        |
| F2       | Quantity              |
| F3       | Discount              |
| F4       | Hold cart             |
| F5       | Resume cart           |
| F6       | Payment               |
| F8       | Reprint receipt       |
| F12      | Complete checkout     |
| Esc      | Cancel current dialog |

Keyboard shortcuts should be configurable later, but these defaults provide a practical cashier workflow.

**Checkout processing sequence**

1. Validate cart.
2. Validate stock availability.
3. Calculate item discounts.
4. Calculate bill discount.
5. Calculate total.
6. Receive payment.
7. Allocate sold quantities to stock batches.
8. Record sale and sale items.
9. Record payment.
10. Record stock movements.
11. Commit database transaction.
12. Print receipt.

A printing failure must never reverse a successfully completed sale. Provide a reprint option instead.

### **4.2 Product management**

Critical — P0

Product fields:

| Field           | Type         |
| --------------- | ------------ |
| Product ID      | Integer      |
| Product name    | Text         |
| SKU             | Text, unique |
| Primary barcode | Text         |
| Category ID     | Integer      |
| Unit            | Enumeration  |
| Cost price      | Decimal      |
| Selling price   | Decimal      |
| Reorder level   | Decimal      |
| Active status   | Boolean      |
| Created date    | Date/time    |
| Updated date    | Date/time    |

Support multiple barcodes for a single product. For example, a product may have a retail barcode and a supplier-specific barcode.

Product registration should work entirely offline.

**Barcode lookup:** The barcode is primarily an identifier. The system must use the locally registered product record to obtain its details. Online lookup can be an optional future enhancement, never a checkout dependency.

### **4.3 Inventory and batch management**

Critical — P0

Every stock receipt should create or update a stock batch.

Required batch fields:

- Batch number.
- Product ID.
- Supplier ID (optional).
- Purchase reference.
- Received quantity.
- Remaining quantity.
- Unit cost.
- Manufacturing date (optional).
- Expiry date (optional).
- Received date.
- Batch status.

**Inventory operations**

| Operation         | Stock effect              |
| ----------------- | ------------------------- |
| Purchase receipt  | Increase                  |
| Sale              | Decrease                  |
| Customer return   | Increase after inspection |
| Supplier return   | Decrease                  |
| Damaged goods     | Decrease                  |
| Expired goods     | Decrease                  |
| Manual adjustment | Increase/decrease         |

Every operation must create a stock movement record.

**Batch allocation: FEFO**

Use First Expired, First Out.

For a product with three batches:

| Batch | Available | Expiry |
| ----- | --------- | ------ |
| A     | 10        | Jan 10 |
| B     | 25        | Jan 20 |
| C     | 40        | Feb 15 |

If the customer purchases 15 units, the system allocates 10 from A and 5 from B.

If no expiry date exists, use the oldest received batch first.

### **4.4 Expiry management**

The application should calculate expiry status automatically.

| Status   | Rule                     |
| -------- | ------------------------ |
| Expired  | Expiry date before today |
| Critical | Within 7 days            |
| Warning  | Within 30 days           |
| Upcoming | Within 60 days           |
| Normal   | More than 60 days        |

Allow the user to:

- View products nearing expiry.
- View batches already expired.
- View the value of expired inventory.
- Record expired goods as losses.
- Mark batches as blocked.
- Prevent blocked/expired stock from being sold.

Expiry alerts should be visible on the dashboard and inventory screen.

### **4.5 Returns**

There should be two separate workflows.

**Customer returns**

- Search original receipt.
- Select products and quantities.
- Support partial returns.
- Record reason.
- Calculate refund.
- Inspect returned items.
- Restock only acceptable goods.
- Link return to original sale.

**Supplier returns**

- Select supplier.
- Select received batch.
- Enter return quantity.
- Record return reason.
- Reduce batch quantity.
- Preserve supplier return history.

Do not automatically restock damaged or expired returned items.

### **4.6 Reports and analytics**

Critical — P0

Dashboard:

- Today's revenue.
- Number of transactions.
- Gross profit.
- Total discounts.
- Returns.
- Low-stock products.
- Expiry alerts.

Reports:

| Report           | Filters                  |
| ---------------- | ------------------------ |
| Sales report     | Date range               |
| Product sales    | Date range, product      |
| Profit report    | Date range               |
| Payment report   | Date range, payment type |
| Inventory report | Category, product        |
| Expiry report    | Expiry period            |
| Stock movement   | Date, movement type      |
| Returns report   | Date, return type        |
| Loss report      | Date, reason             |

**Profit calculation**

\\[ \text{Gross Profit} = \text{Net Sales} - \text{Actual COGS} \\]

Where:

- Net sales exclude discounts and refunded amounts.
- COGS is calculated from the actual cost of batches consumed.
- Damaged and expired inventory is separately reported as inventory loss.

Do not confuse gross profit with net business profit. Rent, salaries, electricity and other operating expenses are outside the initial scope.

## **5. Hardware integration specification**

Hardware integration should be modular.

Create interfaces such as:

```
public interface IBarcodeScanner
{
    event Action<string> BarcodeReceived;
}

public interface IReceiptPrinter
{
    Task PrintReceiptAsync(Receipt receipt);
    Task<bool> TestConnectionAsync();
}

public interface IWeighingScale
{
    Task<decimal> ReadWeightAsync();
}

public interface ICustomerDisplay
{
    Task ShowItemAsync(string name, decimal price);
    Task ShowTotalAsync(decimal total);
    Task ClearAsync();
}
```

### **Hardware support matrix**

| Device                 | Integration approach        |
| ---------------------- | --------------------------- |
| USB barcode scanner    | HID keyboard input          |
| USB thermal printer    | ESC/POS or Windows driver   |
| Serial thermal printer | COM port                    |
| Electronic scale       | USB/RS232 protocol adapter  |
| Pole display           | Serial/VFD protocol adapter |

Important implementation details:

**Barcode scanner**

- Capture scanner input through a dedicated input handler.
- Use a suffix such as Enter or Tab to identify completed scans.
- Avoid accidental barcode capture while other dialogs are active.

**Thermal printer**

- Support 58mm and 80mm paper.
- Configurable printer selection.
- Configurable character encoding.
- Receipt preview.
- Test print.
- Reprint functionality.

**Scale**

- Start with a configurable serial/RS232 adapter.
- Device protocols differ between manufacturers.
- Support stable-weight readings and configurable decimal precision.
- Allow manual weight entry if the scale is unavailable.

**Pole display**

- Create a generic serial display adapter.
- Configure COM port, baud rate and protocol.
- Show product, quantity, unit price and total.

Do not promise universal scale or display compatibility. Maintain a tested device compatibility list.

## **6. Database specification**

Use a normalized SQLite database with foreign keys enabled.

I recommend keeping database migrations version-controlled from the beginning.

### **Database entities**

**Core database groups**

**Product management**

`Products` · `Categories` · `Barcodes` · `Units`

**Inventory**

`StockBatches` · `StockMovements` · `Suppliers` · `Purchases` · `PurchaseItems`

**Sales**

`Sales` · `SaleItems` · `SaleBatchAllocations` · `Payments` · `Returns` · `ReturnItems`

**System**

`Users` · `AppSettings` · `Expenses` · `DatabaseMigrations` · `UpdateHistory` · `AuditLogs`

### **Important database rules**

1. Use primary keys and foreign keys.
2. Enable SQLite foreign-key enforcement.
3. Use unique indexes on SKUs and barcodes.
4. Use database transactions for checkout and stock operations.
5. Never delete completed sales.
6. Store product name, SKU, price and cost snapshots in sale items.
7. Preserve batch-level cost information.
8. Store timestamps consistently in UTC.
9. Use local dates for business reporting.
10. Use soft deletion for products with historical transactions.

### **Financial precision**

Use decimal values in C# and store monetary amounts as integer minor units in SQLite.

For example:

- Rs. 250.00 → 25,000 cents.
- Rs. 125.50 → 12,550 cents.

This avoids floating-point rounding errors.

For quantities, use an appropriately scaled integer representation or SQLite numeric storage with explicit decimal conversion rules.

### **Database performance**

Recommended indexes:

```
CREATE INDEX idx_products_name
ON Products(ProductName);

CREATE INDEX idx_barcodes_code
ON Barcodes(Barcode);

CREATE INDEX idx_batches_product
ON StockBatches(ProductId);

CREATE INDEX idx_batches_expiry
ON StockBatches(ExpiryDate);

CREATE INDEX idx_sales_date
ON Sales(SaleDate);

CREATE INDEX idx_movements_product
ON StockMovements(ProductId);
```

Use SQLite WAL mode, appropriate busy timeouts and controlled transaction handling.

Avoid loading every product into memory when searching. Use indexed queries and pagination.

## **7. Future multi-terminal architecture**

This is one of the most important decisions for XONIT's future.

You selected future multi-computer support, so I recommend designing the application with repository interfaces and a clear separation between business logic and data access.

### **Initial architecture — single computer**

**POS Desktop — Terminal 01**

**Application Services**

**SQLite — Local Database**

### **Future architecture — multiple terminals**

**Terminal 01**

Cashier 01

**Terminal 02**

Cashier 02

**Local Network API**

ASP.NET Core Web API

**Central Store Database**

SQLite initially replaced by PostgreSQL or SQL Server when required

### **Architectural requirements from day one**

Create these interfaces:

```
public interface IProductRepository { }

public interface ISalesRepository { }

public interface IInventoryRepository { }

public interface IStockMovementRepository { }

public interface IReportRepository { }
```

The actual implementations should be independent of the user interface.

**Critical:** Do not share an SQLite database file between multiple computers over a network drive. SQLite is suitable for a local single-terminal database. When multiple terminals arrive, use a central database server accessed through an API.

Also introduce:

- Store ID.
- Terminal ID.
- Transaction ID.
- Unique receipt number.
- Sale creation timestamp.
- Idempotency key for checkout requests.

These will make future synchronization and duplicate-sale prevention easier.

## **8. Login and lifetime licensing**

### **Account system**

Initial installation should create one administrator account.

Requirements:

- Username and password.
- Secure password hash.
- Change password.
- Login session.
- Automatic lock after inactivity.
- Recovery code.
- Failed login attempt throttling.

I recommend PBKDF2 with a unique salt and appropriately configured work factor, using the .NET cryptographic APIs.

Do not store plaintext passwords or recoverable password copies.

### **Lifetime license design**

Since this is a commercial XONIT product, create licensing separately from the POS business logic.

**License activation workflow**

1. **Installation**

   Generate an installation identifier.
2. **Activation**

   User enters a license key or uses an offline activation process.
3. **Verification**

   Validate a signed license containing product, customer, edition and activation information.
4. **Local storage**

   Save the verified license securely.
5. **Offline usage**

   POS continues working without internet access.

Suggested licensing rules:

- One lifetime license per registered store/installation.
- No recurring subscription.
- Internet not required for checkout.
- Optional online activation.
- Offline activation supported.
- Hardware replacement transfer process.
- License verification using a digital signature.
- No expiry-based blocking of customer transactions.

Do not use a simple editable text file as the license verification mechanism.

I would also keep licensing separate from the updater, so a server outage cannot disable a supermarket's checkout.

## **9. Automatic update infrastructure**

Use your existing XONIT VPS as the update distribution server.

Suggested layout:

```
updates.xonitspace.com/
│
├── stable/
│   ├── manifest.json
│   ├── releases/
│   │   ├── 1.0.0/
│   │   ├── 1.0.1/
│   │   └── 1.1.0/
│   └── signatures/
│
└── beta/
    ├── manifest.json
    └── releases/
```

### **Update manifest example**

```
{
  "product": "XONIT-RETAIL-POS",
  "channel": "stable",
  "latestVersion": "1.0.1",
  "minimumVersion": "1.0.0",
  "releaseNotes": "Performance improvements and bug fixes",
  "packageUrl": "https://updates.xonitspace.com/stable/releases/1.0.1/package.zip",
  "sha256": "PACKAGE_SHA256",
  "signature": "DIGITAL_SIGNATURE"
}
```

### **Update behavior**

| Scenario                 | Expected behavior        |
| ------------------------ | ------------------------ |
| No internet              | Continue working         |
| No update                | No notification          |
| Update available         | Ask user                 |
| User accepts             | Download and verify      |
| User declines            | Continue current version |
| Download interrupted     | Retry later              |
| Invalid signature        | Reject update            |
| Installation fails       | Restore previous version |
| Database migration fails | Restore database backup  |

Use a separate updater process with permission to replace application files.

The updater must:

1. Download package to a temporary folder.
2. Verify digital signature and hash.
3. Close POS after confirmation.
4. Back up database.
5. Replace application files.
6. Apply compatible database migrations.
7. Restart POS.
8. Record update result.

Use HTTPS and sign releases with a private signing key kept away from the public VPS.

## **10. Backup and recovery**

This must be a first-class module, not an afterthought.

Recommended options:

- Automatic daily backup.
- Manual backup.
- Restore from backup.
- USB drive backup.
- Configurable backup location.
- Backup history.
- Retention policy.
- Database integrity check.

Suggested storage:

```
C:\ProgramData\XONIT\RetailPOS\
│
├── Database\
│   └── retailpos.db
│
├── Backups\
│   ├── daily\
│   └── manual\
│
├── Logs\
│
├── Config\
│
└── Updates\
```

Never store the production database in the installation directory under `Program Files`.

For SQLite backups, use SQLite's online backup API or another WAL-aware backup process. Never assume copying only the `.db` file while the application is running is safe.

## **11. User interface design specification**

Use a consistent light theme.

Recommended XONIT palette:

| Element        | Color     |
| -------------- | --------- |
| Primary        | `#155EEF` |
| Dark navy      | `#102A56` |
| Background     | `#F7F9FC` |
| Surface        | `#FFFFFF` |
| Main text      | `#172033` |
| Secondary text | `#667085` |
| Success        | `#12B76A` |
| Warning        | `#F79009` |
| Danger         | `#D92D20` |
| Borders        | `#E4E7EC` |

### **Main application navigation**

**XONIT Retail POS**

Online updates enabled

**Point of Sale**

Main checkout screen

**Products**

Manage product records

**Inventory**

Batches, expiry and stock

**Restocking**

Receive and return stock

**Reports**

Sales, profit and losses

**Settings**

Hardware and system settings

### **POS screen layout**

The POS screen should prioritize the cashier's workflow.

- Top: barcode/search input.
- Left: cart items.
- Right: bill summary and payment.
- Bottom: keyboard shortcuts and cashier status.

No unnecessary charts, pictures or decorative animations.

### **UI performance rules**

- Use native WinForms controls.
- Avoid browser-based embedded interfaces.
- Avoid heavyweight UI frameworks.
- Use virtualized lists or DataGridView virtual mode for large tables.
- Keep database operations away from the UI thread.
- Avoid repeatedly creating and destroying large numbers of controls.
- Cache only frequently used data.
- Do not load every inventory record into memory.

## **12. Development project structure**

I recommend this solution structure:

```
XONIT.RetailPOS/
│
├── XONIT.RetailPOS.sln
│
├── src/
│   │
│   ├── RetailPOS.Desktop/
│   │   ├── Forms/
│   │   ├── Controls/
│   │   ├── Components/
│   │   ├── Resources/
│   │   └── Program.cs
│   │
│   ├── RetailPOS.Core/
│   │   ├── Entities/
│   │   ├── DTOs/
│   │   ├── Interfaces/
│   │   ├── Enums/
│   │   └── Exceptions/
│   │
│   ├── RetailPOS.Application/
│   │   ├── Services/
│   │   ├── Validators/
│   │   ├── UseCases/
│   │   └── Mappings/
│   │
│   ├── RetailPOS.Infrastructure/
│   │   ├── Database/
│   │   ├── Repositories/
│   │   ├── Hardware/
│   │   ├── Security/
│   │   ├── Backup/
│   │   └── Updates/
│   │
│   ├── RetailPOS.Updater/
│   │   ├── Download/
│   │   ├── Verification/
│   │   ├── Installation/
│   │   └── Recovery/
│   │
│   └── RetailPOS.Tests/
│       ├── Unit/
│       ├── Integration/
│       └── Performance/
│
├── database/
│   └── migrations/
│
├── installer/
│
├── docs/
│
└── README.md
```

### **Architectural rules**

- Core must not depend on WinForms.
- Business logic must not directly execute UI operations.
- Database access must go through repositories.
- Hardware integrations must use interfaces.
- Updates must be independent of the POS process.
- All schema changes must have migrations.
- Important business operations must have automated tests.

This separation will make future development and maintenance much easier.

# **13. Development implementation roadmap**

I recommend developing in eight milestones.

## **Development milestones**

1. **Milestone 1 — Foundation**

   P0
   - Create .NET solution.
   - Setup WinForms UI.
   - Setup SQLite database.
   - Implement migrations.
   - Create repository interfaces.
   - Implement administrator login.
   - Establish theme and navigation.

   Deliverable: Working desktop application foundation.
2. **Milestone 2 — Product management**
   - Product CRUD.
   - Categories.
   - Barcode registration.
   - SKU validation.
   - Product search.
   - Cost and selling prices.

   Deliverable: Complete product catalogue.
3. **Milestone 3 — POS and checkout**

   Core release blocker
   - Barcode scanning.
   - Search and cart.
   - Quantity and discount.
   - Cash and card payment.
   - Split payment.
   - Transaction handling.
   - Receipt printing.
   - Reprint and held carts.

   Deliverable: A working supermarket checkout.
4. **Milestone 4 — Inventory**
   - Stock batches.
   - Restocking.
   - FEFO allocation.
   - Stock movements.
   - Expiry alerts.
   - Customer returns.
   - Supplier returns.
   - Damaged and expired stock.

   Deliverable: Complete inventory management.
5. **Milestone 5 — Reports**
   - Daily sales.
   - Product sales.
   - Gross profit.
   - Payment reports.
   - Inventory valuation.
   - Expiry and loss reports.

   Deliverable: Business reporting module.
6. **Milestone 6 — Hardware**
   - Thermal printer settings.
   - Printer test.
   - Scale integration.
   - Pole display integration.
   - Hardware connection management.

   Deliverable: Hardware-compatible POS.
7. **Milestone 7 — Commercial features**
   - Lifetime license activation.
   - Offline activation.
   - Automatic updates.
   - Database backups.
   - Restore functionality.
   - Installer and uninstaller.

   Deliverable: Commercially distributable product.
8. **Milestone 8 — Testing and release**
   - Legacy hardware testing.
   - Database stress testing.
   - Power failure testing.
   - Checkout testing.
   - Update recovery testing.
   - Pilot supermarket installation.

   Release candidate

### **Suggested development timeline**

For one developer working consistently:

| Milestone             | Estimated duration |
| --------------------- | ------------------ |
| Foundation            | 3–4 days           |
| Products              | 2–3 days           |
| POS and checkout      | 5–7 days           |
| Inventory             | 5–7 days           |
| Reports               | 2–3 days           |
| Hardware              | 3–5 days           |
| Licensing and updates | 3–5 days           |
| Testing and release   | 4–6 days           |

# **27–40 days**

Estimated development effort, not a guaranteed delivery deadline. Hardware protocol discovery and testing may extend the schedule.

# **14. Quality assurance and acceptance criteria**

Do not release the software just because the screens are finished.

The following tests should be mandatory.

| Test                     | Acceptance criteria                                    |
| ------------------------ | ------------------------------------------------------ |
| Product search           | Correct results with large catalogues                  |
| Barcode scanning         | Correct product added without manual search            |
| Checkout                 | Sale, payment and stock committed atomically           |
| Power interruption       | No partial or corrupted transaction                    |
| Batch allocation         | FEFO works correctly                                   |
| Expiry                   | Expired stock cannot be sold                           |
| Returns                  | Correct stock and financial records                    |
| Profit                   | Actual batch cost used                                 |
| Printer                  | Correct 58mm/80mm receipt                              |
| Scale                    | Stable weight received correctly                       |
| Display                  | Current item and total displayed                       |
| Backup                   | Successful database restoration                        |
| Update                   | Invalid package rejected                               |
| License                  | Offline activation works                               |
| Multi-terminal readiness | Business services independent of SQLite implementation |

### **Performance acceptance targets**

These are proposed engineering targets to verify on your actual minimum hardware.

| Measurement                  | Target                 |
| ---------------------------- | ---------------------- |
| Application startup          | Under 5 seconds        |
| Local barcode lookup         | Under 200 ms           |
| POS cart update              | Under 100 ms           |
| Checkout database processing | Under 500 ms           |
| UI response during searches  | No noticeable freezing |
| Idle RAM                     | Target under 150 MB    |
| Typical working RAM          | Target under 250 MB    |

These are targets, not established benchmark results. Printing time is excluded from checkout database processing.

**Test hardware must include:**

- Intel Core i3 2nd Generation.
- 4 GB RAM.
- Mechanical HDD.
- Windows 10 22H2.
- USB barcode scanner.
- 80mm thermal printer.

Also test with at least 50,000 products and a large transaction history.

# **15. Commercial release strategy**

Since you're choosing lifetime licensing, I would avoid building a subscription system.

Instead:

**XONIT Retail POS — Lifetime Edition**

Potential commercial inclusions:

- One-time license.
- Local offline operation.
- Product and inventory management.
- Unlimited sales transactions.
- Thermal printer integration.
- Standard software updates.
- Database backup and restore.
- Basic technical support.

Potential paid services:

- Hardware installation.
- Data migration from existing POS.
- Custom receipt templates.
- Additional hardware integrations.
- On-site installation and training.
- Future multi-terminal upgrade.

You can maintain a central license management service, but it must never become a dependency for normal checkout.

# **16. Final technical decisions**

Here is the implementation baseline I would freeze before coding.

| Decision             | Final recommendation                                     |
| -------------------- | -------------------------------------------------------- |
| Programming language | C#                                                       |
| Framework            | .NET 10 LTS, subject to Windows compatibility validation |
| UI                   | WinForms                                                 |
| Deployment           | Self-contained x64                                       |
| Database             | SQLite                                                   |
| Data access          | Dapper                                                   |
| Architecture         | Layered architecture                                     |
| Hardware             | Separate adapters                                        |
| Barcode              | USB HID                                                  |
| Printer              | ESC/POS                                                  |
| Scale                | USB/RS232                                                |
| Pole display         | Serial/VFD                                               |
| Update               | Custom signed updater                                    |
| Licensing            | Lifetime                                                 |
| Operation            | Offline-first                                            |
| Backup               | Automatic + manual                                       |
| Theme                | Light only                                               |
| Future expansion     | Local network API                                        |

# **17. What I would build first**

My recommendation is to resist developing all eight milestones at once.

Start with a complete working vertical slice:

## **First working prototype**

Development priority

[เอกสารการใช้งาน - Onepointofsale](https://images.openai.com/static-rsc-4/PVmcGwTT9Oqqht176oSoxHtEFserRRJoNo5a-6mChFHBKI8_NAug-oSP7P0G3SBN_sk3ChJB3KZ10ddaHVOr8b62pcfUcSvbpUNWCev0KgsUAnX86gkwWa--3Fct6C-ocYrIdzGKlCDaRTTLJuNGWaij_E4i7uoP6lOVDgOpXu0?purpose=inline)

[shop.onepointofsale.com](https://shop.onepointofsale.com/document/?utm_source=chatgpt.com)

1. Application opens.
2. Administrator logs in.
3. Administrator registers products.
4. Cashier scans a barcode.
5. Product automatically appears in cart.
6. Cashier enters quantity.
7. Cashier completes cash payment.
8. Stock is deducted.
9. Receipt is printed.
10. Sale appears in daily sales report.

    **Prototype success condition:** A supermarket can complete a real transaction entirely offline on the minimum target PC.

Once this works reliably, expand into batch inventory, expiry management, reporting and the remaining hardware.

## **18. Three documents I recommend maintaining**

To prevent AI-assisted development from becoming inconsistent, maintain these documents inside the repository:

1. `PROJECT_SPECIFICATION.md` — Complete product requirements and feature boundaries.
2. `TECHNICAL_ARCHITECTURE.md` — Architecture, database design, interfaces and coding rules.
3. `DEVELOPMENT_ROADMAP.md` — Milestones, tasks, acceptance criteria and completed work.

Every development session should follow these documents. Do not let an AI coding agent independently redesign the architecture or introduce unnecessary libraries.

**My final recommendation:** Build XONIT Retail POS as a genuinely lightweight retail product, not a miniature ERP. Its competitive advantage should be speed, offline reliability, affordability and compatibility with older supermarket computers.

The next practical step is to turn this specification into the actual three repository documents and initialize the .NET solution.
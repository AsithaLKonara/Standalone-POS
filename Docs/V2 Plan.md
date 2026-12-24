# **XONIT POS 2.0 — Product & Technical Specification**

# **XONIT POS 2.0**

Product direction approved

**Professional Offline Supermarket Management System**

## Sell Faster. Manage Smarter.

Target market

**Supermarkets & grocery stores**

Development strategy

**Balanced development**

Interface

**Modern desktop UI**

Deployment

**Standalone / offline-first**

PRODUCT SPECIFICATION · VERSION 2.0 · 24 DECEMBER 2026

This specification is designed around your existing project, not a replacement architecture.

## **1. Product vision**

XONIT should become a complete standalone supermarket management application capable of managing the entire daily operation of a retail business.

The application must support:

- Fast cashier operations.
- Accurate stock and purchasing.
- Customer and supplier management.
- Cash and financial management.
- Employee and shift management.
- Business intelligence.
- Hardware integration.
- Reliable offline operation.
- Easy installation and maintenance.

### **Product principles**

| Principle       | Requirement                                         |
| --------------- | --------------------------------------------------- |
| Offline-first   | Core operations never require internet              |
| Performance     | Fast on older Windows computers                     |
| Reliability     | Financial and stock transactions must be consistent |
| Usability       | Minimal clicks for frequent operations              |
| Security        | Role-based permissions and audit trails             |
| Accuracy        | Every financial and stock movement traceable        |
| Maintainability | Modular architecture and versioned migrations       |

## **2. Existing architecture — what stays**

Your existing six-project solution should remain the foundation.

## **XONIT.RetailPOS.sln**

**RetailPOS.Core**

Entities, enums, DTOs, interfaces, Money and Quantity

**RetailPOS.Application**

Business workflows, validation and services

**RetailPOS.Infrastructure**

SQLite, Dapper, repositories, hardware, logging and backup

**RetailPOS.Desktop**

WinForms screens, navigation and user interactions

**RetailPOS.Updater**

Signed updates and safe database upgrades

**RetailPOS.Tests**

Unit, integration and performance tests

**Technology decisions**

| Component   | Decision             |
| ----------- | -------------------- |
| Runtime     | .NET 8               |
| UI          | Windows Forms        |
| Database    | SQLite               |
| Data access | Dapper               |
| Logging     | Serilog              |
| Testing     | xUnit                |
| Installer   | Inno Setup           |
| Backup      | SQLite online backup |
| Licensing   | Offline RSA-SHA256   |
| Updates     | Signed packages      |

I recommend retaining these technologies for version 2.0.

The most important architectural improvement is to strengthen the boundaries between business operations, database transactions, hardware and presentation.

# **3. Functional product specification**

The following requirements define what the finished product should do.

## **Module 01 — Dashboard**

[ImenPOS — Modern POS Dashboard UI Design for Retail Web App by Aldi Dwi Kurniawan on Dribbble](https://images.openai.com/static-rsc-4/eMSrnGocLtD5-X3ipw6v8Apm4umgVQgqux2NRurXVDqanblJQjAYP2rXbVfBvp_OGNJCxCH8vyDtmIQMvLSuBRJlYBU8N2t2oK5wSmwuTTttdsBOQUmUX4FsKXZE3QyYrhGd8JvQMFPHCsCgCshyE2CKCprrjuU-lh6c6rhLgNQ?purpose=inline)

[dribbble.com](https://dribbble.com/shots/27074833-ImenPOS-Modern-POS-Dashboard-UI-Design-for-Retail-Web-App?utm_source=chatgpt.com)

**Purpose:** Give the owner or manager a complete overview of the supermarket.

| Feature            | Description                           | Priority |
| ------------------ | ------------------------------------- | -------- |
| Today's sales      | Total completed sales                 | P0       |
| Gross profit       | Sales less actual COGS                | P0       |
| Transactions       | Number of completed bills             | P0       |
| Average bill       | Average transaction value             | P1       |
| Cash collected     | Actual cash payments received         | P0       |
| Card collections   | Card payments received                | P1       |
| Outstanding credit | Unpaid customer balances              | P0       |
| Low stock          | Products below reorder level          | P0       |
| Expiry alerts      | Expired and upcoming expiry items     | P0       |
| Top products       | Best-selling items                    | P1       |
| Sales chart        | Daily/weekly/monthly trends           | P1       |
| Recent activity    | Recent sales, returns and adjustments | P1       |

Dashboard should support Today, Yesterday, This Week, This Month and Custom Date Range.

Access to sensitive financial metrics must depend on user permissions.

## **Module 02 — Point of Sale**

Core business module

[Main Interface (POS) | POSfix](https://images.openai.com/static-rsc-4/-vJwGbi4GX9hl-O6DfxVRcRoOAEu-JGQmWirNU6LsTYWv5GvY4VLZdBjpVWg8k0cSoF6mI0chgnib8JEaXseJAqO0OtkELKgcBlBh0AHhWEYn0A48KfLGHRgRG7eMXOladKIlHRV65XwzzTUh4NXGyuKxYkEwc_QrAp1kwAJwY8?purpose=inline)

[docs.posfix.md](https://docs.posfix.md/en/docs/Windows/interfata-pos?utm_source=chatgpt.com)

### **2.1 Sales workflow**

1. Scan or search for a product.
2. Add the product to the cart.
3. Adjust quantity if necessary.
4. Select customer if required.
5. Apply permitted discounts.
6. Select payment method.
7. Complete payment.
8. Save transaction.
9. Print receipt automatically.

### **2.2 Advanced selling features**

| Feature             | Requirement                         |
| ------------------- | ----------------------------------- |
| Barcode scanning    | Instant scan-to-cart                |
| Product search      | SKU, barcode, name                  |
| Product grid        | Quick-access products               |
| Categories          | Configurable quick categories       |
| Favorites           | Frequently sold products            |
| Quantity editing    | PCS and decimal units               |
| Line discount       | Individual item discount            |
| Bill discount       | Entire transaction discount         |
| Price override      | Permission-controlled               |
| Multiple held bills | Multiple independent carts          |
| Customer selection  | Search or create customer           |
| Cash payment        | Cash received and change            |
| Card payment        | Terminal/slip reference             |
| Split payment       | Multiple payment methods            |
| Credit sale         | Authorized customer credit          |
| Receipt printing    | Automatic after successful checkout |
| Reprint             | Clearly marked duplicate            |
| Sale cancellation   | Controlled void workflow            |

### **2.3 Payment architecture**

Payment methods should be extensible:

- Cash
- Card
- Bank transfer
- Customer credit
- Store credit
- Split payment

Each payment must have its own amount, method, reference and timestamp.

For card transactions, the POS records the payment result and terminal reference; it should not assume that it directly processes bank cards.

### **2.4 Checkout performance**

Proposed targets:

- Barcode lookup: under 100 ms under normal local conditions.
- Add scanned item: under 100 ms.
- No unnecessary dialog after every scan.
- No database operation blocking the UI thread.
- Checkout transaction: under 3 seconds under normal conditions, excluding hardware delays.

### **2.5 Important business rules**

- A completed sale cannot be silently edited.
- A correction must be represented by a void, return or adjustment.
- A sale and its stock deduction must commit together.
- Repeated checkout requests must not create duplicate sales.
- Failed printing must never invalidate an already completed sale.
- Discount and price overrides must be permission-controlled.

## **Module 03 — Product & Category Management**

[Zyra — All-in-one POS, ERP & Online Store](https://images.openai.com/static-rsc-4/t2aT5MWt9SiyXKNNYiOiiC4UH2xmL8Kp7O85o8cgK9GBn31zon8CtEvTb6giBJ45SDYr34q2_FWs3rO41N_DwAL7UM_zXRi7Dh4RX9hhgBWrVNXhYw2nRhrBA9WL-hhmxtyJ3iK1zgAjOZdKwE1Urx6owSbWflhSTI1YTFz66Jo?purpose=inline)

[zyra-pos.vercel.app](https://zyra-pos.vercel.app/?utm_source=chatgpt.com)

### **Product information**

Each product should support:

- Product ID
- SKU
- Product name
- Description
- Primary barcode
- Additional barcodes
- Category
- Brand
- Unit of measurement
- Purchase cost
- Retail selling price
- Wholesale price
- Tax configuration
- Reorder level
- Maximum stock level
- Product image
- Expiry tracking requirement
- Active/inactive status

### **Additional functionality**

- Bulk product creation.
- CSV/Excel import and export.
- Bulk price updates.
- Barcode label printing.
- Multiple selling prices.
- Product price history.
- Duplicate barcode detection.
- Product variants where appropriate.
- Product bundles.
- Weighted products.

### **Supermarket-specific requirements**

The product model must support:

- PCS
- KG
- G
- L
- ML
- PKT
- BOX
- BOTTLE
- PACK
- DOZEN

Weighted products must support accurate decimal quantities and price calculations.

## **Module 04 — Inventory & Stock Control**

[Control Stock and Pricing with Supermarket Software | HashMicro](https://images.openai.com/static-rsc-4/x9-1cgelZiS4A3_Yz9bMPIMeTSkTipg_MAYcz9nARV7Ik4y9yunZMEIXVIyX-ciZxFonOagYgypYqhxmrfUebe00OB9HSmFYc0smEPz4uzmkMhwC5JhuPmPX0Elc7DwT7HIxFH7Gnk8TUMgmMfGi_TsjmcfMzhkuMDjVjwF8ku8?purpose=inline)

[hashmicro.com](https://www.hashmicro.com/au/hash-supermarket-software?utm_source=chatgpt.com)

Extend the existing batch and FEFO implementation.

| Feature              | Description                       |
| -------------------- | --------------------------------- |
| Stock overview       | Current available quantity        |
| Batch tracking       | Track individual received batches |
| FEFO                 | Earliest expiry sold first        |
| Stock adjustment     | Increase/decrease inventory       |
| Stock counting       | Physical count                    |
| Stock reconciliation | Compare actual versus system      |
| Stock transfers      | Transfer between locations        |
| Stock reservation    | Reserve stock for orders          |
| Stock write-off      | Damaged and expired goods         |
| Stock alerts         | Reorder notifications             |
| Stock valuation      | Inventory asset value             |
| Dead stock           | No/low sales over a period        |
| Stock turnover       | Inventory efficiency              |
| Movement history     | Full stock audit trail            |

### **Inventory rules**

Every quantity change must create a stock movement record.

No direct stock quantity editing should be allowed without a corresponding movement entry.

For supermarket expiry control:

- Expired batches must never be sold.
- Blocked batches must never be sold.
- FEFO allocation must be deterministic.
- Partial batch consumption must be supported.
- Return and write-off operations must preserve history.

## **Module 05 — Purchasing & Suppliers**

[Real-Time Manufacturing Inventory Software | Boost Agility](https://images.openai.com/static-rsc-4/KjF8phwl9SM7043S0XV9x-ISuaqTnFYjBMwB4HAVaKa1aUhg8f9JNpflU_JHWPp-hl7YzLwWwKNFAFFrkv1RCbP27eLnSeZ_PvH9MieuS_MrvdVwRSUxsYMAHpEvgqleX0YSZ-6f1ZlQePsZqeOENFl15xh9Ww1Be4BflDAqEsU?purpose=inline)

[manufacturo.com](https://manufacturo.com/manufacturo-manufacturing-management-software/manufacturing-inventory-management/?utm_source=chatgpt.com)

### **Purchasing workflow**

\#chatgpt-mermaid-\_r_fj\_{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";font-size:16px;fill:rgb(237, 237, 237);}@keyframes edge-animation-frame{from{stroke-dashoffset:0;}}@keyframes dash{to{stroke-dashoffset:0;}}#chatgpt-mermaid-\_r_fj\_ .edge-animation-slow{stroke-dasharray:9,5!important;stroke-dashoffset:900;animation:dash 50s linear infinite;stroke-linecap:round;}#chatgpt-mermaid-\_r_fj\_ .edge-animation-fast{stroke-dasharray:9,5!important;stroke-dashoffset:900;animation:dash 20s linear infinite;stroke-linecap:round;}#chatgpt-mermaid-\_r_fj\_ .error-icon{fill:rgb(48, 48, 48);}#chatgpt-mermaid-\_r_fj\_ .error-text{fill:rgb(237, 237, 237);stroke:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fj\_ .edge-thickness-normal{stroke-width:1px;}#chatgpt-mermaid-\_r_fj\_ .edge-thickness-thick{stroke-width:3.5px;}#chatgpt-mermaid-\_r_fj\_ .edge-pattern-solid{stroke-dasharray:0;}#chatgpt-mermaid-\_r_fj\_ .edge-thickness-invisible{stroke-width:0;fill:none;}#chatgpt-mermaid-\_r_fj\_ .edge-pattern-dashed{stroke-dasharray:3;}#chatgpt-mermaid-\_r_fj\_ .edge-pattern-dotted{stroke-dasharray:2;}#chatgpt-mermaid-\_r_fj\_ .marker{fill:rgb(175, 175, 175);stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_fj\_ .marker.cross{stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_fj\_ svg{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";font-size:16px;}#chatgpt-mermaid-\_r_fj\_ p{margin:0;}#chatgpt-mermaid-\_r_fj\_ .label{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fj\_ .cluster-label text{fill:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fj\_ .cluster-label span{color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fj\_ .cluster-label span p{background-color:transparent;}#chatgpt-mermaid-\_r_fj\_ .label text,#chatgpt-mermaid-\_r_fj\_ span{fill:rgb(237, 237, 237);color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fj\_ .node rect,#chatgpt-mermaid-\_r_fj\_ .node circle,#chatgpt-mermaid-\_r_fj\_ .node ellipse,#chatgpt-mermaid-\_r_fj\_ .node polygon,#chatgpt-mermaid-\_r_fj\_ .node path{fill:rgb(9, 23, 44);stroke:rgb(31, 78, 148);stroke-width:1px;}#chatgpt-mermaid-\_r_fj\_ .rough-node .label text,#chatgpt-mermaid-\_r_fj\_ .node .label text,#chatgpt-mermaid-\_r_fj\_ .image-shape .label,#chatgpt-mermaid-\_r_fj\_ .icon-shape .label{text-anchor:middle;}#chatgpt-mermaid-\_r_fj\_ .node .katex path{fill:#000;stroke:#000;stroke-width:1px;}#chatgpt-mermaid-\_r_fj\_ .rough-node .label,#chatgpt-mermaid-\_r_fj\_ .node .label,#chatgpt-mermaid-\_r_fj\_ .image-shape .label,#chatgpt-mermaid-\_r_fj\_ .icon-shape .label{text-align:center;}#chatgpt-mermaid-\_r_fj\_ .node.clickable{cursor:pointer;}#chatgpt-mermaid-\_r_fj\_ .root .anchor path{fill:rgb(175, 175, 175)!important;stroke-width:0;stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_fj\_ .arrowheadPath{fill:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_fj\_ .edgePath .path{stroke:rgb(175, 175, 175);stroke-width:1px;}#chatgpt-mermaid-\_r_fj\_ .flowchart-link{stroke:rgb(175, 175, 175);fill:none;}#chatgpt-mermaid-\_r_fj\_ .edgeLabel{background-color:rgb(0, 0, 0);text-align:center;}#chatgpt-mermaid-\_r_fj\_ .edgeLabel p{background-color:rgb(0, 0, 0);}#chatgpt-mermaid-\_r_fj\_ .edgeLabel rect{opacity:0.5;background-color:rgb(0, 0, 0);fill:rgb(0, 0, 0);}#chatgpt-mermaid-\_r_fj\_ .labelBkg{background-color:rgba(0, 0, 0, 0.5);}#chatgpt-mermaid-\_r_fj\_ .cluster rect{fill:rgb(48, 48, 48);stroke:rgba(255, 255, 255, 0.15);stroke-width:1px;}#chatgpt-mermaid-\_r_fj\_ .cluster text{fill:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fj\_ .cluster span{color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fj\_ div.mermaidTooltip{position:absolute;text-align:center;max-width:200px;padding:2px;font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";font-size:12px;background:rgb(48, 48, 48);border:1px solid rgba(255, 255, 255, 0.15);border-radius:2px;pointer-events:none;z-index:100;}#chatgpt-mermaid-\_r_fj\_ .flowchartTitleText{text-anchor:middle;font-size:18px;fill:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fj\_ rect.text{fill:none;stroke-width:0;}#chatgpt-mermaid-\_r_fj\_ .icon-shape,#chatgpt-mermaid-\_r_fj\_ .image-shape{background-color:rgb(0, 0, 0);text-align:center;}#chatgpt-mermaid-\_r_fj\_ .icon-shape p,#chatgpt-mermaid-\_r_fj\_ .image-shape p{background-color:rgb(0, 0, 0);padding:2px;}#chatgpt-mermaid-\_r_fj\_ .icon-shape .label rect,#chatgpt-mermaid-\_r_fj\_ .image-shape .label rect{opacity:0.5;background-color:rgb(0, 0, 0);fill:rgb(0, 0, 0);}#chatgpt-mermaid-\_r_fj\_ .label-icon{display:inline-block;height:1em;overflow:visible;vertical-align:-0.125em;}#chatgpt-mermaid-\_r_fj\_ .node .label-icon path{fill:currentColor;stroke:revert;stroke-width:revert;}#chatgpt-mermaid-\_r_fj\_ .node .neo-node{stroke:rgb(31, 78, 148);}#chatgpt-mermaid-\_r_fj\_ [data-look="neo"].node rect,#chatgpt-mermaid-\_r_fj\_ [data-look="neo"].cluster rect,#chatgpt-mermaid-\_r_fj\_ [data-look="neo"].node polygon{stroke:url(#chatgpt-mermaid-\_r_fj\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_fj\_ [data-look="neo"].swimlane.cluster rect{filter:none;}#chatgpt-mermaid-\_r_fj\_ [data-look="neo"].node path{stroke:url(#chatgpt-mermaid-\_r_fj\_-gradient);stroke-width:1px;}#chatgpt-mermaid-\_r_fj\_ [data-look="neo"].node .outer-path{filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_fj\_ [data-look="neo"].node .neo-line path{stroke:rgb(31, 78, 148);filter:none;}#chatgpt-mermaid-\_r_fj\_ [data-look="neo"].node circle{stroke:url(#chatgpt-mermaid-\_r_fj\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_fj\_ [data-look="neo"].node circle .state-start{fill:#000000;}#chatgpt-mermaid-\_r_fj\_ [data-look="neo"].icon-shape .icon{fill:url(#chatgpt-mermaid-\_r_fj\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_fj\_ [data-look="neo"].icon-shape .icon-neo path{stroke:url(#chatgpt-mermaid-\_r_fj\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_fj\_ .node text{font-size:14px;font-weight:600;letter-spacing:normal;fill:rgb(153, 206, 255);}#chatgpt-mermaid-\_r_fj\_ .edgeLabels text{font-size:13px;font-weight:600;letter-spacing:-0.08px;fill:rgb(153, 206, 255);}#chatgpt-mermaid-\_r_fj\_ .node tspan[font-weight="normal"],#chatgpt-mermaid-\_r_fj\_ .edgeLabels tspan[font-weight="normal"]{font-weight:600;}#chatgpt-mermaid-\_r_fj\_ .edgeLabel .label rect{opacity:1;rx:13px;ry:13px;fill:rgb(0, 14, 26);stroke:rgb(26, 62, 95);stroke-width:1px;}#chatgpt-mermaid-\_r_fj\_ .node rect,#chatgpt-mermaid-\_r_fj\_ .node circle,#chatgpt-mermaid-\_r_fj\_ .node ellipse,#chatgpt-mermaid-\_r_fj\_ .node polygon,#chatgpt-mermaid-\_r_fj\_ .node path{fill:rgb(0, 40, 77);stroke:rgba(255, 255, 255, 0.1);stroke-width:1px;}#chatgpt-mermaid-\_r_fj\_ .node rect{rx:16px;ry:16px;}#chatgpt-mermaid-\_r_fj\_ .mermaid-decision .label-container{fill:rgb(0, 14, 26);stroke:rgb(26, 62, 95);stroke-dasharray:2,2;}#chatgpt-mermaid-\_r_fj\_ .edgePaths .flowchart-link{stroke:rgb(175, 175, 175);stroke-width:1px;stroke-linecap:round;stroke-linejoin:round;}#chatgpt-mermaid-\_r_fj\_ .marker{fill:rgb(175, 175, 175);stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_fj\_ :root{--mermaid-font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";}Create Purchase OrderSelect SupplierAdd Products and QuantitiesApprove OrderReceive GoodsVerify Quantity and CostCreate Stock BatchesUpdate Supplier InvoiceRecord Supplier Payment

Features:

- Supplier registration.
- Purchase orders.
- Purchase approval.
- Partial goods receiving.
- Goods Received Notes.
- Purchase invoices.
- Supplier payment records.
- Supplier outstanding balances.
- Supplier returns.
- Purchase price history.
- Supplier product catalogue.
- Supplier comparison.
- Landed cost allocation.

A purchase order must not increase stock until goods are actually received.

## **Module 06 — Customer Management**

- Customer registration.
- Customer groups.
- Contact information.
- Purchase history.
- Customer loyalty accounts.
- Customer credit limits.
- Outstanding balance.
- Credit payment collection.
- Customer statements.
- Customer discounts.
- Customer purchase analysis.

For supermarket operations, customer registration should remain optional for ordinary cash sales.

## **Module 07 — Financial Management**

Critical for business accuracy

[Desktop Accounting Software | Frappe Books](https://images.openai.com/static-rsc-4/CyTLi2XYI78EJw12elr7PN1_3RV4SIIAJrFUxkac_9lWypyJJtGPa3u5T8F2zJgT0T_LztJK3Q4IPFjPvm4bzWPviqw0BTL4IsNxFSdsq8AXm1vw7XO-tqOPG6Ljp2eFsokd9Cs5KPs7GfavUgjeK7Z06fvFpt1TCSn2c9Eejmg?purpose=inline)

[frappe.io](https://frappe.io/books?utm_source=chatgpt.com)

This module should introduce proper financial tracking instead of relying only on sales reports.

### **Financial submodules**

1. Cashbook.
2. Expense management.
3. Cash drawer management.
4. Accounts receivable.
5. Accounts payable.
6. Customer credit collection.
7. Supplier payments.
8. Refunds.
9. Cash reconciliation.
10. Profit and loss.

### **Financial definitions**

| Metric               | Calculation                                        |
| -------------------- | -------------------------------------------------- |
| Revenue              | Completed sales excluding defined reversals        |
| Net sales            | Revenue less discounts and returns                 |
| COGS                 | Actual cost of sold inventory                      |
| Gross profit         | Net sales minus COGS                               |
| Operating expenses   | Recorded business expenses                         |
| Net operating profit | Gross profit minus operating expenses              |
| Cash balance         | Opening cash plus cash inflows minus cash outflows |
| Receivables          | Unpaid customer invoices                           |
| Payables             | Unpaid supplier invoices                           |

Tax treatment must be configurable and based on the applicable accounting rules. Tax collected should not automatically be counted as business revenue.

### **Cash drawer workflow**

\#chatgpt-mermaid-\_r_fo\_{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";font-size:16px;fill:rgb(237, 237, 237);}@keyframes edge-animation-frame{from{stroke-dashoffset:0;}}@keyframes dash{to{stroke-dashoffset:0;}}#chatgpt-mermaid-\_r_fo\_ .edge-animation-slow{stroke-dasharray:9,5!important;stroke-dashoffset:900;animation:dash 50s linear infinite;stroke-linecap:round;}#chatgpt-mermaid-\_r_fo\_ .edge-animation-fast{stroke-dasharray:9,5!important;stroke-dashoffset:900;animation:dash 20s linear infinite;stroke-linecap:round;}#chatgpt-mermaid-\_r_fo\_ .error-icon{fill:rgb(48, 48, 48);}#chatgpt-mermaid-\_r_fo\_ .error-text{fill:rgb(237, 237, 237);stroke:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fo\_ .edge-thickness-normal{stroke-width:1px;}#chatgpt-mermaid-\_r_fo\_ .edge-thickness-thick{stroke-width:3.5px;}#chatgpt-mermaid-\_r_fo\_ .edge-pattern-solid{stroke-dasharray:0;}#chatgpt-mermaid-\_r_fo\_ .edge-thickness-invisible{stroke-width:0;fill:none;}#chatgpt-mermaid-\_r_fo\_ .edge-pattern-dashed{stroke-dasharray:3;}#chatgpt-mermaid-\_r_fo\_ .edge-pattern-dotted{stroke-dasharray:2;}#chatgpt-mermaid-\_r_fo\_ .marker{fill:rgb(175, 175, 175);stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_fo\_ .marker.cross{stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_fo\_ svg{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";font-size:16px;}#chatgpt-mermaid-\_r_fo\_ p{margin:0;}#chatgpt-mermaid-\_r_fo\_ .label{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fo\_ .cluster-label text{fill:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fo\_ .cluster-label span{color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fo\_ .cluster-label span p{background-color:transparent;}#chatgpt-mermaid-\_r_fo\_ .label text,#chatgpt-mermaid-\_r_fo\_ span{fill:rgb(237, 237, 237);color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fo\_ .node rect,#chatgpt-mermaid-\_r_fo\_ .node circle,#chatgpt-mermaid-\_r_fo\_ .node ellipse,#chatgpt-mermaid-\_r_fo\_ .node polygon,#chatgpt-mermaid-\_r_fo\_ .node path{fill:rgb(9, 23, 44);stroke:rgb(31, 78, 148);stroke-width:1px;}#chatgpt-mermaid-\_r_fo\_ .rough-node .label text,#chatgpt-mermaid-\_r_fo\_ .node .label text,#chatgpt-mermaid-\_r_fo\_ .image-shape .label,#chatgpt-mermaid-\_r_fo\_ .icon-shape .label{text-anchor:middle;}#chatgpt-mermaid-\_r_fo\_ .node .katex path{fill:#000;stroke:#000;stroke-width:1px;}#chatgpt-mermaid-\_r_fo\_ .rough-node .label,#chatgpt-mermaid-\_r_fo\_ .node .label,#chatgpt-mermaid-\_r_fo\_ .image-shape .label,#chatgpt-mermaid-\_r_fo\_ .icon-shape .label{text-align:center;}#chatgpt-mermaid-\_r_fo\_ .node.clickable{cursor:pointer;}#chatgpt-mermaid-\_r_fo\_ .root .anchor path{fill:rgb(175, 175, 175)!important;stroke-width:0;stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_fo\_ .arrowheadPath{fill:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_fo\_ .edgePath .path{stroke:rgb(175, 175, 175);stroke-width:1px;}#chatgpt-mermaid-\_r_fo\_ .flowchart-link{stroke:rgb(175, 175, 175);fill:none;}#chatgpt-mermaid-\_r_fo\_ .edgeLabel{background-color:rgb(0, 0, 0);text-align:center;}#chatgpt-mermaid-\_r_fo\_ .edgeLabel p{background-color:rgb(0, 0, 0);}#chatgpt-mermaid-\_r_fo\_ .edgeLabel rect{opacity:0.5;background-color:rgb(0, 0, 0);fill:rgb(0, 0, 0);}#chatgpt-mermaid-\_r_fo\_ .labelBkg{background-color:rgba(0, 0, 0, 0.5);}#chatgpt-mermaid-\_r_fo\_ .cluster rect{fill:rgb(48, 48, 48);stroke:rgba(255, 255, 255, 0.15);stroke-width:1px;}#chatgpt-mermaid-\_r_fo\_ .cluster text{fill:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fo\_ .cluster span{color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fo\_ div.mermaidTooltip{position:absolute;text-align:center;max-width:200px;padding:2px;font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";font-size:12px;background:rgb(48, 48, 48);border:1px solid rgba(255, 255, 255, 0.15);border-radius:2px;pointer-events:none;z-index:100;}#chatgpt-mermaid-\_r_fo\_ .flowchartTitleText{text-anchor:middle;font-size:18px;fill:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_fo\_ rect.text{fill:none;stroke-width:0;}#chatgpt-mermaid-\_r_fo\_ .icon-shape,#chatgpt-mermaid-\_r_fo\_ .image-shape{background-color:rgb(0, 0, 0);text-align:center;}#chatgpt-mermaid-\_r_fo\_ .icon-shape p,#chatgpt-mermaid-\_r_fo\_ .image-shape p{background-color:rgb(0, 0, 0);padding:2px;}#chatgpt-mermaid-\_r_fo\_ .icon-shape .label rect,#chatgpt-mermaid-\_r_fo\_ .image-shape .label rect{opacity:0.5;background-color:rgb(0, 0, 0);fill:rgb(0, 0, 0);}#chatgpt-mermaid-\_r_fo\_ .label-icon{display:inline-block;height:1em;overflow:visible;vertical-align:-0.125em;}#chatgpt-mermaid-\_r_fo\_ .node .label-icon path{fill:currentColor;stroke:revert;stroke-width:revert;}#chatgpt-mermaid-\_r_fo\_ .node .neo-node{stroke:rgb(31, 78, 148);}#chatgpt-mermaid-\_r_fo\_ [data-look="neo"].node rect,#chatgpt-mermaid-\_r_fo\_ [data-look="neo"].cluster rect,#chatgpt-mermaid-\_r_fo\_ [data-look="neo"].node polygon{stroke:url(#chatgpt-mermaid-\_r_fo\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_fo\_ [data-look="neo"].swimlane.cluster rect{filter:none;}#chatgpt-mermaid-\_r_fo\_ [data-look="neo"].node path{stroke:url(#chatgpt-mermaid-\_r_fo\_-gradient);stroke-width:1px;}#chatgpt-mermaid-\_r_fo\_ [data-look="neo"].node .outer-path{filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_fo\_ [data-look="neo"].node .neo-line path{stroke:rgb(31, 78, 148);filter:none;}#chatgpt-mermaid-\_r_fo\_ [data-look="neo"].node circle{stroke:url(#chatgpt-mermaid-\_r_fo\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_fo\_ [data-look="neo"].node circle .state-start{fill:#000000;}#chatgpt-mermaid-\_r_fo\_ [data-look="neo"].icon-shape .icon{fill:url(#chatgpt-mermaid-\_r_fo\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_fo\_ [data-look="neo"].icon-shape .icon-neo path{stroke:url(#chatgpt-mermaid-\_r_fo\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_fo\_ .node text{font-size:14px;font-weight:600;letter-spacing:normal;fill:rgb(153, 206, 255);}#chatgpt-mermaid-\_r_fo\_ .edgeLabels text{font-size:13px;font-weight:600;letter-spacing:-0.08px;fill:rgb(153, 206, 255);}#chatgpt-mermaid-\_r_fo\_ .node tspan[font-weight="normal"],#chatgpt-mermaid-\_r_fo\_ .edgeLabels tspan[font-weight="normal"]{font-weight:600;}#chatgpt-mermaid-\_r_fo\_ .edgeLabel .label rect{opacity:1;rx:13px;ry:13px;fill:rgb(0, 14, 26);stroke:rgb(26, 62, 95);stroke-width:1px;}#chatgpt-mermaid-\_r_fo\_ .node rect,#chatgpt-mermaid-\_r_fo\_ .node circle,#chatgpt-mermaid-\_r_fo\_ .node ellipse,#chatgpt-mermaid-\_r_fo\_ .node polygon,#chatgpt-mermaid-\_r_fo\_ .node path{fill:rgb(0, 40, 77);stroke:rgba(255, 255, 255, 0.1);stroke-width:1px;}#chatgpt-mermaid-\_r_fo\_ .node rect{rx:16px;ry:16px;}#chatgpt-mermaid-\_r_fo\_ .mermaid-decision .label-container{fill:rgb(0, 14, 26);stroke:rgb(26, 62, 95);stroke-dasharray:2,2;}#chatgpt-mermaid-\_r_fo\_ .edgePaths .flowchart-link{stroke:rgb(175, 175, 175);stroke-width:1px;stroke-linecap:round;stroke-linejoin:round;}#chatgpt-mermaid-\_r_fo\_ .marker{fill:rgb(175, 175, 175);stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_fo\_ :root{--mermaid-font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";}Open ShiftEnter Opening CashRecord Sales and CashMovementsClose ShiftCount Physical CashCompare Expected CashRecord VarianceManager Review if Needed

Each shift must have a cashier, opening time, closing time, expected cash, actual cash and variance.

## **Module 08 — Employee & Permissions**

Roles:

- Owner
- Administrator
- Manager
- Cashier
- Inventory Manager
- Accountant

Permission examples:

| Permission              | Cashier | Manager      | Owner |
| ----------------------- | ------- | ------------ | ----- |
| Create sale             | Yes     | Yes          | Yes   |
| Apply standard discount | Yes     | Yes          | Yes   |
| Override price          | No      | Configurable | Yes   |
| View purchase costs     | No      | Yes          | Yes   |
| Record expenses         | No      | Yes          | Yes   |
| Refund sale             | No      | Yes          | Yes   |
| View profit reports     | No      | Configurable | Yes   |
| Manage users            | No      | No           | Yes   |

Use granular permissions rather than hardcoding role names into business logic.

## **Module 09 — Returns & Refunds**

- Original receipt lookup.
- Full and partial returns.
- Return reason.
- Returned quantity validation.
- Item condition.
- Restock or write-off.
- Cash refund.
- Card refund reference.
- Store credit.
- Exchange.
- Manager approval.
- Return history.

Every refund must reference the original sale and payment where applicable.

## **Module 10 — Expenses**

Complete the existing `Expenses` database functionality.

- Expense categories.
- Expense description.
- Amount.
- Payment account.
- Expense date.
- Recurring expenses.
- Notes and attachments.
- Approval.
- Expense reports.
- Profitability impact.

Examples: electricity, rent, transport, salaries, maintenance and miscellaneous expenses.

## **Module 11 — Reports & Analytics**

[softwareadvice.com.au](https://www.softwareadvice.com.au/software/536356/SuperSonic-POS?utm_source=chatgpt.com)

Organize reporting into five categories:

**Sales**

- Daily sales.
- Sales by hour.
- Sales by cashier.
- Sales by payment method.
- Sales by category.
- Sales by product.

**Profit**

- Gross profit.
- Net operating profit.
- Product margins.
- Category profitability.
- Discount impact.

**Inventory**

- Current stock.
- Inventory valuation.
- Stock movement.
- Expiry losses.
- Dead stock.
- Stock turnover.

**Finance**

- Cashbook.
- Expenses.
- Receivables.
- Payables.
- Cash reconciliation.

**Purchasing**

- Purchase history.
- Supplier performance.
- Purchase price changes.
- Supplier outstanding balances.

All reports should support date filtering, printing and export to CSV/Excel/PDF.

## **Module 12 — System Administration**

- Business profile.
- Receipt configuration.
- Currency configuration.
- Tax settings.
- User management.
- Role and permission management.
- Printer settings.
- Barcode scanner configuration.
- Weighing scale integration.
- Customer display configuration.
- Automatic backup.
- Manual backup and restore.
- Database health.
- System logs.
- Audit logs.
- License activation.
- Signed updates.
- System diagnostics.

# **4. Database architecture and schema changes**

This is one of the most important parts of XONIT 2.0.

We should expand the current database without damaging existing transactions, stock history or customer data.

Your existing database already has important foundations including products, sales, batches, stock movements, held carts, audit logs, expenses and backup history.&#x20;

Pasted text.txt



## **4.1 Database design principles**

1. Preserve existing primary keys and foreign-key relationships.
2. Use versioned SQL migrations.
3. Never delete completed financial transactions.
4. Use soft deletion for master records.
5. Use integer minor currency units for money.
6. Use integer milli-units for quantities.
7. Use SQLite transactions for financial and inventory workflows.
8. Add indexes for high-frequency searches.
9. Enforce unique constraints for identifiers.
10. Keep an audit trail for sensitive operations.

## **4.2 Proposed database modules**

## **Proposed database organization**

**01 · Core**

Products · Categories · Barcodes · Units · TaxRates

**02 · Sales**

Sales · SaleItems · Payments · HeldCarts · SaleVoids

**03 · Inventory**

StockBatches · StockMovements · StockCounts · StockTransfers

**04 · Purchasing**

Suppliers · PurchaseOrders · PurchaseItems · GoodsReceipts

**05 · Customers**

Customers · CustomerAccounts · CustomerLedger · LoyaltyTransactions

**06 · Finance**

Expenses · CashSessions · CashMovements · FinancialAccounts

**07 · Staff**

Employees · Roles · Permissions · RolePermissions

**08 · Returns**

SalesReturns · SalesReturnItems · Refunds

**09 · System**

AuditLogs · Settings · BackupHistory · SchemaMigrations

Logical grouping, not necessarily separate SQLite databases.

## **4.3 New and extended tables**

The following is the proposed migration scope. Existing tables should be extended where possible instead of duplicated.

| Table               | Purpose                      | Status                 |
| ------------------- | ---------------------------- | ---------------------- |
| Products            | Product master               | Extend                 |
| ProductBarcodes     | Multiple barcodes            | Existing functionality |
| Categories          | Product categories           | Extend                 |
| Sales               | Sale headers                 | Existing               |
| SaleItems           | Sale line snapshots          | Existing equivalent    |
| Payments            | Payment records              | Existing               |
| StockBatches        | Batch inventory              | Existing equivalent    |
| StockMovements      | Stock ledger                 | Existing               |
| Suppliers           | Supplier master              | Existing               |
| PurchaseOrders      | Purchase orders              | Existing               |
| Expenses            | Business expenses            | Extend UI/schema       |
| Customers           | Customer records             | Verify/extend          |
| CustomerAccounts    | Credit accounts              | New                    |
| CustomerLedger      | Customer financial movements | New                    |
| GoodsReceipts       | Goods receiving              | New                    |
| GoodsReceiptItems   | Received quantities          | New                    |
| CashSessions        | Cashier shifts               | New                    |
| CashMovements       | Cash drawer activity         | New                    |
| FinancialAccounts   | Cash/bank accounts           | New                    |
| Employees           | Employee records             | New or extend users    |
| Roles               | User roles                   | New                    |
| Permissions         | Individual permissions       | New                    |
| RolePermissions     | Role mapping                 | New                    |
| SalesReturns        | Return headers               | New or extend returns  |
| SalesReturnItems    | Return line items            | New                    |
| Refunds             | Refund transactions          | New                    |
| StockCounts         | Physical inventory counts    | New                    |
| StockCountItems     | Counted products             | New                    |
| StockTransfers      | Transfer headers             | New                    |
| StockTransferItems  | Transfer details             | New                    |
| LoyaltyAccounts     | Customer points              | New                    |
| LoyaltyTransactions | Points history               | New                    |
| ProductPriceHistory | Price changes                | New                    |
| Promotions          | Promotion definitions        | New                    |
| PromotionRules      | Promotion conditions         | New                    |
| PromotionProducts   | Promotion products           | New                    |

Important: Some existing table names and structures may differ from the logical names above. The implementation must reuse the actual tables and columns in `001_initial_schema.sql`, not blindly create duplicate tables.

## **4.4 Important database relationships**

\#chatgpt-mermaid-\_r_gs\_{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";font-size:16px;fill:rgb(237, 237, 237);}@keyframes edge-animation-frame{from{stroke-dashoffset:0;}}@keyframes dash{to{stroke-dashoffset:0;}}#chatgpt-mermaid-\_r_gs\_ .edge-animation-slow{stroke-dasharray:9,5!important;stroke-dashoffset:900;animation:dash 50s linear infinite;stroke-linecap:round;}#chatgpt-mermaid-\_r_gs\_ .edge-animation-fast{stroke-dasharray:9,5!important;stroke-dashoffset:900;animation:dash 20s linear infinite;stroke-linecap:round;}#chatgpt-mermaid-\_r_gs\_ .error-icon{fill:rgb(48, 48, 48);}#chatgpt-mermaid-\_r_gs\_ .error-text{fill:rgb(237, 237, 237);stroke:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_gs\_ .edge-thickness-normal{stroke-width:1px;}#chatgpt-mermaid-\_r_gs\_ .edge-thickness-thick{stroke-width:3.5px;}#chatgpt-mermaid-\_r_gs\_ .edge-pattern-solid{stroke-dasharray:0;}#chatgpt-mermaid-\_r_gs\_ .edge-thickness-invisible{stroke-width:0;fill:none;}#chatgpt-mermaid-\_r_gs\_ .edge-pattern-dashed{stroke-dasharray:3;}#chatgpt-mermaid-\_r_gs\_ .edge-pattern-dotted{stroke-dasharray:2;}#chatgpt-mermaid-\_r_gs\_ .marker{fill:rgb(175, 175, 175);stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_gs\_ .marker.cross{stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_gs\_ svg{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";font-size:16px;}#chatgpt-mermaid-\_r_gs\_ p{margin:0;}#chatgpt-mermaid-\_r_gs\_ .entityBox{fill:rgb(9, 23, 44);stroke:rgb(31, 78, 148);}#chatgpt-mermaid-\_r_gs\_ .relationshipLabelBox{fill:rgb(48, 48, 48);opacity:0.7;background-color:rgb(48, 48, 48);}#chatgpt-mermaid-\_r_gs\_ .relationshipLabelBox rect{opacity:0.5;}#chatgpt-mermaid-\_r_gs\_ .labelBkg{background-color:rgba(48, 48, 48, 0.5);}#chatgpt-mermaid-\_r_gs\_ .edgeLabel{background-color:rgb(0, 0, 0);}#chatgpt-mermaid-\_r_gs\_ .edgeLabel .label rect{fill:rgb(0, 0, 0);}#chatgpt-mermaid-\_r_gs\_ .edgeLabel .label text{fill:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_gs\_ .edgeLabel .label{fill:rgb(31, 78, 148);font-size:14px;}#chatgpt-mermaid-\_r_gs\_ .label{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_gs\_ .edge-pattern-dashed{stroke-dasharray:8,8;}#chatgpt-mermaid-\_r_gs\_ .node rect,#chatgpt-mermaid-\_r_gs\_ .node circle,#chatgpt-mermaid-\_r_gs\_ .node ellipse,#chatgpt-mermaid-\_r_gs\_ .node polygon{fill:rgb(9, 23, 44);stroke:rgb(31, 78, 148);stroke-width:1px;}#chatgpt-mermaid-\_r_gs\_ .relationshipLine{stroke:rgb(175, 175, 175);stroke-width:1px;fill:none;}#chatgpt-mermaid-\_r_gs\_ .marker{fill:none!important;stroke:rgb(175, 175, 175)!important;stroke-width:1;}#chatgpt-mermaid-\_r_gs\_ [data-look=neo].labelBkg{background-color:rgba(48, 48, 48, 0.5);}#chatgpt-mermaid-\_r_gs\_ .node .neo-node{stroke:rgb(31, 78, 148);}#chatgpt-mermaid-\_r_gs\_ [data-look="neo"].node rect,#chatgpt-mermaid-\_r_gs\_ [data-look="neo"].cluster rect,#chatgpt-mermaid-\_r_gs\_ [data-look="neo"].node polygon{stroke:url(#chatgpt-mermaid-\_r_gs\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_gs\_ [data-look="neo"].swimlane.cluster rect{filter:none;}#chatgpt-mermaid-\_r_gs\_ [data-look="neo"].node path{stroke:url(#chatgpt-mermaid-\_r_gs\_-gradient);stroke-width:1px;}#chatgpt-mermaid-\_r_gs\_ [data-look="neo"].node .outer-path{filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_gs\_ [data-look="neo"].node .neo-line path{stroke:rgb(31, 78, 148);filter:none;}#chatgpt-mermaid-\_r_gs\_ [data-look="neo"].node circle{stroke:url(#chatgpt-mermaid-\_r_gs\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_gs\_ [data-look="neo"].node circle .state-start{fill:#000000;}#chatgpt-mermaid-\_r_gs\_ [data-look="neo"].icon-shape .icon{fill:url(#chatgpt-mermaid-\_r_gs\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_gs\_ [data-look="neo"].icon-shape .icon-neo path{stroke:url(#chatgpt-mermaid-\_r_gs\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_gs\_ :root{--mermaid-font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";}CUSTOMERSSALESSALE_ITEMSPAYMENTSPRODUCTSSTOCK_BATCHESSTOCK_MOVEMENTSSUPPLIERSPURCHASE_ORDERSGOODS_RECEIPTSGOODS_RECEIPT_ITEMSCUSTOMER_LEDGERCASH_SESSIONSCASH_MOVEMENTSSALES_RETURNSSALES_RETURN_ITEMSmakescontainsreceivessold_asstored_ingeneratesreceives_ordersreceived_ascontainshasrecordsmay_havecontains

## **4.5 Critical financial database rules**

This is where I want extra attention.

**Customer credit**

A credit sale must create:

- Completed sale.
- Stock deduction.
- Payment records for any amount paid.
- Outstanding customer ledger entry.

A subsequent payment must reduce the outstanding balance without modifying the original sale.

**Supplier credit**

Receiving stock and paying suppliers must be separate workflows.

- Goods receipt increases inventory.
- Supplier invoice creates a payable.
- Supplier payment reduces the payable.
- Purchase returns adjust the payable and inventory appropriately.

**Cash drawer**

Cash drawer movements must be distinguishable from general accounting transactions.

For example, card revenue should not increase physical drawer cash.

**Returns**

A returned item must be connected to its original sale line and the returned quantity must not exceed the remaining returnable quantity.

## **4.6 Migration plan**

Use sequential migrations:

| Migration | Scope                                |
| --------- | ------------------------------------ |
| 002       | Employee roles and permissions       |
| 003       | Financial accounts and cash sessions |
| 004       | Customer credit and customer ledger  |
| 005       | Goods receipts and supplier invoices |
| 006       | Expense workflow enhancements        |
| 007       | Sales returns and refund extensions  |
| 008       | Stock counting and transfers         |
| 009       | Product price history and pricing    |
| 010       | Loyalty and promotions               |
| 011       | Reporting indexes and optimizations  |

Each migration must be transactional where SQLite supports the operations, safely repeatable through the migration runner, and tested against a copy of a real existing database.

# **5. Application architecture improvements**

I recommend retaining the six projects and introducing additional service boundaries.

## **5.1 Proposed Application services**

```plaintext

RetailPOS.Application
│
├── Services
│   ├── AuthService
│   ├── ProductService
│   ├── CartService
│   ├── CheckoutService
│   ├── InventoryService
│   ├── CustomerService
│   ├── SupplierService
│   ├── PurchasingService
│   ├── GoodsReceiptService
│   ├── PaymentService
│   ├── ExpenseService
│   ├── CashSessionService
│   ├── CustomerCreditService
│   ├── SupplierPaymentService
│   ├── SalesReturnService
│   ├── StockCountService
│   ├── PromotionService
│   └── ReportingService
│
├── Authorization
│   ├── PermissionService
│   └── ApprovalService
│
├── Validators
├── DTOs
└── Exceptions

```

Each service should own its business rules. Forms must not execute business calculations or directly manipulate stock quantities.

## **5.2 Repository improvements**

Add repositories based on business boundaries:

- ICustomerRepository
- ISupplierRepository
- IPurchasingRepository
- IGoodsReceiptRepository
- IFinanceRepository
- ICashSessionRepository
- IEmployeeRepository
- IRoleRepository
- IPermissionRepository
- IReturnsRepository
- IStockCountRepository
- IStockTransferRepository
- IPromotionRepository

Avoid a generic repository abstraction that hides important transaction boundaries.

## **5.3 Transaction management**

Use explicit application-level transaction workflows.

Example: Checkout.

\#chatgpt-mermaid-\_r_h7\_{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";font-size:16px;fill:rgb(237, 237, 237);}@keyframes edge-animation-frame{from{stroke-dashoffset:0;}}@keyframes dash{to{stroke-dashoffset:0;}}#chatgpt-mermaid-\_r_h7\_ .edge-animation-slow{stroke-dasharray:9,5!important;stroke-dashoffset:900;animation:dash 50s linear infinite;stroke-linecap:round;}#chatgpt-mermaid-\_r_h7\_ .edge-animation-fast{stroke-dasharray:9,5!important;stroke-dashoffset:900;animation:dash 20s linear infinite;stroke-linecap:round;}#chatgpt-mermaid-\_r_h7\_ .error-icon{fill:rgb(48, 48, 48);}#chatgpt-mermaid-\_r_h7\_ .error-text{fill:rgb(237, 237, 237);stroke:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_h7\_ .edge-thickness-normal{stroke-width:1px;}#chatgpt-mermaid-\_r_h7\_ .edge-thickness-thick{stroke-width:3.5px;}#chatgpt-mermaid-\_r_h7\_ .edge-pattern-solid{stroke-dasharray:0;}#chatgpt-mermaid-\_r_h7\_ .edge-thickness-invisible{stroke-width:0;fill:none;}#chatgpt-mermaid-\_r_h7\_ .edge-pattern-dashed{stroke-dasharray:3;}#chatgpt-mermaid-\_r_h7\_ .edge-pattern-dotted{stroke-dasharray:2;}#chatgpt-mermaid-\_r_h7\_ .marker{fill:rgb(175, 175, 175);stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_h7\_ .marker.cross{stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_h7\_ svg{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";font-size:16px;}#chatgpt-mermaid-\_r_h7\_ p{margin:0;}#chatgpt-mermaid-\_r_h7\_ .label{font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_h7\_ .cluster-label text{fill:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_h7\_ .cluster-label span{color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_h7\_ .cluster-label span p{background-color:transparent;}#chatgpt-mermaid-\_r_h7\_ .label text,#chatgpt-mermaid-\_r_h7\_ span{fill:rgb(237, 237, 237);color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_h7\_ .node rect,#chatgpt-mermaid-\_r_h7\_ .node circle,#chatgpt-mermaid-\_r_h7\_ .node ellipse,#chatgpt-mermaid-\_r_h7\_ .node polygon,#chatgpt-mermaid-\_r_h7\_ .node path{fill:rgb(9, 23, 44);stroke:rgb(31, 78, 148);stroke-width:1px;}#chatgpt-mermaid-\_r_h7\_ .rough-node .label text,#chatgpt-mermaid-\_r_h7\_ .node .label text,#chatgpt-mermaid-\_r_h7\_ .image-shape .label,#chatgpt-mermaid-\_r_h7\_ .icon-shape .label{text-anchor:middle;}#chatgpt-mermaid-\_r_h7\_ .node .katex path{fill:#000;stroke:#000;stroke-width:1px;}#chatgpt-mermaid-\_r_h7\_ .rough-node .label,#chatgpt-mermaid-\_r_h7\_ .node .label,#chatgpt-mermaid-\_r_h7\_ .image-shape .label,#chatgpt-mermaid-\_r_h7\_ .icon-shape .label{text-align:center;}#chatgpt-mermaid-\_r_h7\_ .node.clickable{cursor:pointer;}#chatgpt-mermaid-\_r_h7\_ .root .anchor path{fill:rgb(175, 175, 175)!important;stroke-width:0;stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_h7\_ .arrowheadPath{fill:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_h7\_ .edgePath .path{stroke:rgb(175, 175, 175);stroke-width:1px;}#chatgpt-mermaid-\_r_h7\_ .flowchart-link{stroke:rgb(175, 175, 175);fill:none;}#chatgpt-mermaid-\_r_h7\_ .edgeLabel{background-color:rgb(0, 0, 0);text-align:center;}#chatgpt-mermaid-\_r_h7\_ .edgeLabel p{background-color:rgb(0, 0, 0);}#chatgpt-mermaid-\_r_h7\_ .edgeLabel rect{opacity:0.5;background-color:rgb(0, 0, 0);fill:rgb(0, 0, 0);}#chatgpt-mermaid-\_r_h7\_ .labelBkg{background-color:rgba(0, 0, 0, 0.5);}#chatgpt-mermaid-\_r_h7\_ .cluster rect{fill:rgb(48, 48, 48);stroke:rgba(255, 255, 255, 0.15);stroke-width:1px;}#chatgpt-mermaid-\_r_h7\_ .cluster text{fill:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_h7\_ .cluster span{color:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_h7\_ div.mermaidTooltip{position:absolute;text-align:center;max-width:200px;padding:2px;font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";font-size:12px;background:rgb(48, 48, 48);border:1px solid rgba(255, 255, 255, 0.15);border-radius:2px;pointer-events:none;z-index:100;}#chatgpt-mermaid-\_r_h7\_ .flowchartTitleText{text-anchor:middle;font-size:18px;fill:rgb(237, 237, 237);}#chatgpt-mermaid-\_r_h7\_ rect.text{fill:none;stroke-width:0;}#chatgpt-mermaid-\_r_h7\_ .icon-shape,#chatgpt-mermaid-\_r_h7\_ .image-shape{background-color:rgb(0, 0, 0);text-align:center;}#chatgpt-mermaid-\_r_h7\_ .icon-shape p,#chatgpt-mermaid-\_r_h7\_ .image-shape p{background-color:rgb(0, 0, 0);padding:2px;}#chatgpt-mermaid-\_r_h7\_ .icon-shape .label rect,#chatgpt-mermaid-\_r_h7\_ .image-shape .label rect{opacity:0.5;background-color:rgb(0, 0, 0);fill:rgb(0, 0, 0);}#chatgpt-mermaid-\_r_h7\_ .label-icon{display:inline-block;height:1em;overflow:visible;vertical-align:-0.125em;}#chatgpt-mermaid-\_r_h7\_ .node .label-icon path{fill:currentColor;stroke:revert;stroke-width:revert;}#chatgpt-mermaid-\_r_h7\_ .node .neo-node{stroke:rgb(31, 78, 148);}#chatgpt-mermaid-\_r_h7\_ [data-look="neo"].node rect,#chatgpt-mermaid-\_r_h7\_ [data-look="neo"].cluster rect,#chatgpt-mermaid-\_r_h7\_ [data-look="neo"].node polygon{stroke:url(#chatgpt-mermaid-\_r_h7\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_h7\_ [data-look="neo"].swimlane.cluster rect{filter:none;}#chatgpt-mermaid-\_r_h7\_ [data-look="neo"].node path{stroke:url(#chatgpt-mermaid-\_r_h7\_-gradient);stroke-width:1px;}#chatgpt-mermaid-\_r_h7\_ [data-look="neo"].node .outer-path{filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_h7\_ [data-look="neo"].node .neo-line path{stroke:rgb(31, 78, 148);filter:none;}#chatgpt-mermaid-\_r_h7\_ [data-look="neo"].node circle{stroke:url(#chatgpt-mermaid-\_r_h7\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_h7\_ [data-look="neo"].node circle .state-start{fill:#000000;}#chatgpt-mermaid-\_r_h7\_ [data-look="neo"].icon-shape .icon{fill:url(#chatgpt-mermaid-\_r_h7\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_h7\_ [data-look="neo"].icon-shape .icon-neo path{stroke:url(#chatgpt-mermaid-\_r_h7\_-gradient);filter:drop-shadow( 1px 2px 2px rgba(185,185,185,1));}#chatgpt-mermaid-\_r_h7\_ .node text{font-size:14px;font-weight:600;letter-spacing:normal;fill:rgb(153, 206, 255);}#chatgpt-mermaid-\_r_h7\_ .edgeLabels text{font-size:13px;font-weight:600;letter-spacing:-0.08px;fill:rgb(153, 206, 255);}#chatgpt-mermaid-\_r_h7\_ .node tspan[font-weight="normal"],#chatgpt-mermaid-\_r_h7\_ .edgeLabels tspan[font-weight="normal"]{font-weight:600;}#chatgpt-mermaid-\_r_h7\_ .edgeLabel .label rect{opacity:1;rx:13px;ry:13px;fill:rgb(0, 14, 26);stroke:rgb(26, 62, 95);stroke-width:1px;}#chatgpt-mermaid-\_r_h7\_ .node rect,#chatgpt-mermaid-\_r_h7\_ .node circle,#chatgpt-mermaid-\_r_h7\_ .node ellipse,#chatgpt-mermaid-\_r_h7\_ .node polygon,#chatgpt-mermaid-\_r_h7\_ .node path{fill:rgb(0, 40, 77);stroke:rgba(255, 255, 255, 0.1);stroke-width:1px;}#chatgpt-mermaid-\_r_h7\_ .node rect{rx:16px;ry:16px;}#chatgpt-mermaid-\_r_h7\_ .mermaid-decision .label-container{fill:rgb(0, 14, 26);stroke:rgb(26, 62, 95);stroke-dasharray:2,2;}#chatgpt-mermaid-\_r_h7\_ .edgePaths .flowchart-link{stroke:rgb(175, 175, 175);stroke-width:1px;stroke-linecap:round;stroke-linejoin:round;}#chatgpt-mermaid-\_r_h7\_ .marker{fill:rgb(175, 175, 175);stroke:rgb(175, 175, 175);}#chatgpt-mermaid-\_r_h7\_ :root{--mermaid-font-family:-apple-system-body,ui-sans-serif,-apple-system,system-ui,"Segoe UI",Helvetica,"Apple Color Emoji",Arial,sans-serif,"Segoe UI Emoji","Segoe UI Symbol";}Checkout RequestValidate CartValidate Permissions and PricesBegin SQLite TransactionCreate Sale HeaderCreate Sale ItemsAllocate FEFO BatchesCreate Stock MovementsCreate PaymentsCommit TransactionPrint ReceiptDisplay Success

If any step before commit fails, rollback the entire operation.

Receipt printing happens after commit and should have retry/reprint support.

## **5.4 Performance architecture**

Because XONIT targets older Windows hardware:

- Use asynchronous database calls where appropriate.
- Use pagination for large product lists.
- Use indexed search rather than loading every product.
- Avoid unnecessary DataGridView row recreation.
- Cache small, stable reference datasets.
- Use parameterized SQL.
- Keep database transactions short.
- Use WAL mode with an appropriate busy timeout.
- Avoid unnecessary background polling.
- Profile memory and CPU usage on low-spec machines.

One important point: don't put every operation into a background task. UI updates must be marshalled safely back to the WinForms UI thread.

# **6. Modern UI/UX specification**

## **6.1 Visual identity**

**XONIT Design System**

Proposed

Primary#171717

Accent#2563EB

Success#16A34A

Danger#DC2626

**Typography**

- Segoe UI / Segoe UI Variable
- Clear heading hierarchy
- Tabular numbers for currency and quantities\
  **Interface**
- Neutral light background
- Consistent cards
- Compact data tables
- Clear status indicators
- Subtle borders and shadows
- Consistent icon system

## **6.2 Main navigation**

Recommended sidebar:

1. Dashboard
2. Point of Sale
3. Products
4. Inventory
5. Purchasing
6. Customers
7. Suppliers
8. Finance
9. Employees
10. Reports
11. Settings
12. Administration

The sidebar should support compact and expanded modes.

## **6.3 Reusable UI components**

Build these once and reuse throughout the application:

- AppSidebar
- AppHeader
- PageHeader
- KPIStatCard
- SearchInput
- FilterBar
- DataGrid
- StatusBadge
- PrimaryButton
- SecondaryButton
- ConfirmationDialog
- ProductPicker
- CustomerPicker
- MoneyInput
- QuantityInput
- DateRangePicker
- PaginationControl
- ToastNotification
- LoadingIndicator
- EmptyState
- ErrorState

## **6.4 Interaction rules**

- Search fields should receive focus when screens open where appropriate.
- Enter should select or confirm.
- Escape should close dialogs without losing committed data.
- Dangerous actions require explicit confirmation.
- Validation should appear near the relevant field.
- Save buttons should prevent duplicate submissions.
- Long-running tasks should show progress.
- Tables should remember useful filters and sorting.
- Users should not lose unsaved work accidentally.

## **6.5 POS-specific UI**

The POS screen should be optimized separately from normal administration screens.

- Persistent barcode input.
- Always-visible cart.
- Clearly displayed total.
- Large checkout action.
- Quick product access.
- Minimal animations.
- Immediate scan feedback.
- Large touch-friendly buttons where appropriate.

Do not overload the POS screen with dashboard analytics.

# **7. Development roadmap and milestones**

My recommendation is to develop XONIT 2.0 through eight controlled milestones.

The development sequence is deliberately balanced: core reliability, POS speed, financial management, inventory and then advanced features.

# **XONIT POS 2.0 Roadmap**

Recommended sequence, not fixed calendar deadlines.

1. **Milestone 0 — Project audit and stabilization**

   Start here
   - Review all existing source files.
   - Verify existing database schema.
   - Run all existing tests.
   - Fix known defects.
   - Verify current checkout and FEFO behavior.
   - Complete pending license activation.
   - Validate existing backup and updater.
   - Establish baseline performance.\
     **Deliverable:** Stable XONIT 1.x baseline.
2. **Milestone 1 — Modern UI foundation**
   - New application design system.
   - Sidebar and header redesign.
   - Dashboard redesign.
   - Reusable components.
   - Global notifications.
   - Loading and error states.
   - Keyboard navigation improvements.\
     **Deliverable:** Consistent modern desktop experience.
3. **Milestone 2 — Advanced POS**
   - Checkout redesign.
   - Quick Sale Mode.
   - Multiple held carts.
   - Customer selection.
   - Advanced payments.
   - Credit sales.
   - Receipt automation.
   - Cashier-specific workflows.\
     **Deliverable:** Fast and reliable supermarket checkout.
4. **Milestone 3 — Inventory and purchasing**
   - Goods receiving.
   - Purchase invoices.
   - Stock counting.
   - Stock adjustments.
   - Supplier payments.
   - Stock transfers.
   - Automated reorder suggestions.\
     **Deliverable:** Complete inventory and procurement management.
5. **Milestone 4 — Financial management**
   - Cash sessions.
   - Cashbook.
   - Expense management.
   - Customer credit.
   - Supplier payables.
   - Reconciliation.
   - Profit and loss.\
     **Deliverable:** Accurate financial management.
6. **Milestone 5 — Customers and employees**
   - Customer CRM.
   - Loyalty accounts.
   - Employee management.
   - Role-based access.
   - Manager approvals.
   - Returns and exchanges.\
     **Deliverable:** Complete operational management.
7. **Milestone 6 — Analytics and advanced retail**
   - Business intelligence.
   - Advanced reporting.
   - Promotions.
   - Wholesale pricing.
   - Product bundles.
   - Dead stock analytics.
   - Price history.\
     **Deliverable:** Advanced retail management.
8. **Milestone 7 — Production readiness**
   - Legacy PC testing.
   - Database stress testing.
   - Recovery testing.
   - Hardware testing.
   - Installer refinement.
   - Update verification.
   - Documentation.\
     **Deliverable:** Production-ready XONIT POS 2.0.

## **7.1 Priority classification**

| Priority | Meaning     | Examples                                         |
| -------- | ----------- | ------------------------------------------------ |
| P0       | Essential   | Checkout, stock accuracy, backups, cash sessions |
| P1       | Important   | CRM, purchasing, expenses, advanced reports      |
| P2       | Enhancement | Loyalty, promotions, bundles                     |
| P3       | Future      | Advanced automation and optional integrations    |

Do not delay P0 functionality to work on attractive P2 features.

# **8. Testing and quality assurance**

XONIT needs more than tests that verify whether buttons work.

We need to verify that the supermarket's money and stock are correct.

### **Required test categories**

| Test category | Important scenarios             |
| ------------- | ------------------------------- |
| POS           | Scan, discount, checkout        |
| Payments      | Cash, card, split, credit       |
| Inventory     | FEFO, expiry, returns           |
| Purchasing    | Partial delivery, invoice       |
| Finance       | Cash reconciliation, expenses   |
| Security      | Unauthorized operations         |
| Database      | Migration and rollback          |
| Backup        | Backup during active operations |
| Recovery      | Unexpected application shutdown |
| Performance   | 50,000+ products                |
| Hardware      | Printer, scanner, scale         |

### **Critical scenarios**

These should be automated integration tests:

1. Two cashiers attempt to sell the last unit simultaneously.
2. A checkout request is submitted twice.
3. The application crashes during checkout.
4. A printer disconnects after a completed sale.
5. A customer returns part of an earlier purchase.
6. A supplier delivers fewer products than ordered.
7. A customer makes a partial credit payment.
8. Cashier closes a shift with a cash discrepancy.
9. Database backup runs while sales are being processed.
10. Application upgrades an existing production database.

**Acceptance rule:** No release should be considered successful if it creates incorrect stock quantities, duplicate financial transactions or unrecoverable data.

# **9. Definition of done — XONIT 2.0**

The product is ready when these conditions are satisfied.

**Release acceptance checklist**

# **0/15**

Existing customer data and transaction history preserved during upgrades

All checkout payment methods work correctly

Stock movements are fully traceable

FEFO allocation and expiry protection work correctly

Purchase and goods receiving workflows are complete

Cashier shifts and cash reconciliation work correctly

Customer credit and supplier payables are accurate

Expenses and profit reports are complete

Role-based access and audit logging work

Automatic backup and restore are verified

Receipt printing and hardware workflows tested

Modern UI works on different monitor sizes

50,000+ product benchmark passes

Installer and signed updater pass production tests

Application operates without an internet connection

Reset checklist

# **10. Important implementation decisions**

Before handing tasks to a coding agent, I would establish these rules:

**Rule 1 — No unnecessary rewrites.**

Preserve working existing functionality. Refactor only when there is a clear technical reason.

**Rule 2 — Database-first development for business modules.**

Define schema, constraints, migrations and transaction behavior before building screens.

**Rule 3 — No direct database access from WinForms controls.**

Forms call application services. Application services coordinate business operations and repositories.

**Rule 4 — Every financial operation must be auditable.**

Never silently change historical sales, purchase costs, payments or refunds.

**Rule 5 — Every release must be backward compatible with existing installations or provide a tested migration path.**

**Rule 6 — No cloud dependency for essential operations.**

Licensing, checkout, stock management, reporting and backups must work offline.

**Rule 7 — Test on actual low-spec hardware.**

Your target environment includes older Core i3 computers, HDDs and 4 GB RAM. Do not optimize exclusively for modern development PCs.

# **11. First implementation assignment**

I would not give a coding agent the entire specification and ask it to implement everything in one go.

Start with a controlled project audit.

# XONIT POS 2.0 — Implementation Task 001

## Task: Existing Project Audit & Modernization Preparation

### Objective

Analyze the complete existing XONIT Retail POS source code and prepare it for the version 2.0 development program.

### Technology constraints

- .NET 8
- Windows Forms
- SQLite
- Dapper
- Serilog
- xUnit
- Existing six-project solution architecture

Do not migrate to another UI framework or database.

### Instructions

**1. Source code audit**

- Inspect all six projects.
- Identify existing services, repositories, forms and interfaces.
- Identify duplicate or unnecessary code.
- Identify incomplete workflows.
- Identify potential performance bottlenecks.
- Identify architectural weaknesses.

**2. Database audit**

- Fully inspect `001_initial_schema.sql`.
- Map every existing table, column, index and relationship.
- Identify existing tables that can support the proposed modules.
- Identify missing entities.
- Identify potential financial integrity issues.
- Do not create duplicate tables for existing functionality.

**3. Existing functionality verification**

- Authentication.
- POS checkout.
- Held carts.
- Payments.
- FEFO stock allocation.
- Product management.
- Purchase orders.
- Customer returns.
- Supplier returns.
- Reports.
- Backup and restore.
- License verification.
- Receipt printing.

Classify each as:

- Fully implemented and tested.
- Implemented but incomplete.
- Partially wired.
- Not implemented.
- Requires testing.

**4. Testing**

- Build the complete solution.
- Run all existing unit and integration tests.
- Run existing performance benchmarks.
- Identify failing tests.
- Establish baseline memory and CPU usage where possible.

**5. Modernization preparation**\
Prepare:

- Existing architecture diagram.
- Actual database ER diagram.
- Existing feature inventory.
- Technical debt report.
- Proposed migration sequence.
- Proposed service and repository additions.
- Risk assessment.
- Implementation dependency map.

### Strict restrictions

- Do not delete existing data.
- Do not rewrite working modules.
- Do not change database schema in this assignment.
- Do not remove existing functionality.
- Do not introduce unnecessary dependencies.
- Do not claim that an untested feature works.

### Deliverables

1. `XONIT_V2_PROJECT_AUDIT.md`
2. `XONIT_V2_DATABASE_AUDIT.md`
3. `XONIT_V2_ARCHITECTURE.md`
4. `XONIT_V2_IMPLEMENTATION_PLAN.md`
5. List of identified bugs and incomplete features.

### Completion criteria

The audit must be based on the actual source code and existing database schema. Clearly distinguish verified implementation from planned functionality.

Stop after delivering the audit. Wait for approval before implementing Milestone 1.

# **12. Final recommendation**

I would build XONIT around five major business capabilities:

**Sell**

Fast POS and payment processing.

**Control**

Stock, purchasing and suppliers.

**Manage**

Cash, expenses and accounting.

**Operate**

Customers, employees and permissions.

**Understand**

Analytics, profitability and business intelligence.

**My strongest recommendation:** Make the modern POS experience and financial/inventory accuracy the foundation of XONIT 2.0. Those are the two things that will make the software genuinely valuable to supermarket owners.

One final technical note: the supplied project overview gives us a good architectural baseline, but it is not a substitute for examining the actual C# source and complete SQL migration before implementing schema changes. The first assignment deliberately addresses that gap.

The next practical step is to execute **Implementation Task 001** against your actual project, then use the verified audit to finalize the migration scripts and development tasks.
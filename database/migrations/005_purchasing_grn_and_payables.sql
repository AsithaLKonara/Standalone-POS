-- XONIT POS 2.0 — Migration 005: Purchase Order Lifecycle, Partial GRN, Supplier Invoices & Payments
-- Extends existing Purchases & PurchaseItems tables without losing V1 history.

ALTER TABLE Purchases ADD COLUMN Status INTEGER NOT NULL DEFAULT 4; -- 1=Draft, 2=Approved, 3=PartiallyReceived, 4=Received, 5=Cancelled (V1 rows were received immediately)
ALTER TABLE Purchases ADD COLUMN ApprovedByUserId INTEGER NULL REFERENCES Users(UserId);
ALTER TABLE Purchases ADD COLUMN ApprovedAtUtc TEXT NULL;
ALTER TABLE Purchases ADD COLUMN SupplierInvoiceNumber TEXT NULL;
ALTER TABLE Purchases ADD COLUMN DueDate TEXT NULL;
ALTER TABLE Purchases ADD COLUMN PaidAmountMinor INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Purchases ADD COLUMN PaymentStatus INTEGER NOT NULL DEFAULT 1; -- 1=Unpaid, 2=Partial, 3=Paid
ALTER TABLE Purchases ADD COLUMN UpdatedAtUtc TEXT NULL;

ALTER TABLE PurchaseItems ADD COLUMN ReceivedQuantityMilli INTEGER NOT NULL DEFAULT 0;
CREATE INDEX IF NOT EXISTS idx_purchaseitems_purchase ON PurchaseItems(PurchaseId);

-- Legacy V1 rows already increased stock on creation
UPDATE PurchaseItems SET ReceivedQuantityMilli = QuantityMilli WHERE ReceivedQuantityMilli = 0;

CREATE TABLE IF NOT EXISTS GoodsReceipts (
    GoodsReceiptId INTEGER PRIMARY KEY AUTOINCREMENT,
    GrnNumber TEXT NOT NULL UNIQUE,
    PurchaseId INTEGER NOT NULL,
    SupplierId INTEGER NULL,
    SupplierInvoiceNumber TEXT NULL,
    ReceivedDateUtc TEXT NOT NULL,
    TotalCostMinor INTEGER NOT NULL DEFAULT 0,
    ReceivedByUserId INTEGER NULL,
    Notes TEXT NULL,
    FOREIGN KEY (PurchaseId) REFERENCES Purchases(PurchaseId),
    FOREIGN KEY (SupplierId) REFERENCES Suppliers(SupplierId),
    FOREIGN KEY (ReceivedByUserId) REFERENCES Users(UserId)
);

CREATE TABLE IF NOT EXISTS GoodsReceiptItems (
    GoodsReceiptItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    GoodsReceiptId INTEGER NOT NULL,
    PurchaseItemId INTEGER NULL,
    ProductId INTEGER NOT NULL,
    BatchId INTEGER NULL,
    ReceivedQuantityMilli INTEGER NOT NULL,
    UnitCostMinor INTEGER NOT NULL,
    TotalCostMinor INTEGER NOT NULL,
    BatchNumber TEXT NULL,
    ExpiryDate TEXT NULL,
    FOREIGN KEY (GoodsReceiptId) REFERENCES GoodsReceipts(GoodsReceiptId),
    FOREIGN KEY (PurchaseItemId) REFERENCES PurchaseItems(PurchaseItemId),
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (BatchId) REFERENCES StockBatches(BatchId)
);

CREATE INDEX IF NOT EXISTS idx_grn_purchase ON GoodsReceipts(PurchaseId);

CREATE TABLE IF NOT EXISTS SupplierInvoices (
    InvoiceId INTEGER PRIMARY KEY AUTOINCREMENT,
    InvoiceNumber TEXT NOT NULL UNIQUE,
    SupplierId INTEGER NULL,
    PurchaseId INTEGER NULL,
    GoodsReceiptId INTEGER NULL,
    InvoiceDate TEXT NOT NULL,
    DueDate TEXT NULL,
    TotalAmountMinor INTEGER NOT NULL DEFAULT 0,
    PaidAmountMinor INTEGER NOT NULL DEFAULT 0,
    Status INTEGER NOT NULL DEFAULT 1, -- 1=Unpaid, 2=Partial, 3=Paid
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (SupplierId) REFERENCES Suppliers(SupplierId),
    FOREIGN KEY (PurchaseId) REFERENCES Purchases(PurchaseId),
    FOREIGN KEY (GoodsReceiptId) REFERENCES GoodsReceipts(GoodsReceiptId)
);

CREATE INDEX IF NOT EXISTS idx_supplierinvoices_supplier ON SupplierInvoices(SupplierId, Status);

CREATE TABLE IF NOT EXISTS SupplierPayments (
    SupplierPaymentId INTEGER PRIMARY KEY AUTOINCREMENT,
    SupplierId INTEGER NULL,
    InvoiceId INTEGER NOT NULL,
    AmountMinor INTEGER NOT NULL,
    PaymentMethod INTEGER NOT NULL, -- 1=Cash, 2=Card, 4=BankTransfer
    Reference TEXT NULL,
    Notes TEXT NULL,
    PaidByUserId INTEGER NULL,
    CashSessionId INTEGER NULL,
    PaidAtUtc TEXT NOT NULL,
    FOREIGN KEY (SupplierId) REFERENCES Suppliers(SupplierId),
    FOREIGN KEY (InvoiceId) REFERENCES SupplierInvoices(InvoiceId),
    FOREIGN KEY (PaidByUserId) REFERENCES Users(UserId),
    FOREIGN KEY (CashSessionId) REFERENCES CashSessions(CashSessionId)
);

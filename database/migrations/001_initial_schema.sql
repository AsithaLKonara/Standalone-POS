-- XONIT Retail POS — Initial Schema (001)
-- All monetary amounts stored as INTEGER minor units (scale 100).
-- All quantities stored as INTEGER milli-units (scale 1000).
-- All timestamps stored as UTC ISO-8601 TEXT.

PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS DatabaseMigrations (
    Version TEXT PRIMARY KEY,
    Description TEXT NOT NULL,
    AppliedAtUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS Categories (
    CategoryId INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
    Description TEXT NULL,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS Units (
    UnitId INTEGER PRIMARY KEY AUTOINCREMENT,
    Code TEXT NOT NULL UNIQUE COLLATE NOCASE,
    Name TEXT NOT NULL,
    AllowsDecimal INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS Products (
    ProductId INTEGER PRIMARY KEY AUTOINCREMENT,
    ProductName TEXT NOT NULL,
    Sku TEXT NOT NULL COLLATE NOCASE,
    PrimaryBarcode TEXT NULL,
    CategoryId INTEGER NOT NULL,
    UnitId INTEGER NOT NULL,
    CostPriceMinor INTEGER NOT NULL DEFAULT 0,
    SellingPriceMinor INTEGER NOT NULL DEFAULT 0,
    ReorderLevelMilli INTEGER NOT NULL DEFAULT 0,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (CategoryId) REFERENCES Categories(CategoryId),
    FOREIGN KEY (UnitId) REFERENCES Units(UnitId)
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_products_sku ON Products(Sku);
CREATE INDEX IF NOT EXISTS idx_products_name ON Products(ProductName COLLATE NOCASE);
CREATE INDEX IF NOT EXISTS idx_products_category ON Products(CategoryId);

CREATE TABLE IF NOT EXISTS Barcodes (
    BarcodeId INTEGER PRIMARY KEY AUTOINCREMENT,
    ProductId INTEGER NOT NULL,
    Barcode TEXT NOT NULL COLLATE NOCASE,
    IsPrimary INTEGER NOT NULL DEFAULT 0,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId) ON DELETE CASCADE
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_barcodes_code ON Barcodes(Barcode);
CREATE INDEX IF NOT EXISTS idx_barcodes_product ON Barcodes(ProductId);

CREATE TABLE IF NOT EXISTS Suppliers (
    SupplierId INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL,
    ContactName TEXT NULL,
    Phone TEXT NULL,
    Email TEXT NULL,
    Address TEXT NULL,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS Purchases (
    PurchaseId INTEGER PRIMARY KEY AUTOINCREMENT,
    ReferenceNumber TEXT NOT NULL UNIQUE,
    SupplierId INTEGER NULL,
    PurchaseDateUtc TEXT NOT NULL,
    TotalCostMinor INTEGER NOT NULL DEFAULT 0,
    Notes TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (SupplierId) REFERENCES Suppliers(SupplierId)
);

CREATE TABLE IF NOT EXISTS PurchaseItems (
    PurchaseItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    PurchaseId INTEGER NOT NULL,
    ProductId INTEGER NOT NULL,
    QuantityMilli INTEGER NOT NULL,
    UnitCostMinor INTEGER NOT NULL,
    TotalCostMinor INTEGER NOT NULL,
    BatchNumber TEXT NULL,
    ManufacturingDate TEXT NULL,
    ExpiryDate TEXT NULL,
    FOREIGN KEY (PurchaseId) REFERENCES Purchases(PurchaseId),
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId)
);

CREATE TABLE IF NOT EXISTS StockBatches (
    BatchId INTEGER PRIMARY KEY AUTOINCREMENT,
    BatchNumber TEXT NOT NULL,
    ProductId INTEGER NOT NULL,
    SupplierId INTEGER NULL,
    PurchaseId INTEGER NULL,
    PurchaseReference TEXT NULL,
    ReceivedQuantityMilli INTEGER NOT NULL,
    RemainingQuantityMilli INTEGER NOT NULL,
    UnitCostMinor INTEGER NOT NULL,
    ManufacturingDate TEXT NULL,
    ExpiryDate TEXT NULL,
    ReceivedAtUtc TEXT NOT NULL,
    Status INTEGER NOT NULL DEFAULT 1, -- 1=Active, 2=Blocked, 3=Expired, 4=Depleted
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (SupplierId) REFERENCES Suppliers(SupplierId),
    FOREIGN KEY (PurchaseId) REFERENCES Purchases(PurchaseId)
);

CREATE INDEX IF NOT EXISTS idx_batches_product ON StockBatches(ProductId);
CREATE INDEX IF NOT EXISTS idx_batches_expiry ON StockBatches(ExpiryDate);
CREATE INDEX IF NOT EXISTS idx_batches_fefo ON StockBatches(ProductId, Status, ExpiryDate, ReceivedAtUtc);

CREATE TABLE IF NOT EXISTS StockMovements (
    MovementId INTEGER PRIMARY KEY AUTOINCREMENT,
    ProductId INTEGER NOT NULL,
    BatchId INTEGER NULL,
    MovementType INTEGER NOT NULL,
    QuantityChangeMilli INTEGER NOT NULL,
    UnitCostMinor INTEGER NOT NULL DEFAULT 0,
    ReferenceType TEXT NULL,
    ReferenceId TEXT NULL,
    Reason TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    CreatedByUserId INTEGER NULL,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (BatchId) REFERENCES StockBatches(BatchId)
);

CREATE INDEX IF NOT EXISTS idx_movements_product ON StockMovements(ProductId);
CREATE INDEX IF NOT EXISTS idx_movements_date ON StockMovements(CreatedAtUtc);

CREATE TABLE IF NOT EXISTS Users (
    UserId INTEGER PRIMARY KEY AUTOINCREMENT,
    Username TEXT NOT NULL UNIQUE COLLATE NOCASE,
    DisplayName TEXT NOT NULL,
    PasswordHash TEXT NOT NULL,
    PasswordSalt TEXT NOT NULL,
    HashIterations INTEGER NOT NULL,
    RecoveryCodeHash TEXT NULL,
    RecoveryCodeSalt TEXT NULL,
    FailedLoginAttempts INTEGER NOT NULL DEFAULT 0,
    LockedUntilUtc TEXT NULL,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    LastLoginAtUtc TEXT NULL
);

CREATE TABLE IF NOT EXISTS Sales (
    SaleId INTEGER PRIMARY KEY AUTOINCREMENT,
    TransactionId TEXT NOT NULL UNIQUE,
    ReceiptNumber TEXT NOT NULL UNIQUE,
    StoreId TEXT NOT NULL DEFAULT 'STORE-01',
    TerminalId TEXT NOT NULL DEFAULT 'TERM-01',
    IdempotencyKey TEXT NOT NULL UNIQUE,
    SaleDate TEXT NOT NULL, -- Local business date YYYY-MM-DD
    CreatedAtUtc TEXT NOT NULL,
    CashierUserId INTEGER NOT NULL,
    SubtotalMinor INTEGER NOT NULL DEFAULT 0,
    ItemDiscountTotalMinor INTEGER NOT NULL DEFAULT 0,
    BillDiscountType INTEGER NOT NULL DEFAULT 0,
    BillDiscountValue TEXT NOT NULL DEFAULT '0',
    BillDiscountMinor INTEGER NOT NULL DEFAULT 0,
    TotalMinor INTEGER NOT NULL DEFAULT 0,
    TotalCogsMinor INTEGER NOT NULL DEFAULT 0,
    PaidTotalMinor INTEGER NOT NULL DEFAULT 0,
    ChangeMinor INTEGER NOT NULL DEFAULT 0,
    Status INTEGER NOT NULL DEFAULT 1,
    Notes TEXT NULL,
    FOREIGN KEY (CashierUserId) REFERENCES Users(UserId)
);

CREATE INDEX IF NOT EXISTS idx_sales_date ON Sales(SaleDate);
CREATE INDEX IF NOT EXISTS idx_sales_created ON Sales(CreatedAtUtc);

CREATE TABLE IF NOT EXISTS SaleItems (
    SaleItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    SaleId INTEGER NOT NULL,
    ProductId INTEGER NOT NULL,
    ProductName TEXT NOT NULL,
    Sku TEXT NOT NULL,
    UnitCode TEXT NOT NULL,
    QuantityMilli INTEGER NOT NULL,
    UnitPriceMinor INTEGER NOT NULL,
    DiscountType INTEGER NOT NULL DEFAULT 0,
    DiscountValue TEXT NOT NULL DEFAULT '0',
    DiscountMinor INTEGER NOT NULL DEFAULT 0,
    LineTotalMinor INTEGER NOT NULL,
    CogsMinor INTEGER NOT NULL DEFAULT 0,
    FOREIGN KEY (SaleId) REFERENCES Sales(SaleId),
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId)
);

CREATE INDEX IF NOT EXISTS idx_saleitems_sale ON SaleItems(SaleId);
CREATE INDEX IF NOT EXISTS idx_saleitems_product ON SaleItems(ProductId);

CREATE TABLE IF NOT EXISTS SaleBatchAllocations (
    AllocationId INTEGER PRIMARY KEY AUTOINCREMENT,
    SaleItemId INTEGER NOT NULL,
    BatchId INTEGER NOT NULL,
    QuantityMilli INTEGER NOT NULL,
    UnitCostMinor INTEGER NOT NULL,
    TotalCostMinor INTEGER NOT NULL,
    FOREIGN KEY (SaleItemId) REFERENCES SaleItems(SaleItemId),
    FOREIGN KEY (BatchId) REFERENCES StockBatches(BatchId)
);

CREATE INDEX IF NOT EXISTS idx_allocations_saleitem ON SaleBatchAllocations(SaleItemId);

CREATE TABLE IF NOT EXISTS Payments (
    PaymentId INTEGER PRIMARY KEY AUTOINCREMENT,
    SaleId INTEGER NOT NULL,
    Method INTEGER NOT NULL,
    AmountMinor INTEGER NOT NULL,
    Reference TEXT NULL,
    PaidAtUtc TEXT NOT NULL,
    FOREIGN KEY (SaleId) REFERENCES Sales(SaleId)
);

CREATE INDEX IF NOT EXISTS idx_payments_sale ON Payments(SaleId);

CREATE TABLE IF NOT EXISTS Returns (
    ReturnId INTEGER PRIMARY KEY AUTOINCREMENT,
    ReturnNumber TEXT NOT NULL UNIQUE,
    ReturnType INTEGER NOT NULL, -- 1=Customer, 2=Supplier
    SaleId INTEGER NULL,
    SupplierId INTEGER NULL,
    ReturnDate TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL,
    CreatedByUserId INTEGER NOT NULL,
    TotalRefundMinor INTEGER NOT NULL DEFAULT 0,
    Reason TEXT NULL,
    FOREIGN KEY (SaleId) REFERENCES Sales(SaleId),
    FOREIGN KEY (SupplierId) REFERENCES Suppliers(SupplierId),
    FOREIGN KEY (CreatedByUserId) REFERENCES Users(UserId)
);

CREATE INDEX IF NOT EXISTS idx_returns_date ON Returns(ReturnDate);

CREATE TABLE IF NOT EXISTS ReturnItems (
    ReturnItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    ReturnId INTEGER NOT NULL,
    ProductId INTEGER NOT NULL,
    SaleItemId INTEGER NULL,
    BatchId INTEGER NULL,
    QuantityMilli INTEGER NOT NULL,
    UnitAmountMinor INTEGER NOT NULL,
    LineTotalMinor INTEGER NOT NULL,
    InspectionStatus INTEGER NOT NULL DEFAULT 1, -- 1=Acceptable, 2=Damaged, 3=Expired
    Restocked INTEGER NOT NULL DEFAULT 0,
    Reason TEXT NULL,
    FOREIGN KEY (ReturnId) REFERENCES Returns(ReturnId),
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (SaleItemId) REFERENCES SaleItems(SaleItemId),
    FOREIGN KEY (BatchId) REFERENCES StockBatches(BatchId)
);

CREATE TABLE IF NOT EXISTS HeldCarts (
    HeldCartId INTEGER PRIMARY KEY AUTOINCREMENT,
    Label TEXT NOT NULL,
    CartJson TEXT NOT NULL,
    CashierUserId INTEGER NOT NULL,
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (CashierUserId) REFERENCES Users(UserId)
);

CREATE TABLE IF NOT EXISTS AppSettings (
    Key TEXT PRIMARY KEY,
    Value TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS Expenses (
    ExpenseId INTEGER PRIMARY KEY AUTOINCREMENT,
    Category TEXT NOT NULL,
    Description TEXT NULL,
    AmountMinor INTEGER NOT NULL,
    ExpenseDate TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL,
    CreatedByUserId INTEGER NULL
);

CREATE TABLE IF NOT EXISTS UpdateHistory (
    UpdateId INTEGER PRIMARY KEY AUTOINCREMENT,
    FromVersion TEXT NOT NULL,
    ToVersion TEXT NOT NULL,
    Status TEXT NOT NULL,
    Message TEXT NULL,
    ExecutedAtUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS AuditLogs (
    AuditLogId INTEGER PRIMARY KEY AUTOINCREMENT,
    UserId INTEGER NULL,
    Action TEXT NOT NULL,
    EntityType TEXT NULL,
    EntityId TEXT NULL,
    Details TEXT NULL,
    CreatedAtUtc TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_auditlogs_created ON AuditLogs(CreatedAtUtc);

CREATE TABLE IF NOT EXISTS BackupHistory (
    BackupId INTEGER PRIMARY KEY AUTOINCREMENT,
    BackupType TEXT NOT NULL,
    FilePath TEXT NOT NULL,
    SizeBytes INTEGER NOT NULL,
    IntegrityStatus TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL
);

-- Seed default units
INSERT OR IGNORE INTO Units (Code, Name, AllowsDecimal) VALUES
    ('PCS', 'Piece', 0),
    ('KG',  'Kilogram', 1),
    ('G',   'Gram', 1),
    ('L',   'Litre', 1),
    ('ML',  'Millilitre', 1),
    ('PKT', 'Packet', 0),
    ('BOX', 'Box', 0);

-- Seed default category
INSERT OR IGNORE INTO Categories (Name, Description, IsActive, CreatedAtUtc) VALUES
    ('General', 'Default product category', 1, '2026-01-01T00:00:00.0000000Z');

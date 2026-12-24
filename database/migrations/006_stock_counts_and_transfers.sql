-- XONIT POS 2.0 — Migration 006: Stock Locations, Physical Stock Counts & Stock Transfers

CREATE TABLE IF NOT EXISTS StockLocations (
    LocationId INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
    Description TEXT NULL,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL
);

INSERT OR IGNORE INTO StockLocations (Name, Description, IsActive, CreatedAtUtc) VALUES
    ('Main Store', 'Primary retail floor and POS selling location', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Backroom Warehouse', 'Reserve storage room', 1, '2026-12-24T00:00:00.0000000Z');

ALTER TABLE StockBatches ADD COLUMN LocationId INTEGER NULL REFERENCES StockLocations(LocationId);

UPDATE StockBatches
SET LocationId = (SELECT LocationId FROM StockLocations WHERE Name = 'Main Store' LIMIT 1)
WHERE LocationId IS NULL;

CREATE TABLE IF NOT EXISTS StockCounts (
    StockCountId INTEGER PRIMARY KEY AUTOINCREMENT,
    CountNumber TEXT NOT NULL UNIQUE,
    LocationId INTEGER NOT NULL,
    Status INTEGER NOT NULL DEFAULT 1, -- 1=Open, 2=Reconciled, 3=Cancelled
    Notes TEXT NULL,
    CreatedByUserId INTEGER NULL,
    ReconciledByUserId INTEGER NULL,
    CreatedAtUtc TEXT NOT NULL,
    ReconciledAtUtc TEXT NULL,
    FOREIGN KEY (LocationId) REFERENCES StockLocations(LocationId),
    FOREIGN KEY (CreatedByUserId) REFERENCES Users(UserId),
    FOREIGN KEY (ReconciledByUserId) REFERENCES Users(UserId)
);

CREATE TABLE IF NOT EXISTS StockCountItems (
    StockCountItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    StockCountId INTEGER NOT NULL,
    ProductId INTEGER NOT NULL,
    BatchId INTEGER NOT NULL,
    SystemQuantityMilli INTEGER NOT NULL,
    CountedQuantityMilli INTEGER NOT NULL,
    VarianceQuantityMilli INTEGER NOT NULL,
    Reason TEXT NULL,
    FOREIGN KEY (StockCountId) REFERENCES StockCounts(StockCountId) ON DELETE CASCADE,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (BatchId) REFERENCES StockBatches(BatchId)
);

CREATE TABLE IF NOT EXISTS StockTransfers (
    TransferId INTEGER PRIMARY KEY AUTOINCREMENT,
    TransferNumber TEXT NOT NULL UNIQUE,
    FromLocationId INTEGER NOT NULL,
    ToLocationId INTEGER NOT NULL,
    Status INTEGER NOT NULL DEFAULT 1, -- 1=Completed
    Notes TEXT NULL,
    CreatedByUserId INTEGER NULL,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (FromLocationId) REFERENCES StockLocations(LocationId),
    FOREIGN KEY (ToLocationId) REFERENCES StockLocations(LocationId),
    FOREIGN KEY (CreatedByUserId) REFERENCES Users(UserId)
);

CREATE TABLE IF NOT EXISTS StockTransferItems (
    TransferItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    TransferId INTEGER NOT NULL,
    ProductId INTEGER NOT NULL,
    SourceBatchId INTEGER NOT NULL,
    DestinationBatchId INTEGER NOT NULL,
    QuantityMilli INTEGER NOT NULL,
    FOREIGN KEY (TransferId) REFERENCES StockTransfers(TransferId) ON DELETE CASCADE,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (SourceBatchId) REFERENCES StockBatches(BatchId),
    FOREIGN KEY (DestinationBatchId) REFERENCES StockBatches(BatchId)
);

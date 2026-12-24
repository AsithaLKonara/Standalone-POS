-- XONIT POS 2.0 — Migration 008: Extra Supermarket Units, Tax Rates, Wholesale & Price History

INSERT OR IGNORE INTO Units (Code, Name, AllowsDecimal) VALUES
    ('BOTTLE', 'Bottle', 0),
    ('PACK', 'Pack', 0),
    ('DOZEN', 'Dozen', 0);

CREATE TABLE IF NOT EXISTS TaxRates (
    TaxRateId INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
    RateBasisPoints INTEGER NOT NULL DEFAULT 0, -- 1800 = 18.00%
    IsInclusive INTEGER NOT NULL DEFAULT 1,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL
);

INSERT OR IGNORE INTO TaxRates (Name, RateBasisPoints, IsInclusive, IsActive, CreatedAtUtc) VALUES
    ('No Tax (0%)', 0, 1, 1, '2026-12-24T00:00:00.0000000Z'),
    ('Standard VAT (18%)', 1800, 1, 1, '2026-12-24T00:00:00.0000000Z');

CREATE TABLE IF NOT EXISTS ProductPriceHistory (
    PriceHistoryId INTEGER PRIMARY KEY AUTOINCREMENT,
    ProductId INTEGER NOT NULL,
    OldCostMinor INTEGER NOT NULL,
    NewCostMinor INTEGER NOT NULL,
    OldSellingMinor INTEGER NOT NULL,
    NewSellingMinor INTEGER NOT NULL,
    ChangedByUserId INTEGER NULL,
    Reason TEXT NULL,
    ChangedAtUtc TEXT NOT NULL,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (ChangedByUserId) REFERENCES Users(UserId)
);

CREATE INDEX IF NOT EXISTS idx_pricehistory_product ON ProductPriceHistory(ProductId, PriceHistoryId);

ALTER TABLE Products ADD COLUMN Description TEXT NULL;
ALTER TABLE Products ADD COLUMN Brand TEXT NULL;
ALTER TABLE Products ADD COLUMN WholesalePriceMinor INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Products ADD COLUMN TaxRateId INTEGER NULL REFERENCES TaxRates(TaxRateId);
ALTER TABLE Products ADD COLUMN MaxStockLevelMilli INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Products ADD COLUMN TrackExpiry INTEGER NOT NULL DEFAULT 1;
ALTER TABLE Products ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0;

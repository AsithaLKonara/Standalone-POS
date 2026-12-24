-- XONIT 4.0 — Migration 011: Terminal Identity & Configurable Barcode Parsing Rules
-- Reuses existing Barcodes table (does NOT duplicate ProductBarcodes).

CREATE TABLE IF NOT EXISTS Terminals (
    TerminalId INTEGER PRIMARY KEY AUTOINCREMENT,
    TerminalCode TEXT NOT NULL UNIQUE COLLATE NOCASE,
    TerminalName TEXT NOT NULL,
    DeploymentMode TEXT NOT NULL DEFAULT 'Standalone', -- Standalone | LAN
    IsActive INTEGER NOT NULL DEFAULT 1,
    LastSeenAtUtc TEXT NULL,
    CreatedAtUtc TEXT NOT NULL
);

INSERT OR IGNORE INTO Terminals (TerminalCode, TerminalName, DeploymentMode, IsActive, CreatedAtUtc) VALUES
    ('TERM-01', 'Main Checkout Counter', 'Standalone', 1, '2026-12-24T00:00:00.0000000Z');

CREATE TABLE IF NOT EXISTS BarcodeRules (
    BarcodeRuleId INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
    Prefix TEXT NOT NULL,
    TotalLength INTEGER NOT NULL,
    ProductCodeStart INTEGER NOT NULL, -- 0-based index
    ProductCodeLength INTEGER NOT NULL,
    ValueStart INTEGER NOT NULL,       -- 0-based index
    ValueLength INTEGER NOT NULL,
    ValueType INTEGER NOT NULL,        -- 1=Weight, 2=Price
    DecimalPlaces INTEGER NOT NULL DEFAULT 3, -- 3 for kg grams (01250 -> 1.250), 2 for price cents (02500 -> 25.00)
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL
);

-- Standard retail embedded EAN-13 barcode rules (prefix 20=weight in kg, prefix 21=price in Rs.)
INSERT OR IGNORE INTO BarcodeRules (
    Name, Prefix, TotalLength, ProductCodeStart, ProductCodeLength,
    ValueStart, ValueLength, ValueType, DecimalPlaces, IsActive, CreatedAtUtc
) VALUES
    ('EAN-13 Weighted (Prefix 20, kg)', '20', 13, 2, 5, 7, 5, 1, 3, 1, '2026-12-24T00:00:00.0000000Z'),
    ('EAN-13 Price-Embedded (Prefix 21)', '21', 13, 2, 5, 7, 5, 2, 2, 1, '2026-12-24T00:00:00.0000000Z');

ALTER TABLE Barcodes ADD COLUMN BarcodeType TEXT NOT NULL DEFAULT 'Standard';
ALTER TABLE Barcodes ADD COLUMN IsActive INTEGER NOT NULL DEFAULT 1;

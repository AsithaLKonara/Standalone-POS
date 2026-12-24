-- XONIT POS 2.0 — Migration 004: Customers, Credit Accounts & Customer Ledger

CREATE TABLE IF NOT EXISTS CustomerGroups (
    CustomerGroupId INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
    DefaultDiscountPercent TEXT NOT NULL DEFAULT '0',
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS Customers (
    CustomerId INTEGER PRIMARY KEY AUTOINCREMENT,
    CustomerCode TEXT NOT NULL UNIQUE COLLATE NOCASE,
    FullName TEXT NOT NULL,
    Phone TEXT NULL,
    Email TEXT NULL,
    Address TEXT NULL,
    CustomerGroupId INTEGER NULL,
    CreditLimitMinor INTEGER NOT NULL DEFAULT 0,
    StoreCreditBalanceMinor INTEGER NOT NULL DEFAULT 0,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (CustomerGroupId) REFERENCES CustomerGroups(CustomerGroupId)
);

CREATE INDEX IF NOT EXISTS idx_customers_name ON Customers(FullName COLLATE NOCASE);
CREATE INDEX IF NOT EXISTS idx_customers_phone ON Customers(Phone);

CREATE TABLE IF NOT EXISTS CustomerAccounts (
    CustomerId INTEGER PRIMARY KEY,
    OutstandingBalanceMinor INTEGER NOT NULL DEFAULT 0,
    UpdatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (CustomerId) REFERENCES Customers(CustomerId) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS CustomerLedger (
    LedgerEntryId INTEGER PRIMARY KEY AUTOINCREMENT,
    CustomerId INTEGER NOT NULL,
    EntryType INTEGER NOT NULL, -- 1=CreditSale,2=PaymentReceived,3=StoreCreditIssued,4=StoreCreditUsed,5=Adjustment
    AmountMinor INTEGER NOT NULL, -- Positive increases owed balance (debit), negative reduces it (credit)
    BalanceAfterMinor INTEGER NOT NULL,
    ReferenceType TEXT NULL,
    ReferenceId TEXT NULL,
    Notes TEXT NULL,
    CreatedByUserId INTEGER NULL,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (CustomerId) REFERENCES Customers(CustomerId),
    FOREIGN KEY (CreatedByUserId) REFERENCES Users(UserId)
);

CREATE INDEX IF NOT EXISTS idx_customerledger_customer ON CustomerLedger(CustomerId, LedgerEntryId);

-- Seed default customer groups
INSERT OR IGNORE INTO CustomerGroups (Name, DefaultDiscountPercent, IsActive, CreatedAtUtc) VALUES
    ('Retail Walk-In', '0', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Wholesale', '0', 1, '2026-12-24T00:00:00.0000000Z'),
    ('VIP', '0', 1, '2026-12-24T00:00:00.0000000Z');

-- XONIT POS 2.0 — Migration 003: Financial Accounts, Cash Sessions & Sale/Payment Extensions

CREATE TABLE IF NOT EXISTS FinancialAccounts (
    AccountId INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
    AccountType INTEGER NOT NULL, -- 1=Cash, 2=Bank
    OpeningBalanceMinor INTEGER NOT NULL DEFAULT 0,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS CashSessions (
    CashSessionId INTEGER PRIMARY KEY AUTOINCREMENT,
    TerminalId TEXT NOT NULL DEFAULT 'TERM-01',
    CashierUserId INTEGER NOT NULL,
    OpeningCashMinor INTEGER NOT NULL DEFAULT 0,
    ExpectedCashMinor INTEGER NOT NULL DEFAULT 0,
    ActualCashMinor INTEGER NULL,
    VarianceMinor INTEGER NULL,
    OpenedAtUtc TEXT NOT NULL,
    ClosedAtUtc TEXT NULL,
    Status INTEGER NOT NULL DEFAULT 1, -- 1=Open, 2=Closed, 3=Reviewed
    Notes TEXT NULL,
    ReviewedByUserId INTEGER NULL,
    FOREIGN KEY (CashierUserId) REFERENCES Users(UserId),
    FOREIGN KEY (ReviewedByUserId) REFERENCES Users(UserId)
);

CREATE INDEX IF NOT EXISTS idx_cashsessions_status ON CashSessions(Status, TerminalId);

CREATE TABLE IF NOT EXISTS CashMovements (
    CashMovementId INTEGER PRIMARY KEY AUTOINCREMENT,
    CashSessionId INTEGER NULL,
    AccountId INTEGER NOT NULL,
    MovementType INTEGER NOT NULL, -- 1=OpeningFloat,2=CashSale,3=CashRefund,4=CashIn,5=CashOut,6=Expense,7=CreditCollection,8=SupplierPayment
    AmountMinor INTEGER NOT NULL,  -- Positive for inflow, negative for outflow
    ReferenceType TEXT NULL,
    ReferenceId TEXT NULL,
    Reason TEXT NULL,
    CreatedByUserId INTEGER NULL,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (CashSessionId) REFERENCES CashSessions(CashSessionId),
    FOREIGN KEY (AccountId) REFERENCES FinancialAccounts(AccountId),
    FOREIGN KEY (CreatedByUserId) REFERENCES Users(UserId)
);

CREATE INDEX IF NOT EXISTS idx_cashmovements_session ON CashMovements(CashSessionId);
CREATE INDEX IF NOT EXISTS idx_cashmovements_date ON CashMovements(CreatedAtUtc);

ALTER TABLE Payments ADD COLUMN TenderedAmountMinor INTEGER NULL;
ALTER TABLE Payments ADD COLUMN AccountId INTEGER NULL REFERENCES FinancialAccounts(AccountId);

ALTER TABLE Sales ADD COLUMN CashSessionId INTEGER NULL REFERENCES CashSessions(CashSessionId);
ALTER TABLE Sales ADD COLUMN CustomerId INTEGER NULL;
ALTER TABLE Sales ADD COLUMN TaxTotalMinor INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Sales ADD COLUMN VoidedAtUtc TEXT NULL;
ALTER TABLE Sales ADD COLUMN VoidedByUserId INTEGER NULL REFERENCES Users(UserId);
ALTER TABLE Sales ADD COLUMN VoidReason TEXT NULL;

CREATE INDEX IF NOT EXISTS idx_sales_status ON Sales(Status);
CREATE INDEX IF NOT EXISTS idx_sales_customer ON Sales(CustomerId);
CREATE INDEX IF NOT EXISTS idx_sales_session ON Sales(CashSessionId);

-- Seed default financial accounts
INSERT OR IGNORE INTO FinancialAccounts (Name, AccountType, OpeningBalanceMinor, IsActive, CreatedAtUtc) VALUES
    ('Main Cash Drawer', 1, 0, 1, '2026-12-24T00:00:00.0000000Z'),
    ('Primary Bank / Card', 2, 0, 1, '2026-12-24T00:00:00.0000000Z');

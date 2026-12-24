-- XONIT POS 2.0 — Migration 007: Expense Workflow Enhancements & Refunds Table
-- Extends existing Expenses, Returns, and ReturnItems tables without losing V1 data.

CREATE TABLE IF NOT EXISTS ExpenseCategories (
    ExpenseCategoryId INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
    Description TEXT NULL,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL
);

INSERT OR IGNORE INTO ExpenseCategories (Name, Description, IsActive, CreatedAtUtc) VALUES
    ('Rent', 'Store lease and premises rent', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Electricity', 'Utilities, power, and water bills', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Salaries', 'Staff wages and allowances', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Transport', 'Delivery, fuel, and logistics', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Maintenance', 'Repairs, cleaning, and equipment servicing', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Miscellaneous', 'Other general operating expenses', 1, '2026-12-24T00:00:00.0000000Z');

ALTER TABLE Expenses ADD COLUMN CategoryId INTEGER NULL REFERENCES ExpenseCategories(ExpenseCategoryId);
ALTER TABLE Expenses ADD COLUMN AccountId INTEGER NULL REFERENCES FinancialAccounts(AccountId);
ALTER TABLE Expenses ADD COLUMN PaymentMethod INTEGER NOT NULL DEFAULT 1; -- 1=Cash, 2=Card, 4=BankTransfer
ALTER TABLE Expenses ADD COLUMN ReferenceNumber TEXT NULL;
ALTER TABLE Expenses ADD COLUMN IsRecurring INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Expenses ADD COLUMN Status INTEGER NOT NULL DEFAULT 1; -- 1=Approved, 2=Pending, 3=Rejected
ALTER TABLE Expenses ADD COLUMN ApprovedByUserId INTEGER NULL REFERENCES Users(UserId);
ALTER TABLE Expenses ADD COLUMN AttachmentPath TEXT NULL;
ALTER TABLE Expenses ADD COLUMN UpdatedAtUtc TEXT NULL;

CREATE INDEX IF NOT EXISTS idx_expenses_date ON Expenses(ExpenseDate);

ALTER TABLE Returns ADD COLUMN ApprovedByUserId INTEGER NULL REFERENCES Users(UserId);
ALTER TABLE Returns ADD COLUMN RefundMethod INTEGER NOT NULL DEFAULT 1; -- 1=Cash, 2=Card, 6=StoreCredit
ALTER TABLE Returns ADD COLUMN Notes TEXT NULL;

ALTER TABLE ReturnItems ADD COLUMN CogsReversedMinor INTEGER NOT NULL DEFAULT 0;

CREATE TABLE IF NOT EXISTS Refunds (
    RefundId INTEGER PRIMARY KEY AUTOINCREMENT,
    ReturnId INTEGER NOT NULL,
    SaleId INTEGER NULL,
    AccountId INTEGER NULL,
    CashSessionId INTEGER NULL,
    Method INTEGER NOT NULL, -- 1=Cash, 2=Card, 4=BankTransfer, 6=StoreCredit
    AmountMinor INTEGER NOT NULL,
    Reference TEXT NULL,
    RefundedByUserId INTEGER NULL,
    RefundedAtUtc TEXT NOT NULL,
    FOREIGN KEY (ReturnId) REFERENCES Returns(ReturnId),
    FOREIGN KEY (SaleId) REFERENCES Sales(SaleId),
    FOREIGN KEY (AccountId) REFERENCES FinancialAccounts(AccountId),
    FOREIGN KEY (CashSessionId) REFERENCES CashSessions(CashSessionId),
    FOREIGN KEY (RefundedByUserId) REFERENCES Users(UserId)
);

CREATE INDEX IF NOT EXISTS idx_refunds_return ON Refunds(ReturnId);
CREATE INDEX IF NOT EXISTS idx_refunds_sale ON Refunds(SaleId);

-- XONIT POS 2.0 — Migration 009: Customer Loyalty Accounts & Promotions

CREATE TABLE IF NOT EXISTS LoyaltyAccounts (
    CustomerId INTEGER PRIMARY KEY,
    PointsBalance INTEGER NOT NULL DEFAULT 0,
    LifetimePointsEarned INTEGER NOT NULL DEFAULT 0,
    UpdatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (CustomerId) REFERENCES Customers(CustomerId) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS LoyaltyTransactions (
    LoyaltyTxId INTEGER PRIMARY KEY AUTOINCREMENT,
    CustomerId INTEGER NOT NULL,
    PointsChange INTEGER NOT NULL, -- Positive earn, negative redeem
    BalanceAfter INTEGER NOT NULL,
    ReferenceType TEXT NULL,
    ReferenceId TEXT NULL,
    Notes TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (CustomerId) REFERENCES Customers(CustomerId)
);

CREATE INDEX IF NOT EXISTS idx_loyaltytx_customer ON LoyaltyTransactions(CustomerId, LoyaltyTxId);

CREATE TABLE IF NOT EXISTS Promotions (
    PromotionId INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL,
    PromotionType INTEGER NOT NULL, -- 1=PercentageOffBill, 2=FixedOffBill
    DiscountValue TEXT NOT NULL DEFAULT '0',
    MinBillMinor INTEGER NOT NULL DEFAULT 0,
    StartsAtUtc TEXT NULL,
    EndsAtUtc TEXT NULL,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS PromotionProducts (
    PromotionId INTEGER NOT NULL,
    ProductId INTEGER NOT NULL,
    PRIMARY KEY (PromotionId, ProductId),
    FOREIGN KEY (PromotionId) REFERENCES Promotions(PromotionId) ON DELETE CASCADE,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId) ON DELETE CASCADE
);

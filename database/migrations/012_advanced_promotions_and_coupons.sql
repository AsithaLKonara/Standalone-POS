-- XONIT 4.0 — Migration 012: Advanced Promotions, Conditions, Rewards, Coupons & Sale Applications
-- Extends existing Promotions table from Migration 009 without breaking existing rows.

ALTER TABLE Promotions ADD COLUMN Description TEXT NULL;
ALTER TABLE Promotions ADD COLUMN StartTime TEXT NULL; -- HH:mm local time
ALTER TABLE Promotions ADD COLUMN EndTime TEXT NULL;   -- HH:mm local time
ALTER TABLE Promotions ADD COLUMN Priority INTEGER NOT NULL DEFAULT 10; -- Higher runs first
ALTER TABLE Promotions ADD COLUMN Stackable INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Promotions ADD COLUMN MaxDiscountMinor INTEGER NULL;
ALTER TABLE Promotions ADD COLUMN CustomerGroupId INTEGER NULL REFERENCES CustomerGroups(CustomerGroupId);
ALTER TABLE Promotions ADD COLUMN UsageLimit INTEGER NULL;
ALTER TABLE Promotions ADD COLUMN UsedCount INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Promotions ADD COLUMN CreatedByUserId INTEGER NULL REFERENCES Users(UserId);
ALTER TABLE Promotions ADD COLUMN ApprovedByUserId INTEGER NULL REFERENCES Users(UserId);
ALTER TABLE Promotions ADD COLUMN UpdatedAtUtc TEXT NULL;

CREATE TABLE IF NOT EXISTS PromotionConditions (
    ConditionId INTEGER PRIMARY KEY AUTOINCREMENT,
    PromotionId INTEGER NOT NULL,
    ConditionType INTEGER NOT NULL, -- 1=Product, 2=Category, 3=MinQuantity, 4=MinAmount, 5=CustomerGroup
    ProductId INTEGER NULL,
    CategoryId INTEGER NULL,
    MinimumQuantityMilli INTEGER NOT NULL DEFAULT 0,
    MinimumAmountMinor INTEGER NOT NULL DEFAULT 0,
    CustomerGroupId INTEGER NULL,
    FOREIGN KEY (PromotionId) REFERENCES Promotions(PromotionId) ON DELETE CASCADE,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (CategoryId) REFERENCES Categories(CategoryId),
    FOREIGN KEY (CustomerGroupId) REFERENCES CustomerGroups(CustomerGroupId)
);

CREATE TABLE IF NOT EXISTS PromotionRewards (
    RewardId INTEGER PRIMARY KEY AUTOINCREMENT,
    PromotionId INTEGER NOT NULL,
    RewardType INTEGER NOT NULL, -- 1=PercentageOff, 2=FixedOff, 3=BuyXGetY, 4=BundleFixedPrice, 5=SpecialUnitPrice
    RewardProductId INTEGER NULL,
    DiscountValue TEXT NOT NULL DEFAULT '0',
    BuyQuantityMilli INTEGER NOT NULL DEFAULT 0,
    GetQuantityMilli INTEGER NOT NULL DEFAULT 0,
    MaxRewardQuantityMilli INTEGER NULL,
    FOREIGN KEY (PromotionId) REFERENCES Promotions(PromotionId) ON DELETE CASCADE,
    FOREIGN KEY (RewardProductId) REFERENCES Products(ProductId)
);

CREATE TABLE IF NOT EXISTS PromotionCoupons (
    CouponId INTEGER PRIMARY KEY AUTOINCREMENT,
    PromotionId INTEGER NOT NULL,
    CouponCode TEXT NOT NULL UNIQUE COLLATE NOCASE,
    UsageLimit INTEGER NULL,
    PerCustomerLimit INTEGER NULL,
    UsedCount INTEGER NOT NULL DEFAULT 0,
    ExpiryDate TEXT NULL, -- YYYY-MM-DD
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (PromotionId) REFERENCES Promotions(PromotionId) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS SalePromotionApplications (
    ApplicationId INTEGER PRIMARY KEY AUTOINCREMENT,
    SaleId INTEGER NOT NULL,
    SaleItemId INTEGER NULL,
    PromotionId INTEGER NOT NULL,
    PromotionName TEXT NOT NULL,
    CouponId INTEGER NULL,
    DiscountMinor INTEGER NOT NULL,
    AppliedAtUtc TEXT NOT NULL,
    FOREIGN KEY (SaleId) REFERENCES Sales(SaleId),
    FOREIGN KEY (SaleItemId) REFERENCES SaleItems(SaleItemId),
    FOREIGN KEY (PromotionId) REFERENCES Promotions(PromotionId),
    FOREIGN KEY (CouponId) REFERENCES PromotionCoupons(CouponId)
);

CREATE INDEX IF NOT EXISTS idx_salepromo_sale ON SalePromotionApplications(SaleId);

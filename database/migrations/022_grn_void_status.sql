-- XONIT Retail POS — Goods Receipt Void Status (022)
ALTER TABLE GoodsReceipts ADD COLUMN Status INTEGER NOT NULL DEFAULT 1; -- 1=Active, 2=Voided
ALTER TABLE GoodsReceipts ADD COLUMN VoidedAtUtc TEXT NULL;
ALTER TABLE GoodsReceipts ADD COLUMN VoidedByUserId INTEGER NULL REFERENCES Users(UserId);
ALTER TABLE GoodsReceipts ADD COLUMN VoidReason TEXT NULL;

-- XONIT Retail POS — Card Surcharge Persistence (021)
ALTER TABLE Sales ADD COLUMN CardSurchargeMinor INTEGER NOT NULL DEFAULT 0;

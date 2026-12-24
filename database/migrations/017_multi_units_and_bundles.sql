-- XONIT 5.0.0 — Migration 017: Multi-Unit Conversions (Case -> Pack -> Piece) & Product Bundles

CREATE TABLE IF NOT EXISTS ProductUnitConversions (
    ConversionId INTEGER PRIMARY KEY AUTOINCREMENT,
    ProductId INTEGER NOT NULL,
    UnitId INTEGER NOT NULL,
    Barcode TEXT NULL COLLATE NOCASE,
    FactorToBaseMilli INTEGER NOT NULL, -- e.g. 24000 = 24 base units per CASE
    SellingPriceMinor INTEGER NOT NULL DEFAULT 0,
    IsDefaultPurchaseUnit INTEGER NOT NULL DEFAULT 0,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId) ON DELETE CASCADE,
    FOREIGN KEY (UnitId) REFERENCES Units(UnitId)
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_unitconv_barcode ON ProductUnitConversions(Barcode) WHERE Barcode IS NOT NULL;
CREATE INDEX IF NOT EXISTS idx_unitconv_product ON ProductUnitConversions(ProductId);

CREATE TABLE IF NOT EXISTS ProductBundles (
    BundleId INTEGER PRIMARY KEY AUTOINCREMENT,
    BundleProductId INTEGER NOT NULL,
    ComponentProductId INTEGER NOT NULL,
    ComponentQuantityMilli INTEGER NOT NULL, -- quantity of component per 1 bundle unit
    FOREIGN KEY (BundleProductId) REFERENCES Products(ProductId) ON DELETE CASCADE,
    FOREIGN KEY (ComponentProductId) REFERENCES Products(ProductId)
);

CREATE INDEX IF NOT EXISTS idx_bundles_parent ON ProductBundles(BundleProductId);

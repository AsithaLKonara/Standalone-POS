-- XONIT Retail POS v5.1 — Advanced Barcode Intelligence Schema (020)
-- Separates external product metadata, field provenance, and lookup cache from core inventory tables.

ALTER TABLE Barcodes ADD COLUMN Format TEXT NULL;
ALTER TABLE Barcodes ADD COLUMN NormalizedGtin14 TEXT NULL;
ALTER TABLE Barcodes ADD COLUMN CheckDigitValid INTEGER NULL;

CREATE INDEX IF NOT EXISTS idx_barcodes_gtin14 ON Barcodes(NormalizedGtin14);

CREATE TABLE IF NOT EXISTS ProductExternalMetadata (
    MetadataId INTEGER PRIMARY KEY AUTOINCREMENT,
    ProductId INTEGER NOT NULL,
    Provider TEXT NOT NULL,
    ProviderProductId TEXT NULL,
    GenericName TEXT NULL,
    Brand TEXT NULL,
    BrandOwner TEXT NULL,
    Variant TEXT NULL,
    PackagingType TEXT NULL,
    NetContent TEXT NULL,
    CountryOfOrigin TEXT NULL,
    CountriesSold TEXT NULL,
    Description TEXT NULL,
    Ingredients TEXT NULL,
    Allergens TEXT NULL,
    NutritionJson TEXT NULL,
    StorageInstructions TEXT NULL,
    ImageUrl TEXT NULL,
    Manufacturer TEXT NULL,
    FieldProvenanceJson TEXT NULL,
    RawMetadataJson TEXT NULL,
    AttributionText TEXT NULL,
    IsManuallyLocked INTEGER NOT NULL DEFAULT 0,
    RetrievedAtUtc TEXT NOT NULL,
    LastVerifiedAtUtc TEXT NULL,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId) ON DELETE CASCADE
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_extmeta_product_provider
    ON ProductExternalMetadata(ProductId, Provider);
CREATE INDEX IF NOT EXISTS idx_extmeta_product
    ON ProductExternalMetadata(ProductId);

CREATE TABLE IF NOT EXISTS BarcodeLookupCache (
    Barcode TEXT PRIMARY KEY COLLATE NOCASE,
    NormalizedGtin14 TEXT NULL,
    Provider TEXT NOT NULL,
    LookupStatus TEXT NOT NULL, -- Found | NotFound | Error
    ResponseJson TEXT NULL,
    RetrievedAtUtc TEXT NOT NULL,
    ExpiresAtUtc TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_lookupcache_expires
    ON BarcodeLookupCache(ExpiresAtUtc);

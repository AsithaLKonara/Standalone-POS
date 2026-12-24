-- XONIT 5.0.0 — Migration 019: SQLite FTS5 Instant Product Search (100,000+ SKUs)

CREATE VIRTUAL TABLE IF NOT EXISTS ProductsFts USING fts5(
    ProductId UNINDEXED,
    ProductName,
    ProductNameSi,
    ProductNameTa,
    Sku,
    PrimaryBarcode,
    tokenize = 'unicode61'
);

-- Populate existing rows safely
INSERT INTO ProductsFts (ProductId, ProductName, ProductNameSi, ProductNameTa, Sku, PrimaryBarcode)
SELECT ProductId, ProductName, COALESCE(ProductNameSi, ''), COALESCE(ProductNameTa, ''), Sku, COALESCE(PrimaryBarcode, '')
FROM Products;

-- Keep FTS5 automatically synchronized on every INSERT / UPDATE / DELETE
CREATE TRIGGER IF NOT EXISTS trg_products_ai AFTER INSERT ON Products BEGIN
    INSERT INTO ProductsFts (ProductId, ProductName, ProductNameSi, ProductNameTa, Sku, PrimaryBarcode)
    VALUES (new.ProductId, new.ProductName, COALESCE(new.ProductNameSi, ''), COALESCE(new.ProductNameTa, ''), new.Sku, COALESCE(new.PrimaryBarcode, ''));
END;

CREATE TRIGGER IF NOT EXISTS trg_products_ad AFTER DELETE ON Products BEGIN
    DELETE FROM ProductsFts WHERE ProductId = old.ProductId;
END;

CREATE TRIGGER IF NOT EXISTS trg_products_au AFTER UPDATE ON Products BEGIN
    DELETE FROM ProductsFts WHERE ProductId = old.ProductId;
    INSERT INTO ProductsFts (ProductId, ProductName, ProductNameSi, ProductNameTa, Sku, PrimaryBarcode)
    VALUES (new.ProductId, new.ProductName, COALESCE(new.ProductNameSi, ''), COALESCE(new.ProductNameTa, ''), new.Sku, COALESCE(new.PrimaryBarcode, ''));
END;

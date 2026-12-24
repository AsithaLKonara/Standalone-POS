-- XONIT POS 2.0 — Migration 010: High-Frequency Reporting & Audit Indexes

CREATE INDEX IF NOT EXISTS idx_returnitems_return ON ReturnItems(ReturnId);
CREATE INDEX IF NOT EXISTS idx_returnitems_saleitem ON ReturnItems(SaleItemId);
CREATE INDEX IF NOT EXISTS idx_allocations_batch ON SaleBatchAllocations(BatchId);
CREATE INDEX IF NOT EXISTS idx_sales_cashier ON Sales(CashierUserId);
CREATE INDEX IF NOT EXISTS idx_returns_sale ON Returns(SaleId);
CREATE INDEX IF NOT EXISTS idx_products_active_cat_name ON Products(IsActive, CategoryId, ProductName COLLATE NOCASE);

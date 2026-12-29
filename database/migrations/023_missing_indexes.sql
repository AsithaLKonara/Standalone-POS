-- XONIT Retail POS — Migration 023: Missing Foreign-Key & Lookup Indexes (DB-002)
-- Forward-only, idempotent index creation for high-frequency joins and lookups.

-- ReturnItems & Returns
CREATE INDEX IF NOT EXISTS idx_returnitems_return ON ReturnItems(ReturnId);
CREATE INDEX IF NOT EXISTS idx_returnitems_saleitem ON ReturnItems(SaleItemId);
CREATE INDEX IF NOT EXISTS idx_returnitems_product ON ReturnItems(ProductId);
CREATE INDEX IF NOT EXISTS idx_returnitems_batch ON ReturnItems(BatchId);
CREATE INDEX IF NOT EXISTS idx_returns_supplier ON Returns(SupplierId);

-- Purchases & PurchaseItems
CREATE INDEX IF NOT EXISTS idx_purchases_supplier ON Purchases(SupplierId);
CREATE INDEX IF NOT EXISTS idx_purchaseitems_purchase ON PurchaseItems(PurchaseId);
CREATE INDEX IF NOT EXISTS idx_purchaseitems_product ON PurchaseItems(ProductId);

-- StockBatches & StockMovements
CREATE INDEX IF NOT EXISTS idx_batches_purchase ON StockBatches(PurchaseId);
CREATE INDEX IF NOT EXISTS idx_batches_supplier ON StockBatches(SupplierId);
CREATE INDEX IF NOT EXISTS idx_batches_location ON StockBatches(LocationId);
CREATE INDEX IF NOT EXISTS idx_movements_product ON StockMovements(ProductId);
CREATE INDEX IF NOT EXISTS idx_movements_batch ON StockMovements(BatchId);

-- GoodsReceipts, GoodsReceiptItems, SupplierInvoices & SupplierPayments
CREATE INDEX IF NOT EXISTS idx_grn_purchase ON GoodsReceipts(PurchaseId);
CREATE INDEX IF NOT EXISTS idx_grn_supplier ON GoodsReceipts(SupplierId);
CREATE INDEX IF NOT EXISTS idx_grnitems_grn ON GoodsReceiptItems(GoodsReceiptId);
CREATE INDEX IF NOT EXISTS idx_grnitems_purchaseitem ON GoodsReceiptItems(PurchaseItemId);
CREATE INDEX IF NOT EXISTS idx_grnitems_product ON GoodsReceiptItems(ProductId);
CREATE INDEX IF NOT EXISTS idx_grnitems_batch ON GoodsReceiptItems(BatchId);
CREATE INDEX IF NOT EXISTS idx_supplierinvoices_supplier ON SupplierInvoices(SupplierId, Status);
CREATE INDEX IF NOT EXISTS idx_supplierinvoices_purchase ON SupplierInvoices(PurchaseId);
CREATE INDEX IF NOT EXISTS idx_supplierinvoices_grn ON SupplierInvoices(GoodsReceiptId);
CREATE INDEX IF NOT EXISTS idx_supplierpayments_invoice ON SupplierPayments(InvoiceId);
CREATE INDEX IF NOT EXISTS idx_supplierpayments_supplier ON SupplierPayments(SupplierId);

-- StockCounts, StockTransfers, HeldCarts & AuditLogs
CREATE INDEX IF NOT EXISTS idx_stockcountitems_count ON StockCountItems(StockCountId);
CREATE INDEX IF NOT EXISTS idx_stocktransferitems_transfer ON StockTransferItems(TransferId);
CREATE INDEX IF NOT EXISTS idx_heldcarts_cashier ON HeldCarts(CashierUserId);
CREATE INDEX IF NOT EXISTS idx_auditlogs_user ON AuditLogs(UserId);

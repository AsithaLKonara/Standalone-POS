-- XONIT 5.0.0 — Migration 015: Tamper-Evident Electronic Journal, IRD Oct 2026 VAT Tax Invoice & Z-Reports

CREATE TABLE IF NOT EXISTS ElectronicJournal (
    JournalId INTEGER PRIMARY KEY AUTOINCREMENT,
    SequenceNumber INTEGER NOT NULL UNIQUE,
    EventType TEXT NOT NULL, -- Sale | VoidSale | Return | DrawerOpen | PriceOverride | Discount | XReport | ZReport | ManagerApproval
    TerminalId TEXT NOT NULL DEFAULT 'TERM-01',
    UserId INTEGER NULL,
    ReferenceNumber TEXT NULL,
    PayloadJson TEXT NOT NULL,
    PrevHash TEXT NOT NULL,
    EntryHash TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_ej_event ON ElectronicJournal(EventType, CreatedAtUtc);
CREATE INDEX IF NOT EXISTS idx_ej_ref ON ElectronicJournal(ReferenceNumber);

CREATE TABLE IF NOT EXISTS ZReports (
    ZReportId INTEGER PRIMARY KEY AUTOINCREMENT,
    ZReportNumber TEXT NOT NULL UNIQUE,
    TerminalId TEXT NOT NULL DEFAULT 'TERM-01',
    BusinessDate TEXT NOT NULL, -- YYYY-MM-DD
    CashSessionId INTEGER NULL,
    ClosedByUserId INTEGER NULL,
    GrossSalesMinor INTEGER NOT NULL DEFAULT 0,
    DiscountsMinor INTEGER NOT NULL DEFAULT 0,
    ReturnsMinor INTEGER NOT NULL DEFAULT 0,
    NetSalesMinor INTEGER NOT NULL DEFAULT 0,
    VatTotalMinor INTEGER NOT NULL DEFAULT 0,
    VoidCount INTEGER NOT NULL DEFAULT 0,
    VoidTotalMinor INTEGER NOT NULL DEFAULT 0,
    ExpectedCashMinor INTEGER NOT NULL DEFAULT 0,
    ActualCashMinor INTEGER NOT NULL DEFAULT 0,
    VarianceMinor INTEGER NOT NULL DEFAULT 0,
    ReportJson TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (CashSessionId) REFERENCES CashSessions(CashSessionId),
    FOREIGN KEY (ClosedByUserId) REFERENCES Users(UserId)
);

-- IRD Oct 2026 VAT Tax Invoice fields (Gazette No. 2481/22 & 2500/106)
ALTER TABLE Customers ADD COLUMN TinNumber TEXT NULL;
ALTER TABLE Customers ADD COLUMN IsVatRegistered INTEGER NOT NULL DEFAULT 0;

ALTER TABLE Sales ADD COLUMN TaxInvoiceSerial TEXT NULL;
ALTER TABLE Sales ADD COLUMN DateOfSupply TEXT NULL;
ALTER TABLE Sales ADD COLUMN SubtotalExclVatMinor INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Sales ADD COLUMN IsTaxInvoice INTEGER NOT NULL DEFAULT 0;
CREATE UNIQUE INDEX IF NOT EXISTS idx_sales_taxinvoice ON Sales(TaxInvoiceSerial) WHERE TaxInvoiceSerial IS NOT NULL;

ALTER TABLE SaleItems ADD COLUMN TaxRateBasisPoints INTEGER NOT NULL DEFAULT 0;
ALTER TABLE SaleItems ADD COLUMN TaxAmountMinor INTEGER NOT NULL DEFAULT 0;

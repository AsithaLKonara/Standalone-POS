-- XONIT 4.0 — Migration 014: Loss Prevention Security Events & Review Workflow

CREATE TABLE IF NOT EXISTS SecurityEvents (
    SecurityEventId INTEGER PRIMARY KEY AUTOINCREMENT,
    EventType TEXT NOT NULL, -- ExcessiveDiscount | VoidSale | RepeatedRefund | PriceOverride | LargeStockAdjustment | CashVariance | NegativeStockAttempt | ReceiptReprint | DrawerOpened | AfterHoursOperation
    UserId INTEGER NULL,
    TerminalId TEXT NOT NULL DEFAULT 'TERM-01',
    RelatedEntityType TEXT NULL,
    RelatedEntityId TEXT NULL,
    AmountMinor INTEGER NULL,
    QuantityMilli INTEGER NULL,
    Reason TEXT NULL,
    Severity INTEGER NOT NULL DEFAULT 1, -- 1=Low, 2=Medium, 3=High
    ReviewStatus INTEGER NOT NULL DEFAULT 1, -- 1=New, 2=UnderReview, 3=Resolved, 4=Escalated, 5=Dismissed
    OccurredAtUtc TEXT NOT NULL,
    FOREIGN KEY (UserId) REFERENCES Users(UserId)
);

CREATE INDEX IF NOT EXISTS idx_secevents_status ON SecurityEvents(ReviewStatus, OccurredAtUtc);
CREATE INDEX IF NOT EXISTS idx_secevents_type ON SecurityEvents(EventType, OccurredAtUtc);

CREATE TABLE IF NOT EXISTS SecurityReviews (
    SecurityReviewId INTEGER PRIMARY KEY AUTOINCREMENT,
    SecurityEventId INTEGER NOT NULL,
    ReviewStatus INTEGER NOT NULL, -- 2=UnderReview, 3=Resolved, 4=Escalated, 5=Dismissed
    ReviewedByUserId INTEGER NOT NULL,
    ReviewNotes TEXT NULL,
    ReviewedAtUtc TEXT NOT NULL,
    FOREIGN KEY (SecurityEventId) REFERENCES SecurityEvents(SecurityEventId) ON DELETE CASCADE,
    FOREIGN KEY (ReviewedByUserId) REFERENCES Users(UserId)
);

-- Seed new granular permissions for V4 modules
INSERT OR IGNORE INTO Permissions (Key, Category, Description) VALUES
    ('promotions.manage', 'Promotions', 'Create, edit, simulate, and activate promotions and coupons'),
    ('hardware.manage', 'Hardware', 'Configure and test POS hardware devices'),
    ('security.review_events', 'Loss Prevention', 'View and review operational security exceptions'),
    ('pos.reprint', 'POS', 'Reprint completed receipts');

INSERT OR IGNORE INTO RolePermissions (RoleId, PermissionId)
SELECT r.RoleId, p.PermissionId
FROM Roles r CROSS JOIN Permissions p
WHERE r.Name IN ('Owner', 'Administrator')
  AND p.Key IN ('promotions.manage', 'hardware.manage', 'security.review_events', 'pos.reprint');

INSERT OR IGNORE INTO RolePermissions (RoleId, PermissionId)
SELECT r.RoleId, p.PermissionId
FROM Roles r CROSS JOIN Permissions p
WHERE r.Name = 'Manager'
  AND p.Key IN ('promotions.manage', 'security.review_events', 'pos.reprint');

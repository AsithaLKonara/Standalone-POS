-- XONIT POS 2.0 — Migration 002: Roles, Permissions, Approvals & Document Sequences
-- Safely extends Users without deleting existing V1 data.

CREATE TABLE IF NOT EXISTS Roles (
    RoleId INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
    Description TEXT NULL,
    IsSystem INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS Permissions (
    PermissionId INTEGER PRIMARY KEY AUTOINCREMENT,
    Key TEXT NOT NULL UNIQUE,
    Category TEXT NOT NULL,
    Description TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS RolePermissions (
    RoleId INTEGER NOT NULL,
    PermissionId INTEGER NOT NULL,
    PRIMARY KEY (RoleId, PermissionId),
    FOREIGN KEY (RoleId) REFERENCES Roles(RoleId) ON DELETE CASCADE,
    FOREIGN KEY (PermissionId) REFERENCES Permissions(PermissionId) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS ApprovalRequests (
    ApprovalId INTEGER PRIMARY KEY AUTOINCREMENT,
    ActionKey TEXT NOT NULL,
    RequestedByUserId INTEGER NOT NULL,
    ApprovedByUserId INTEGER NULL,
    EntityType TEXT NULL,
    EntityId TEXT NULL,
    Reason TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'Approved',
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (RequestedByUserId) REFERENCES Users(UserId),
    FOREIGN KEY (ApprovedByUserId) REFERENCES Users(UserId)
);

CREATE TABLE IF NOT EXISTS DocumentSequences (
    SequenceKey TEXT PRIMARY KEY,
    Prefix TEXT NOT NULL,
    NextNumber INTEGER NOT NULL DEFAULT 1,
    UpdatedAtUtc TEXT NOT NULL
);

ALTER TABLE Users ADD COLUMN RoleId INTEGER NULL REFERENCES Roles(RoleId);
ALTER TABLE Users ADD COLUMN EmployeeCode TEXT NULL;
ALTER TABLE Users ADD COLUMN Phone TEXT NULL;
ALTER TABLE Users ADD COLUMN Email TEXT NULL;
ALTER TABLE Users ADD COLUMN PinHash TEXT NULL;
ALTER TABLE Users ADD COLUMN PinSalt TEXT NULL;
ALTER TABLE Users ADD COLUMN MaxDiscountPercent TEXT NOT NULL DEFAULT '100';
ALTER TABLE Users ADD COLUMN HireDate TEXT NULL;

-- Seed 6 standard V2 roles
INSERT OR IGNORE INTO Roles (Name, Description, IsSystem, CreatedAtUtc) VALUES
    ('Owner', 'Full unrestricted business ownership access', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Administrator', 'System and store administration access', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Manager', 'Store operations, approvals, refunds, and reporting', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Cashier', 'POS sales, standard discounts, and shift drawer operations', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Inventory Manager', 'Products, stock batches, purchasing, and stock counts', 1, '2026-12-24T00:00:00.0000000Z'),
    ('Accountant', 'Financial management, expenses, reconciliation, and reports', 1, '2026-12-24T00:00:00.0000000Z');

-- Seed granular permissions
INSERT OR IGNORE INTO Permissions (Key, Category, Description) VALUES
    ('pos.sell', 'POS', 'Create and complete sales'),
    ('pos.discount', 'POS', 'Apply standard item or bill discounts'),
    ('pos.price_override', 'POS', 'Override product unit selling price'),
    ('pos.void_sale', 'POS', 'Void completed sales'),
    ('pos.refund', 'Returns', 'Process customer returns and refunds'),
    ('inventory.view', 'Inventory', 'View products and stock batches'),
    ('inventory.adjust', 'Inventory', 'Adjust stock quantities and record losses'),
    ('inventory.purchase', 'Purchasing', 'Manage suppliers, purchase orders, and receiving'),
    ('inventory.view_cost', 'Inventory', 'View product purchase costs and margins'),
    ('customers.manage', 'Customers', 'Create and update customer records'),
    ('customers.credit_sale', 'Customers', 'Authorize credit sales to customers'),
    ('finance.cash_session', 'Finance', 'Open, manage, and close cashier shifts'),
    ('finance.expenses', 'Finance', 'Record and manage business expenses'),
    ('finance.view_profit', 'Finance', 'View gross and net profit metrics'),
    ('reports.view', 'Reports', 'View operational reports'),
    ('users.manage', 'Admin', 'Manage employees, roles, and permissions'),
    ('settings.manage', 'Admin', 'Manage store settings, backups, and licensing');

-- Owner & Administrator receive all permissions
INSERT OR IGNORE INTO RolePermissions (RoleId, PermissionId)
SELECT r.RoleId, p.PermissionId
FROM Roles r CROSS JOIN Permissions p
WHERE r.Name IN ('Owner', 'Administrator');

-- Manager permissions (all except user management)
INSERT OR IGNORE INTO RolePermissions (RoleId, PermissionId)
SELECT r.RoleId, p.PermissionId
FROM Roles r CROSS JOIN Permissions p
WHERE r.Name = 'Manager' AND p.Key NOT IN ('users.manage');

-- Cashier permissions
INSERT OR IGNORE INTO RolePermissions (RoleId, PermissionId)
SELECT r.RoleId, p.PermissionId
FROM Roles r CROSS JOIN Permissions p
WHERE r.Name = 'Cashier' AND p.Key IN ('pos.sell', 'pos.discount', 'inventory.view', 'customers.manage', 'finance.cash_session');

-- Inventory Manager permissions
INSERT OR IGNORE INTO RolePermissions (RoleId, PermissionId)
SELECT r.RoleId, p.PermissionId
FROM Roles r CROSS JOIN Permissions p
WHERE r.Name = 'Inventory Manager' AND p.Key IN ('inventory.view', 'inventory.adjust', 'inventory.purchase', 'inventory.view_cost', 'reports.view');

-- Accountant permissions
INSERT OR IGNORE INTO RolePermissions (RoleId, PermissionId)
SELECT r.RoleId, p.PermissionId
FROM Roles r CROSS JOIN Permissions p
WHERE r.Name = 'Accountant' AND p.Key IN ('inventory.view', 'inventory.view_cost', 'finance.expenses', 'finance.view_profit', 'reports.view');

-- Assign any existing V1 users without a role to Owner so upgrades keep full access
UPDATE Users
SET RoleId = (SELECT RoleId FROM Roles WHERE Name = 'Owner' LIMIT 1)
WHERE RoleId IS NULL;

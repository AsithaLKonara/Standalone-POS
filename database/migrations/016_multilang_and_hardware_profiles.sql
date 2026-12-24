-- XONIT 5.0.0 — Migration 016: Trilingual Catalog (English / Sinhala / Tamil) & Hardware Profiles

ALTER TABLE Products ADD COLUMN ProductNameSi TEXT NULL; -- Sinhala Unicode name
ALTER TABLE Products ADD COLUMN ProductNameTa TEXT NULL; -- Tamil Unicode name
ALTER TABLE Categories ADD COLUMN NameSi TEXT NULL;
ALTER TABLE Categories ADD COLUMN NameTa TEXT NULL;

ALTER TABLE HardwareDevices ADD COLUMN Protocol TEXT NULL; -- MT-SICS | CAS | DIGI | ESC-POS | TSPL | WIN-SPOOLER
ALTER TABLE HardwareDevices ADD COLUMN TimeoutMs INTEGER NOT NULL DEFAULT 3000;

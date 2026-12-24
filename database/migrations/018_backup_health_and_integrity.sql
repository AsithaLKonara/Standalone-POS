-- XONIT 5.0.0 — Migration 018: Encrypted Backup Metadata & System Integrity Log

ALTER TABLE BackupHistory ADD COLUMN IsEncrypted INTEGER NOT NULL DEFAULT 0;
ALTER TABLE BackupHistory ADD COLUMN RestoreTestedAtUtc TEXT NULL;
ALTER TABLE BackupHistory ADD COLUMN RestoreTestStatus TEXT NULL;

CREATE TABLE IF NOT EXISTS FileIntegrityChecks (
    CheckId INTEGER PRIMARY KEY AUTOINCREMENT,
    Status TEXT NOT NULL, -- OK | Mismatch | ManifestMissing
    FilesChecked INTEGER NOT NULL DEFAULT 0,
    MismatchDetails TEXT NULL,
    CheckedAtUtc TEXT NOT NULL
);

-- XONIT 4.0 — Migration 013: Hardware Device Registry & Diagnostics Logs

CREATE TABLE IF NOT EXISTS HardwareDevices (
    DeviceId INTEGER PRIMARY KEY AUTOINCREMENT,
    DeviceName TEXT NOT NULL,
    DeviceType INTEGER NOT NULL, -- 1=BarcodeScanner, 2=ReceiptPrinter, 3=CashDrawer, 4=WeighingScale, 5=LabelPrinter, 6=CustomerDisplay
    ConnectionType TEXT NOT NULL DEFAULT 'USB', -- USB | Serial | Network | File | WindowsSpooler
    PortName TEXT NULL,
    ConfigurationJson TEXT NULL,
    IsEnabled INTEGER NOT NULL DEFAULT 1,
    IsDefault INTEGER NOT NULL DEFAULT 0,
    LastConnectedAtUtc TEXT NULL,
    LastError TEXT NULL,
    CreatedAtUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS HardwareDeviceLogs (
    DeviceLogId INTEGER PRIMARY KEY AUTOINCREMENT,
    DeviceId INTEGER NULL,
    EventType TEXT NOT NULL,
    Status TEXT NOT NULL, -- OK | Error | Warning
    ErrorMessage TEXT NULL,
    OccurredAtUtc TEXT NOT NULL,
    FOREIGN KEY (DeviceId) REFERENCES HardwareDevices(DeviceId) ON DELETE SET NULL
);

CREATE INDEX IF NOT EXISTS idx_hwlogs_device ON HardwareDeviceLogs(DeviceId, DeviceLogId);

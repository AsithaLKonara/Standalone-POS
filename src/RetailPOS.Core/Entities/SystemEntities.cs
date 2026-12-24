namespace RetailPOS.Core.Entities;

public sealed class User
{
    public long UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string PasswordSalt { get; set; } = string.Empty;
    public int HashIterations { get; set; }
    public string? RecoveryCodeHash { get; set; }
    public string? RecoveryCodeSalt { get; set; }
    public int FailedLoginAttempts { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public DateTime? LastLoginAtUtc { get; set; }

    // V2 Role / Employee extensions
    public long? RoleId { get; set; }
    public string? RoleName { get; set; }
    public string? EmployeeCode { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public decimal MaxDiscountPercent { get; set; } = 100m;
}

public sealed class AppSetting
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class AuditLog
{
    public long AuditLogId { get; set; }
    public long? UserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class BackupRecord
{
    public long BackupId { get; set; }
    public string BackupType { get; set; } = "manual"; // daily | manual | pre-update
    public string FilePath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string IntegrityStatus { get; set; } = "ok";
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class UpdateHistoryRecord
{
    public long UpdateId { get; set; }
    public string FromVersion { get; set; } = string.Empty;
    public string ToVersion { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty; // succeeded | failed | rolled-back
    public string? Message { get; set; }
    public DateTime ExecutedAtUtc { get; set; }
}

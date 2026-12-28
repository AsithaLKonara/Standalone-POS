using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RetailPOS.Infrastructure.Security;

public sealed record BackupHealthStatus(bool IsHealthy, string Message, DateTime? LastBackupUtc, double HoursSinceLastBackup);

/// <summary>
/// AES-256-GCM authenticated backup encryption & SHA-256 binary integrity verification
/// using built-in .NET cryptography (zero external packages).
/// Format: [4B magic "XNBK"][16B salt][12B nonce][16B tag][ciphertext]
/// </summary>
public static class EncryptedBackupService
{
    private static readonly byte[] Magic = "XNBK"u8.ToArray();
    private const int SaltLen = 16;
    private const int NonceLen = 12;
    private const int TagLen = 16;
    private const int Iterations = 100_000;

    public static void EncryptFile(string sourceFilePath, string destinationPath, string passphrase)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
            throw new ArgumentException("Backup encryption passphrase cannot be empty.", nameof(passphrase));

        var plaintext = File.ReadAllBytes(sourceFilePath);
        var salt = RandomNumberGenerator.GetBytes(SaltLen);
        var nonce = RandomNumberGenerator.GetBytes(NonceLen);
        var key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, Iterations, HashAlgorithmName.SHA256, 32);

        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagLen];
        using (var aes = new AesGcm(key, TagLen))
        {
            aes.Encrypt(nonce, plaintext, ciphertext, tag);
        }

        using var fs = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
        fs.Write(Magic);
        fs.Write(salt);
        fs.Write(nonce);
        fs.Write(tag);
        fs.Write(ciphertext);
    }

    public static void DecryptFile(string encryptedFilePath, string destinationPath, string passphrase)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
            throw new ArgumentException("Passphrase cannot be empty.", nameof(passphrase));

        var raw = File.ReadAllBytes(encryptedFilePath);
        var headerLen = Magic.Length + SaltLen + NonceLen + TagLen;
        if (raw.Length < headerLen || !raw.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidOperationException("Encrypted backup file format is invalid.");

        var salt = raw.AsSpan(Magic.Length, SaltLen).ToArray();
        var nonce = raw.AsSpan(Magic.Length + SaltLen, NonceLen).ToArray();
        var tag = raw.AsSpan(Magic.Length + SaltLen + NonceLen, TagLen).ToArray();
        var ciphertext = raw.AsSpan(headerLen).ToArray();
        var key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, Iterations, HashAlgorithmName.SHA256, 32);

        var plaintext = new byte[ciphertext.Length];
        using (var aes = new AesGcm(key, TagLen))
        {
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
        }

        File.WriteAllBytes(destinationPath, plaintext);
    }

    public static BackupHealthStatus EvaluateHealth(DateTime? lastBackupUtc, DateTime utcNow, double maxHours = 24.0)
    {
        if (!lastBackupUtc.HasValue)
            return new BackupHealthStatus(false, "No verified backup found. Create a backup immediately.", null, double.PositiveInfinity);

        var hours = Math.Max(0.0, (utcNow - lastBackupUtc.Value.ToUniversalTime()).TotalHours);
        if (hours > maxHours)
            return new BackupHealthStatus(false, $"Last backup is {hours:0.0}h old (exceeds {maxHours:0}h target).", lastBackupUtc, hours);

        return new BackupHealthStatus(true, $"Backup healthy ({hours:0.0}h ago).", lastBackupUtc, hours);
    }
}

public sealed record IntegrityCheckResult(bool IsValid, int FilesChecked, IReadOnlyList<string> Mismatches);

public static class IntegrityManifestVerifier
{
    public static string GenerateManifestJson(string installDirectory, IEnumerable<string> relativePaths)
    {
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rel in relativePaths)
        {
            var full = Path.Combine(installDirectory, rel);
            if (File.Exists(full))
                entries[rel] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(full))).ToLowerInvariant();
        }
        return JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true });
    }

    public static IntegrityCheckResult VerifyManifest(string installDirectory, string manifestJson)
    {
        var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(manifestJson)
            ?? throw new InvalidOperationException("Integrity manifest JSON is invalid.");

        var mismatches = new List<string>();
        foreach (var (rel, expectedHash) in entries)
        {
            if (!BinaryIntegrityChecker.TryResolveSafePath(installDirectory, rel, out var full))
            {
                mismatches.Add($"Invalid path: {rel}");
                continue;
            }
            if (!File.Exists(full))
            {
                mismatches.Add($"Missing file: {rel}");
                continue;
            }
            var actual = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(full))).ToLowerInvariant();
            if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actual),
                Encoding.ASCII.GetBytes(expectedHash.Trim().ToLowerInvariant())))
            {
                mismatches.Add($"Hash mismatch: {rel}");
            }
        }

        return new IntegrityCheckResult(mismatches.Count == 0, entries.Count, mismatches);
    }
}

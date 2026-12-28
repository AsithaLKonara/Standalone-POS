using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RetailPOS.Infrastructure.Security;

public sealed record BackupHealthStatus(bool IsHealthy, string Message, DateTime? LastBackupUtc, double HoursSinceLastBackup);

/// <summary>
/// AES-256-GCM authenticated backup encryption & SHA-256 binary integrity verification
/// using built-in .NET cryptography (zero external packages).
/// Format: [4B magic "XNB2" (210k PBKDF2) or legacy "XNBK" (100k PBKDF2)][16B salt][12B nonce][16B tag][ciphertext]
/// </summary>
public static class EncryptedBackupService
{
    private static readonly byte[] LegacyMagicV1 = "XNBK"u8.ToArray();
    private static readonly byte[] MagicV2 = "XNB2"u8.ToArray();
    private const int SaltLen = 16;
    private const int NonceLen = 12;
    private const int TagLen = 16;
    private const int KeyLen = 32;
    private const int LegacyIterationsV1 = 100_000;
    private const int IterationsV2 = Pbkdf2PasswordHasher.DefaultIterations;
    private static readonly int HeaderLen = MagicV2.Length + SaltLen + NonceLen + TagLen;

    public static byte[] EncryptBytes(byte[] plaintext, string passphrase)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (string.IsNullOrWhiteSpace(passphrase))
            throw new ArgumentException("Backup encryption passphrase cannot be empty.", nameof(passphrase));

        var output = new byte[HeaderLen + plaintext.Length];
        MagicV2.CopyTo(output.AsSpan(0, MagicV2.Length));
        var saltSpan = output.AsSpan(MagicV2.Length, SaltLen);
        var nonceSpan = output.AsSpan(MagicV2.Length + SaltLen, NonceLen);
        var tagSpan = output.AsSpan(MagicV2.Length + SaltLen + NonceLen, TagLen);
        var ciphertextSpan = output.AsSpan(HeaderLen);

        RandomNumberGenerator.Fill(saltSpan);
        RandomNumberGenerator.Fill(nonceSpan);

        byte[]? key = null;
        try
        {
            key = Rfc2898DeriveBytes.Pbkdf2(passphrase, saltSpan, IterationsV2, HashAlgorithmName.SHA256, KeyLen);
            using var aes = new AesGcm(key, TagLen);
            aes.Encrypt(nonceSpan, plaintext, ciphertextSpan, tagSpan);
            return output;
        }
        finally
        {
            if (key is not null)
                CryptographicOperations.ZeroMemory(key);
        }
    }

    public static byte[] DecryptBytes(byte[] encryptedData, string passphrase)
    {
        ArgumentNullException.ThrowIfNull(encryptedData);
        if (string.IsNullOrWhiteSpace(passphrase))
            throw new ArgumentException("Passphrase cannot be empty.", nameof(passphrase));

        if (encryptedData.Length < HeaderLen)
            throw new InvalidOperationException("Encrypted backup file format is invalid.");

        var magicSpan = encryptedData.AsSpan(0, MagicV2.Length);
        int iterations;
        if (magicSpan.SequenceEqual(MagicV2))
            iterations = IterationsV2;
        else if (magicSpan.SequenceEqual(LegacyMagicV1))
            iterations = LegacyIterationsV1;
        else
            throw new InvalidOperationException("Encrypted backup file format is invalid.");

        var saltSpan = encryptedData.AsSpan(MagicV2.Length, SaltLen);
        var nonceSpan = encryptedData.AsSpan(MagicV2.Length + SaltLen, NonceLen);
        var tagSpan = encryptedData.AsSpan(MagicV2.Length + SaltLen + NonceLen, TagLen);
        var ciphertextSpan = encryptedData.AsSpan(HeaderLen);

        byte[]? key = null;
        var plaintext = new byte[ciphertextSpan.Length];
        try
        {
            key = Rfc2898DeriveBytes.Pbkdf2(passphrase, saltSpan, iterations, HashAlgorithmName.SHA256, KeyLen);
            using var aes = new AesGcm(key, TagLen);
            aes.Decrypt(nonceSpan, ciphertextSpan, tagSpan, plaintext);
            return plaintext;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
        finally
        {
            if (key is not null)
                CryptographicOperations.ZeroMemory(key);
        }
    }

    public static void EncryptFile(string sourceFilePath, string destinationPath, string passphrase)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
            throw new ArgumentException("Backup encryption passphrase cannot be empty.", nameof(passphrase));

        byte[]? plaintext = null;
        try
        {
            plaintext = File.ReadAllBytes(sourceFilePath);
            var encrypted = EncryptBytes(plaintext, passphrase);
            File.WriteAllBytes(destinationPath, encrypted);
        }
        finally
        {
            if (plaintext is not null)
                CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static async Task EncryptFileAsync(string sourceFilePath, string destinationPath, string passphrase, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
            throw new ArgumentException("Backup encryption passphrase cannot be empty.", nameof(passphrase));

        byte[]? plaintext = null;
        try
        {
            plaintext = await File.ReadAllBytesAsync(sourceFilePath, cancellationToken).ConfigureAwait(false);
            var encrypted = EncryptBytes(plaintext, passphrase);
            await File.WriteAllBytesAsync(destinationPath, encrypted, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (plaintext is not null)
                CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static void DecryptFile(string encryptedFilePath, string destinationPath, string passphrase)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
            throw new ArgumentException("Passphrase cannot be empty.", nameof(passphrase));

        byte[]? plaintext = null;
        try
        {
            var raw = File.ReadAllBytes(encryptedFilePath);
            plaintext = DecryptBytes(raw, passphrase);
            File.WriteAllBytes(destinationPath, plaintext);
        }
        finally
        {
            if (plaintext is not null)
                CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static async Task DecryptFileAsync(string encryptedFilePath, string destinationPath, string passphrase, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
            throw new ArgumentException("Passphrase cannot be empty.", nameof(passphrase));

        byte[]? plaintext = null;
        try
        {
            var raw = await File.ReadAllBytesAsync(encryptedFilePath, cancellationToken).ConfigureAwait(false);
            plaintext = DecryptBytes(raw, passphrase);
            await File.WriteAllBytesAsync(destinationPath, plaintext, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (plaintext is not null)
                CryptographicOperations.ZeroMemory(plaintext);
        }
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

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RetailPOS.Infrastructure.Security;

public sealed record FileIntegrityEntry(string FileName, string Sha256Hex);
public sealed record SignedIntegrityManifest(IReadOnlyList<FileIntegrityEntry> Entries, string SignatureBase64);
public sealed record BinaryIntegrityCheckResult(bool IsValid, IReadOnlyList<string> MismatchedFiles, IReadOnlyList<string> MissingFiles);

/// <summary>
/// Generates and verifies a SHA-256 manifest (including RSA-SHA256 signed manifests)
/// for POS executables and core DLLs so tampered or corrupted binaries are detected immediately at startup.
/// </summary>
public static class BinaryIntegrityChecker
{
    public static List<FileIntegrityEntry> GenerateManifest(string directory, IEnumerable<string> fileNames)
    {
        var entries = new List<FileIntegrityEntry>();
        foreach (var name in fileNames)
        {
            if (!TryResolveSafePath(directory, name, out var fullPath)) continue;
            if (!File.Exists(fullPath)) continue;
            entries.Add(new FileIntegrityEntry(name, ComputeSha256Hex(fullPath)));
        }
        return entries;
    }

    public static void SaveManifest(string manifestPath, IReadOnlyList<FileIntegrityEntry> entries)
    {
        var json = JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(manifestPath, json);
    }

    public static void SaveSignedManifest(string manifestPath, IReadOnlyList<FileIntegrityEntry> entries, string privateKeyPem)
    {
        if (string.IsNullOrWhiteSpace(privateKeyPem))
            throw new ArgumentException("Private key PEM cannot be empty.", nameof(privateKeyPem));

        var canonicalEntries = entries
            .OrderBy(e => e.FileName, StringComparer.Ordinal)
            .ToList();
        var canonicalBytes = CanonicalizeEntries(canonicalEntries);

        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var signature = rsa.SignData(canonicalBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        var signed = new SignedIntegrityManifest(canonicalEntries, Convert.ToBase64String(signature));
        var json = JsonSerializer.Serialize(signed, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(manifestPath, json);
    }

    public static BinaryIntegrityCheckResult VerifyManifest(string directory, string manifestPath)
    {
        if (!File.Exists(manifestPath))
            return new BinaryIntegrityCheckResult(false, Array.Empty<string>(), Array.Empty<string>());

        List<FileIntegrityEntry>? entries;
        try
        {
            entries = JsonSerializer.Deserialize<List<FileIntegrityEntry>>(File.ReadAllText(manifestPath));
        }
        catch (JsonException)
        {
            return new BinaryIntegrityCheckResult(false, new[] { Path.GetFileName(manifestPath) }, Array.Empty<string>());
        }

        if (entries is null)
            return new BinaryIntegrityCheckResult(false, new[] { Path.GetFileName(manifestPath) }, Array.Empty<string>());

        return VerifyEntries(directory, entries);
    }

    public static BinaryIntegrityCheckResult VerifySignedManifest(string directory, string manifestPath, string publicKeyPem)
    {
        if (!File.Exists(manifestPath))
            return new BinaryIntegrityCheckResult(false, Array.Empty<string>(), Array.Empty<string>());

        if (string.IsNullOrWhiteSpace(publicKeyPem))
            return new BinaryIntegrityCheckResult(false, new[] { Path.GetFileName(manifestPath) }, Array.Empty<string>());

        try
        {
            var signed = JsonSerializer.Deserialize<SignedIntegrityManifest>(File.ReadAllText(manifestPath));
            if (signed is null || signed.Entries is null || string.IsNullOrWhiteSpace(signed.SignatureBase64))
                return new BinaryIntegrityCheckResult(false, new[] { Path.GetFileName(manifestPath) }, Array.Empty<string>());

            var canonicalBytes = CanonicalizeEntries(signed.Entries);
            var sigBytes = Convert.FromBase64String(signed.SignatureBase64.Trim());

            using var rsa = RSA.Create();
            rsa.ImportFromPem(publicKeyPem);
            if (!rsa.VerifyData(canonicalBytes, sigBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                return new BinaryIntegrityCheckResult(false, new[] { Path.GetFileName(manifestPath) }, Array.Empty<string>());

            return VerifyEntries(directory, signed.Entries);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException)
        {
            return new BinaryIntegrityCheckResult(false, new[] { Path.GetFileName(manifestPath) }, Array.Empty<string>());
        }
    }

    private static BinaryIntegrityCheckResult VerifyEntries(string directory, IReadOnlyList<FileIntegrityEntry> entries)
    {
        var mismatched = new List<string>();
        var missing = new List<string>();

        foreach (var entry in entries)
        {
            if (entry is null || !TryResolveSafePath(directory, entry.FileName, out var fullPath))
            {
                mismatched.Add(entry?.FileName ?? string.Empty);
                continue;
            }

            if (!File.Exists(fullPath))
            {
                missing.Add(entry.FileName);
                continue;
            }

            var actual = ComputeSha256Hex(fullPath);
            var expected = (entry.Sha256Hex ?? string.Empty).Trim().ToLowerInvariant();
            if (actual.Length != expected.Length ||
                !CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(actual),
                    Encoding.ASCII.GetBytes(expected)))
            {
                mismatched.Add(entry.FileName);
            }
        }

        return new BinaryIntegrityCheckResult(mismatched.Count == 0 && missing.Count == 0, mismatched, missing);
    }

    private static byte[] CanonicalizeEntries(IReadOnlyList<FileIntegrityEntry> entries)
    {
        var sorted = entries
            .OrderBy(e => e?.FileName ?? string.Empty, StringComparer.Ordinal)
            .ToList();
        return JsonSerializer.SerializeToUtf8Bytes(sorted);
    }

    internal static bool TryResolveSafePath(string directory, string? relativePath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(relativePath))
            return false;

        if (Path.IsPathRooted(relativePath) ||
            relativePath.StartsWith('/') ||
            relativePath.StartsWith('\\') ||
            (relativePath.Length >= 2 && char.IsAsciiLetter(relativePath[0]) && relativePath[1] == ':'))
        {
            return false;
        }

        var segments = relativePath.Split(new[] { '/', '\\' }, StringSplitOptions.None);
        if (segments.Any(static s => s == ".."))
            return false;

        var baseFull = Path.GetFullPath(directory);
        var basePrefix = baseFull.EndsWith(Path.DirectorySeparatorChar) || baseFull.EndsWith(Path.AltDirectorySeparatorChar)
            ? baseFull
            : baseFull + Path.DirectorySeparatorChar;

        var normalizedRelative = relativePath
            .Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar);
        var candidate = Path.GetFullPath(Path.Combine(baseFull, normalizedRelative));

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!candidate.StartsWith(basePrefix, comparison))
            return false;

        fullPath = candidate;
        return true;
    }

    public static string ComputeSha256Hex(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}

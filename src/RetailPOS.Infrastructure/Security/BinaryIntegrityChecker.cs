using System.Security.Cryptography;
using System.Text.Json;

namespace RetailPOS.Infrastructure.Security;

public sealed record FileIntegrityEntry(string FileName, string Sha256Hex);
public sealed record BinaryIntegrityCheckResult(bool IsValid, IReadOnlyList<string> MismatchedFiles, IReadOnlyList<string> MissingFiles);

/// <summary>
/// Generates and verifies a SHA-256 manifest for POS executables and core DLLs
/// so tampered or corrupted binaries are detected immediately at startup.
/// </summary>
public static class BinaryIntegrityChecker
{
    public static List<FileIntegrityEntry> GenerateManifest(string directory, IEnumerable<string> fileNames)
    {
        var entries = new List<FileIntegrityEntry>();
        foreach (var name in fileNames)
        {
            var fullPath = Path.Combine(directory, name);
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

    public static BinaryIntegrityCheckResult VerifyManifest(string directory, string manifestPath)
    {
        if (!File.Exists(manifestPath))
            return new BinaryIntegrityCheckResult(true, Array.Empty<string>(), Array.Empty<string>());

        var entries = JsonSerializer.Deserialize<List<FileIntegrityEntry>>(File.ReadAllText(manifestPath))
                      ?? new List<FileIntegrityEntry>();

        var mismatched = new List<string>();
        var missing = new List<string>();

        foreach (var entry in entries)
        {
            var fullPath = Path.Combine(directory, entry.FileName);
            if (!File.Exists(fullPath))
            {
                missing.Add(entry.FileName);
                continue;
            }

            var actual = ComputeSha256Hex(fullPath);
            if (!string.Equals(actual, entry.Sha256Hex, StringComparison.OrdinalIgnoreCase))
                mismatched.Add(entry.FileName);
        }

        return new BinaryIntegrityCheckResult(mismatched.Count == 0 && missing.Count == 0, mismatched, missing);
    }

    public static string ComputeSha256Hex(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}

using System.Security.Cryptography;
using System.Text;

namespace RetailPOS.Updater.Verification;

public sealed record UpdateManifest(
    string Product,
    string Channel,
    string LatestVersion,
    string MinimumVersion,
    string ReleaseNotes,
    string PackageUrl,
    string Sha256,
    string Signature);

public static class PackageVerifier
{
    private const int StreamBufferSize = 81920;

    public static string ComputeSha256Hex(byte[] data)
    {
        var hash = SHA256.HashData(data);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static byte[] ComputeSha256Hash(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return SHA256.HashData(stream);
    }

    public static byte[] ComputeSha256HashFromFile(string packagePath)
    {
        using var stream = new FileStream(
            packagePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: StreamBufferSize,
            FileOptions.SequentialScan);
        return SHA256.HashData(stream);
    }

    public static string ComputeSha256HexFromFile(string packagePath)
    {
        var hash = ComputeSha256HashFromFile(packagePath);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool VerifyHash(ReadOnlySpan<byte> hashBytes, string expectedSha256Hex)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256Hex))
            return false;
        var actual = Convert.ToHexString(hashBytes).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(actual),
            Encoding.ASCII.GetBytes(expectedSha256Hex.Trim().ToLowerInvariant()));
    }

    public static bool VerifyPackageHash(byte[] packageBytes, string expectedSha256Hex)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256Hex))
            return false;
        return VerifyHash(SHA256.HashData(packageBytes), expectedSha256Hex);
    }

    public static bool VerifyPackageHashFromFile(string packagePath, string expectedSha256Hex)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256Hex) || !File.Exists(packagePath))
            return false;
        var hash = ComputeSha256HashFromFile(packagePath);
        return VerifyHash(hash, expectedSha256Hex);
    }

    public static bool VerifySignatureFromHash(ReadOnlySpan<byte> hashBytes, string signatureBase64, string publicKeyPem)
    {
        if (string.IsNullOrWhiteSpace(signatureBase64) || string.IsNullOrWhiteSpace(publicKeyPem))
            return false;

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(publicKeyPem);
            var sig = Convert.FromBase64String(signatureBase64.Trim());
            return rsa.VerifyHash(hashBytes, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch
        {
            return false;
        }
    }

    public static bool VerifySignature(byte[] packageBytes, string signatureBase64, string publicKeyPem)
    {
        if (string.IsNullOrWhiteSpace(signatureBase64) || string.IsNullOrWhiteSpace(publicKeyPem))
            return false;

        return VerifySignatureFromHash(SHA256.HashData(packageBytes), signatureBase64, publicKeyPem);
    }

    public static bool VerifySignatureFromFile(string packagePath, string signatureBase64, string publicKeyPem)
    {
        if (string.IsNullOrWhiteSpace(signatureBase64) || string.IsNullOrWhiteSpace(publicKeyPem) || !File.Exists(packagePath))
            return false;

        var hash = ComputeSha256HashFromFile(packagePath);
        return VerifySignatureFromHash(hash, signatureBase64, publicKeyPem);
    }
}

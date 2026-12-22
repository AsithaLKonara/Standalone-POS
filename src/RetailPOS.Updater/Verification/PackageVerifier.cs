using System.Security.Cryptography;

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
    public static string ComputeSha256Hex(byte[] data)
    {
        var hash = SHA256.HashData(data);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool VerifyPackageHash(byte[] packageBytes, string expectedSha256Hex)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256Hex))
            return false;
        var actual = ComputeSha256Hex(packageBytes);
        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(actual),
            System.Text.Encoding.ASCII.GetBytes(expectedSha256Hex.Trim().ToLowerInvariant()));
    }

    public static bool VerifySignature(byte[] packageBytes, string signatureBase64, string publicKeyPem)
    {
        if (string.IsNullOrWhiteSpace(signatureBase64) || string.IsNullOrWhiteSpace(publicKeyPem))
            return false;

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(publicKeyPem);
            var sig = Convert.FromBase64String(signatureBase64);
            return rsa.VerifyData(packageBytes, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch
        {
            return false;
        }
    }
}

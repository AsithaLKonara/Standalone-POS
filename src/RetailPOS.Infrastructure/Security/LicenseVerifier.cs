using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RetailPOS.Infrastructure.Security;

public sealed record LicensePayload(
    string Product,
    string CustomerName,
    string Edition,
    string InstallationId,
    DateTime IssuedAtUtc);

public sealed record SignedLicenseFile(string PayloadBase64, string SignatureBase64);

public sealed record LicenseVerificationResult(bool IsValid, string? Error, LicensePayload? Payload);

/// <summary>
/// Offline-first lifetime license verifier using RSA-SHA256 digital signatures.
/// No internet access required and no expiry-based blocking of customer transactions.
/// </summary>
public sealed class LicenseVerifier
{
    public const string ExpectedProduct = "XONIT-RETAIL-POS";
    private readonly string _publicKeyPem;

    public LicenseVerifier(string publicKeyPem)
    {
        _publicKeyPem = publicKeyPem;
    }

    public LicenseVerificationResult Verify(string licenseJson, string expectedInstallationId)
    {
        try
        {
            var signed = JsonSerializer.Deserialize<SignedLicenseFile>(licenseJson);
            if (signed is null || string.IsNullOrWhiteSpace(signed.PayloadBase64) || string.IsNullOrWhiteSpace(signed.SignatureBase64))
                return new LicenseVerificationResult(false, "License file is malformed.", null);

            var payloadBytes = Convert.FromBase64String(signed.PayloadBase64);
            var sigBytes = Convert.FromBase64String(signed.SignatureBase64);

            using var rsa = RSA.Create();
            rsa.ImportFromPem(_publicKeyPem);

            var signatureValid = rsa.VerifyData(payloadBytes, sigBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            if (!signatureValid)
                return new LicenseVerificationResult(false, "License digital signature is invalid.", null);

            var payload = JsonSerializer.Deserialize<LicensePayload>(Encoding.UTF8.GetString(payloadBytes));
            if (payload is null)
                return new LicenseVerificationResult(false, "License payload could not be parsed.", null);

            if (!string.Equals(payload.Product, ExpectedProduct, StringComparison.Ordinal))
                return new LicenseVerificationResult(false, "License is for a different product.", null);

            if (!string.Equals(payload.InstallationId, expectedInstallationId, StringComparison.OrdinalIgnoreCase))
                return new LicenseVerificationResult(false, "License is bound to a different installation ID.", null);

            return new LicenseVerificationResult(true, null, payload);
        }
        catch (Exception ex)
        {
            return new LicenseVerificationResult(false, ex.Message, null);
        }
    }

    public static string SignLicenseForProvisioning(LicensePayload payload, string privateKeyPem)
    {
        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var signature = rsa.SignData(payloadBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return JsonSerializer.Serialize(new SignedLicenseFile(
            Convert.ToBase64String(payloadBytes),
            Convert.ToBase64String(signature)));
    }
}

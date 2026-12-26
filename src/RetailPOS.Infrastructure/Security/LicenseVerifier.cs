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
/// Supports both compact copy-pasteable activation codes ("XONIT1.&lt;payload&gt;.&lt;sig&gt;")
/// and legacy JSON SignedLicenseFile format. No internet required and no expiry lockouts.
/// </summary>
public sealed class LicenseVerifier
{
    public const string ExpectedProduct = "XONIT-RETAIL-POS";
    public const string CodePrefix = "XONIT1";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string _publicKeyPem;

    public LicenseVerifier(string publicKeyPem)
    {
        _publicKeyPem = publicKeyPem;
    }

    /// <summary>
    /// Verifies either a compact "XONIT1.&lt;b64url&gt;.&lt;b64url&gt;" activation code or JSON license file.
    /// </summary>
    public LicenseVerificationResult Verify(string licenseCodeOrJson, string expectedDeviceCode)
    {
        if (string.IsNullOrWhiteSpace(licenseCodeOrJson))
            return new LicenseVerificationResult(false, "Please enter an activation code.", null);

        var trimmed = licenseCodeOrJson.Trim();

        try
        {
            byte[] payloadBytes;
            byte[] sigBytes;

            if (trimmed.StartsWith($"{CodePrefix}.", StringComparison.Ordinal))
            {
                // Strip any whitespace/newlines inserted when copying from chat/email
                var compact = new string(trimmed.Where(c => !char.IsWhiteSpace(c)).ToArray());
                var parts = compact.Split('.');
                if (parts.Length != 3)
                    return new LicenseVerificationResult(false, "Activation code format is invalid.", null);

                payloadBytes = Base64UrlDecode(parts[1]);
                sigBytes = Base64UrlDecode(parts[2]);
            }
            else
            {
                var signed = JsonSerializer.Deserialize<SignedLicenseFile>(trimmed, JsonOptions);
                if (signed is null || string.IsNullOrWhiteSpace(signed.PayloadBase64) || string.IsNullOrWhiteSpace(signed.SignatureBase64))
                    return new LicenseVerificationResult(false, "License file or activation code is malformed.", null);

                payloadBytes = Convert.FromBase64String(signed.PayloadBase64);
                sigBytes = Convert.FromBase64String(signed.SignatureBase64);
            }

            using var rsa = RSA.Create();
            rsa.ImportFromPem(_publicKeyPem);

            var signatureValid = rsa.VerifyData(payloadBytes, sigBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            if (!signatureValid)
                return new LicenseVerificationResult(false, "Invalid license signature. This code may be tampered or issued with a different key.", null);

            var payload = JsonSerializer.Deserialize<LicensePayload>(Encoding.UTF8.GetString(payloadBytes), JsonOptions);
            if (payload is null)
                return new LicenseVerificationResult(false, "License payload could not be parsed.", null);

            if (!string.Equals(payload.Product, ExpectedProduct, StringComparison.Ordinal))
                return new LicenseVerificationResult(false, "This license is for a different product.", null);

            var actualDevice = DeviceFingerprint.NormalizeDeviceCode(payload.InstallationId);
            var expectedDevice = DeviceFingerprint.NormalizeDeviceCode(expectedDeviceCode);

            if (!string.Equals(actualDevice, expectedDevice, StringComparison.OrdinalIgnoreCase))
                return new LicenseVerificationResult(
                    false,
                    $"This license is bound to another device ({actualDevice}). Current device code is {expectedDevice}. Please request a new license key for this computer.",
                    null);

            return new LicenseVerificationResult(true, null, payload);
        }
        catch (Exception ex)
        {
            return new LicenseVerificationResult(false, $"License verification failed: {ex.Message}", null);
        }
    }

    public static string SignActivationCodeForProvisioning(LicensePayload payload, string privateKeyPem)
    {
        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var signature = rsa.SignData(payloadBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{CodePrefix}.{Base64UrlEncode(payloadBytes)}.{Base64UrlEncode(signature)}";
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

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static byte[] Base64UrlDecode(string input)
    {
        var s = input.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }
        return Convert.FromBase64String(s);
    }
}

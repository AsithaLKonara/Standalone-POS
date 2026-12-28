using System.Security.Cryptography;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class DeviceLicensingTests
{
    [Fact]
    public void DeviceFingerprint_ProducesStableFormattedDeviceCode()
    {
        var code1 = DeviceFingerprint.FormatFromRawSeed("WIN-GUID=1234-ABCD|SYS-UUID=9999");
        var code2 = DeviceFingerprint.FormatFromRawSeed("win-guid=1234-abcd|sys-uuid=9999");
        var other = DeviceFingerprint.FormatFromRawSeed("WIN-GUID=DIFFERENT-PC");

        Assert.StartsWith("XDEV-", code1);
        Assert.Equal(24, code1.Length); // XDEV-XXXX-XXXX-XXXX-XXXX
        Assert.Equal(code1, code2);
        Assert.NotEqual(code1, other);

        var live = DeviceFingerprint.GetCurrentDeviceCode();
        Assert.StartsWith("XDEV-", live);
        Assert.Equal(24, live.Length);
    }

    [Fact]
    public void LicenseVerifier_AcceptsCompactCode_AndBlocksDifferentComputerOrTampering()
    {
        using var rsa = RSA.Create(2048);
        var pubPem = rsa.ExportSubjectPublicKeyInfoPem();
        var privPem = rsa.ExportPkcs8PrivateKeyPem();

        var pcA = DeviceFingerprint.FormatFromRawSeed("COMPUTER-A");
        var pcB = DeviceFingerprint.FormatFromRawSeed("COMPUTER-B");

        var payload = new LicensePayload(
            LicenseVerifier.ExpectedProduct,
            "City Super Mart",
            "Lifetime Standard",
            pcA,
            DateTime.UtcNow);

        var code = LicenseVerifier.SignActivationCodeForProvisioning(payload, privPem);
        Assert.StartsWith("XONIT1.", code);

        var verifier = new LicenseVerifier(pubPem);

        // Valid on Computer A (even with whitespace/newlines from WhatsApp/email copy)
        var ok = verifier.Verify($"{code[..20]}\n{code[20..]}", pcA);
        Assert.True(ok.IsValid);
        Assert.Equal("City Super Mart", ok.Payload!.CustomerName);
        Assert.Equal("Lifetime Standard", ok.Payload.Edition);

        // Rejected when copied to Computer B
        var wrongDevice = verifier.Verify(code, pcB);
        Assert.False(wrongDevice.IsValid);
        Assert.Contains("another device", wrongDevice.Error, StringComparison.OrdinalIgnoreCase);

        // Rejected when tampered (mutate a middle signature character so real bytes change, not base64 padding bits)
        var mid = code.Length / 2 + 10;
        var flipped = code[mid] == 'A' ? 'B' : 'A';
        var tampered = verifier.Verify(code[..mid] + flipped + code[(mid + 1)..], pcA);
        Assert.False(tampered.IsValid);
    }

    [Fact]
    public void EmbeddedPublicKey_IsConfigured()
    {
        Assert.True(LicensePublicKey.IsConfigured);
        Assert.Contains("BEGIN PUBLIC KEY", LicensePublicKey.Pem, StringComparison.Ordinal);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(LicensePublicKey.Pem);
        Assert.Equal(2048, rsa.KeySize);
    }

    [Fact]
    public void LicenseVerifier_RejectsLicensesSignedByMismatchedOrUntrustedKey()
    {
        using var trustedRsa = RSA.Create(2048);
        using var untrustedRsa = RSA.Create(2048);

        var trustedPublicPem = trustedRsa.ExportSubjectPublicKeyInfoPem();
        var untrustedPrivatePem = untrustedRsa.ExportPkcs8PrivateKeyPem();

        var deviceCode = DeviceFingerprint.FormatFromRawSeed("SEC-001-DEVICE");
        var payload = new LicensePayload(
            LicenseVerifier.ExpectedProduct,
            "Untrusted Store",
            "Lifetime Enterprise",
            deviceCode,
            DateTime.UtcNow);

        var compactCode = LicenseVerifier.SignActivationCodeForProvisioning(payload, untrustedPrivatePem);
        var jsonLicense = LicenseVerifier.SignLicenseForProvisioning(payload, untrustedPrivatePem);

        // Must fail against a different RSA public key
        var trustedVerifier = new LicenseVerifier(trustedPublicPem);
        var compactResult = trustedVerifier.Verify(compactCode, deviceCode);
        Assert.False(compactResult.IsValid);
        Assert.Null(compactResult.Payload);
        Assert.Contains("signature", compactResult.Error, StringComparison.OrdinalIgnoreCase);

        var jsonResult = trustedVerifier.Verify(jsonLicense, deviceCode);
        Assert.False(jsonResult.IsValid);
        Assert.Null(jsonResult.Payload);
        Assert.Contains("signature", jsonResult.Error, StringComparison.OrdinalIgnoreCase);

        // Must also fail against the embedded production LicensePublicKey
        Assert.True(LicensePublicKey.IsConfigured);
        var embeddedVerifier = new LicenseVerifier(LicensePublicKey.Pem);
        var embeddedResult = embeddedVerifier.Verify(compactCode, deviceCode);
        Assert.False(embeddedResult.IsValid);
        Assert.Null(embeddedResult.Payload);
    }

    [Fact]
    public void UpdatePublicKey_IsConfiguredAndDistinctFromLicenseKey()
    {
        Assert.True(UpdatePublicKey.IsConfigured);
        Assert.NotEqual(LicensePublicKey.Pem.Trim(), UpdatePublicKey.Pem.Trim());
        using var rsa = RSA.Create();
        rsa.ImportFromPem(UpdatePublicKey.Pem);
        Assert.Equal(2048, rsa.KeySize);
    }
}

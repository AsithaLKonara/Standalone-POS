using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Unit;

public sealed class SecurityHardeningTests
{
    [Fact]
    public async Task Sec003_DeviceFingerprint_GetCurrentDeviceCode_CompletesWithoutDeadlock()
    {
        var code1 = await Task.Run(DeviceFingerprint.GetCurrentDeviceCode).WaitAsync(TimeSpan.FromSeconds(10));
        var code2 = await Task.Run(DeviceFingerprint.GetCurrentDeviceCode).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.StartsWith("XDEV-", code1);
        Assert.Equal(24, code1.Length);
        Assert.Equal(code1, code2);
    }

    [Fact]
    public void Sec004_DpapiSecretProtector_RoundTrips_PassesThroughPlaintext_AndHandlesCorruptBlobs()
    {
        var protector = new DpapiSecretProtector();

        // Empty round-trip
        Assert.Equal(string.Empty, protector.Protect(string.Empty));
        Assert.Equal(string.Empty, protector.Unprotect(string.Empty));

        // Secret protection never stores plaintext and round-trips cleanly
        const string secret = "oauth2-refresh-token-සිංහල-!@#123";
        var protectedBlob = protector.Protect(secret);
        Assert.NotEqual(secret, protectedBlob);
        Assert.DoesNotContain(secret, protectedBlob, StringComparison.Ordinal);
        Assert.True(
            protectedBlob.StartsWith("DPAPI:", StringComparison.Ordinal) ||
            protectedBlob.StartsWith("XSEC:", StringComparison.Ordinal));
        Assert.Equal(secret, protector.Unprotect(protectedBlob));

        // Legacy unprefixed plaintext passes through unchanged
        Assert.Equal("legacy-plain-client-secret", protector.Unprotect("legacy-plain-client-secret"));

        // Corrupted or undecryptable prefixed blobs return string.Empty without throwing
        Assert.Equal(string.Empty, protector.Unprotect("XSEC:not-valid-base64!!!"));
        Assert.Equal(string.Empty, protector.Unprotect("XSEC:" + Convert.ToBase64String(new byte[48])));
        Assert.Equal(string.Empty, protector.Unprotect("XSEC:" + Convert.ToBase64String(new byte[8])));
        Assert.Equal(string.Empty, protector.Unprotect("DPAPI:corrupted-base64!!!"));
    }
}

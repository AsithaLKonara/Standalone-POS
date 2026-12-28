using System.Security.Cryptography;
using System.Text;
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
    public void Sec005_DeviceFingerprint_GetDeviceFingerprintInfo_ExposesLowEntropyFallbackFlag()
    {
        var info = DeviceFingerprint.GetDeviceFingerprintInfo();

        Assert.StartsWith("XDEV-", info.Fingerprint);
        Assert.Equal(24, info.Fingerprint.Length);
        Assert.Equal(DeviceFingerprint.LastProbeUsedLowEntropyFallback, info.IsLowEntropyFallback);
    }

    [Fact]
    public async Task Sec006_EncryptedBackupService_UsesXnb2_RoundTripsSyncAndAsync_AndDecryptsLegacyXnbk()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"xonit_sec006_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            const string passphrase = "StrongBackupPassword!2026";
            var originalBytes = RandomNumberGenerator.GetBytes(2048);

            // 1. Magic header "XNB2"
            var encryptedBytes = EncryptedBackupService.EncryptBytes(originalBytes, passphrase);
            Assert.Equal("XNB2", Encoding.ASCII.GetString(encryptedBytes, 0, 4));
            Assert.Equal(originalBytes, EncryptedBackupService.DecryptBytes(encryptedBytes, passphrase));

            // 2. Sync and async file round-trips
            var srcPath = Path.Combine(tempDir, "source.db");
            var encSync = Path.Combine(tempDir, "sync.xnb2");
            var decSync = Path.Combine(tempDir, "dec_sync.db");
            var encAsync = Path.Combine(tempDir, "async.xnb2");
            var decAsync = Path.Combine(tempDir, "dec_async.db");
            await File.WriteAllBytesAsync(srcPath, originalBytes);

            EncryptedBackupService.EncryptFile(srcPath, encSync, passphrase);
            Assert.Equal("XNB2", Encoding.ASCII.GetString(await File.ReadAllBytesAsync(encSync), 0, 4));
            EncryptedBackupService.DecryptFile(encSync, decSync, passphrase);
            Assert.Equal(originalBytes, await File.ReadAllBytesAsync(decSync));

            await EncryptedBackupService.EncryptFileAsync(srcPath, encAsync, passphrase);
            await EncryptedBackupService.DecryptFileAsync(encAsync, decAsync, passphrase);
            Assert.Equal(originalBytes, await File.ReadAllBytesAsync(decAsync));

            // 3. Decrypt legacy "XNBK" (100,000 PBKDF2 iterations) payload
            var legacyBlob = BuildLegacyXnbkBlob(originalBytes, passphrase);
            Assert.Equal(originalBytes, EncryptedBackupService.DecryptBytes(legacyBlob, passphrase));
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }

    private static byte[] BuildLegacyXnbkBlob(byte[] plaintext, string passphrase)
    {
        var legacyBlob = new byte[4 + 16 + 12 + 16 + plaintext.Length];
        "XNBK"u8.CopyTo(legacyBlob.AsSpan(0, 4));
        var salt = legacyBlob.AsSpan(4, 16);
        var nonce = legacyBlob.AsSpan(20, 12);
        var tag = legacyBlob.AsSpan(32, 16);
        var cipher = legacyBlob.AsSpan(48);
        RandomNumberGenerator.Fill(salt);
        RandomNumberGenerator.Fill(nonce);
        var legacyKey = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, 100_000, HashAlgorithmName.SHA256, 32);
        using var aes = new AesGcm(legacyKey, 16);
        aes.Encrypt(nonce, plaintext, cipher, tag);
        return legacyBlob;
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

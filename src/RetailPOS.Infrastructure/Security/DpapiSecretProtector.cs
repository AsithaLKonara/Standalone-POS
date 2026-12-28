using System.Security.Cryptography;
using System.Text;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Infrastructure.Security;

/// <summary>
/// Protects sensitive configuration secrets (such as OAuth client secrets and refresh tokens)
/// using Windows DPAPI (CurrentUser scope) on Windows and an authenticated AES-256-GCM
/// user/machine-scoped fallback on non-Windows platforms.
/// </summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    private const string DpapiPrefix = "DPAPI:";
    private const string FallbackPrefix = "XSEC:";
    private const int NonceLen = 12;
    private const int TagLen = 16;

    private static readonly byte[] DpapiEntropy = "XONIT-RetailPOS-Secret-v1"u8.ToArray();
    private static readonly byte[] FallbackAad = "XONIT-RetailPOS-XSEC-v1"u8.ToArray();

    public string Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext))
            return string.Empty;

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);

        if (OperatingSystem.IsWindows())
        {
            var protectedBytes = ProtectedData.Protect(plainBytes, DpapiEntropy, DataProtectionScope.CurrentUser);
            return DpapiPrefix + Convert.ToBase64String(protectedBytes);
        }

        var key = DeriveFallbackKey();
        var nonce = RandomNumberGenerator.GetBytes(NonceLen);
        var ciphertext = new byte[plainBytes.Length];
        var tag = new byte[TagLen];

        using (var aes = new AesGcm(key, TagLen))
        {
            aes.Encrypt(nonce, plainBytes, ciphertext, tag, FallbackAad);
        }

        var payload = new byte[NonceLen + TagLen + ciphertext.Length];
        Buffer.BlockCopy(nonce, 0, payload, 0, NonceLen);
        Buffer.BlockCopy(tag, 0, payload, NonceLen, TagLen);
        Buffer.BlockCopy(ciphertext, 0, payload, NonceLen + TagLen, ciphertext.Length);

        return FallbackPrefix + Convert.ToBase64String(payload);
    }

    public string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored))
            return string.Empty;

        if (stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
        {
            if (!OperatingSystem.IsWindows())
                return string.Empty;

            try
            {
                var protectedBytes = Convert.FromBase64String(stored[DpapiPrefix.Length..]);
                var plainBytes = ProtectedData.Unprotect(protectedBytes, DpapiEntropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plainBytes);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return string.Empty;
            }
        }

        if (stored.StartsWith(FallbackPrefix, StringComparison.Ordinal))
        {
            try
            {
                var payload = Convert.FromBase64String(stored[FallbackPrefix.Length..]);
                if (payload.Length < NonceLen + TagLen)
                    return string.Empty;

                var nonce = payload.AsSpan(0, NonceLen);
                var tag = payload.AsSpan(NonceLen, TagLen);
                var ciphertext = payload.AsSpan(NonceLen + TagLen);
                var plainBytes = new byte[ciphertext.Length];

                var key = DeriveFallbackKey();
                using var aes = new AesGcm(key, TagLen);
                aes.Decrypt(nonce, ciphertext, tag, plainBytes, FallbackAad);
                return Encoding.UTF8.GetString(plainBytes);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return string.Empty;
            }
        }

        // Legacy plaintext values without prefix pass through unchanged.
        return stored;
    }

    private static byte[] DeriveFallbackKey()
    {
        var seed = $"XONIT-POS-XSEC-v1:{Environment.UserName}:{Environment.MachineName}";
        return SHA256.HashData(Encoding.UTF8.GetBytes(seed));
    }
}

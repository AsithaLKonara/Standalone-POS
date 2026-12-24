using System.Security.Cryptography;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Infrastructure.Security;

public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    public const int DefaultIterations = 210_000;
    private const int SaltSizeBytes = 16;
    private const int KeySizeBytes = 32;

    private readonly int _iterations;

    public Pbkdf2PasswordHasher(int iterations = DefaultIterations)
    {
        if (iterations < 10_000)
            throw new ArgumentOutOfRangeException(nameof(iterations), "Iterations must be at least 10,000.");
        _iterations = iterations;
    }

    public PasswordHashResult HashSecret(string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);

        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(secret, salt, _iterations, HashAlgorithmName.SHA256, KeySizeBytes);

        return new PasswordHashResult(
            Convert.ToBase64String(hash),
            Convert.ToBase64String(salt),
            _iterations);
    }

    public bool VerifySecret(string secret, string hashBase64, string saltBase64, int iterations)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(hashBase64) || string.IsNullOrEmpty(saltBase64) || iterations <= 0)
            return false;

        try
        {
            var salt = Convert.FromBase64String(saltBase64);
            var expectedHash = Convert.FromBase64String(hashBase64);
            var actualHash = Rfc2898DeriveBytes.Pbkdf2(secret, salt, iterations, HashAlgorithmName.SHA256, expectedHash.Length);

            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public string GenerateRecoveryCode()
    {
        // Format: XXXX-XXXX-XXXX-XXXX (16 uppercase hex chars from CSPRNG)
        var bytes = RandomNumberGenerator.GetBytes(8);
        var hex = Convert.ToHexString(bytes);
        return $"{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
    }
}

namespace RetailPOS.Core.Interfaces;

public sealed record PasswordHashResult(string HashBase64, string SaltBase64, int Iterations);

public interface IPasswordHasher
{
    PasswordHashResult HashSecret(string secret);
    bool VerifySecret(string secret, string hashBase64, string saltBase64, int iterations);
    string GenerateRecoveryCode();
}

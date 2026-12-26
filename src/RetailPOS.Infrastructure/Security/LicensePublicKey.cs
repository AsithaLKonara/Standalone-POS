namespace RetailPOS.Infrastructure.Security;

/// <summary>
/// Embedded RSA-2048 PUBLIC key used exclusively for offline license verification.
/// The matching PRIVATE key lives ONLY on the developer's Mac inside
/// ~/Library/Application Support/XONIT/LicenseGenerator/ and must NEVER be committed to git.
/// </summary>
public static class LicensePublicKey
{
    public const string Pem = """
        -----BEGIN PUBLIC KEY-----
        MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA05sspR2L0UI5hqvAk8fx
        o3WdLywJ0mqAujGXEBh5PFKI6s6mLm2cbrBKmuLNSgR4SsTZOY60fO2yujwulTqD
        lk2Je1Y3ZxvCCZ6rQ8XgWrhBsmRvDHqORAzXfATlqJpcKAlM9YTqCSEg2pY6kUkj
        aenyAs/AjiEH5uPOauHYKH+/B0iwkUMvTuK+NrKChpSu5DdOEEXenZKZq+ezyX43
        kxPTNqHab3aTD5K7BN0TwiOcHaGxj7Vojmt40fi7CSebeoHVY5UGpyByceDhrhCF
        Wv9ckH/TOEMIIvqIEHeXy7U9Q77zb5Hdc7FY0NaKKAgJ9fndmFgQLnzxnyVskYpk
        gwIDAQAB
        -----END PUBLIC KEY-----
        """;

    public static bool IsConfigured => !Pem.Contains("REPLACE_WITH_PUBLIC_KEY", StringComparison.Ordinal);
}

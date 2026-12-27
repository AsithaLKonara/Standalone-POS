namespace RetailPOS.Infrastructure.Security;

/// <summary>
/// Embedded RSA-2048 PUBLIC key used EXCLUSIVELY for verifying signed software update packages.
/// Deliberately separate from <see cref="LicensePublicKey"/> for key-compromise isolation.
/// The matching PRIVATE key lives ONLY on the developer's Mac inside
/// ~/Library/Application Support/XONIT/ReleaseSigning/update_private_key.pem and must NEVER be committed to git.
/// </summary>
public static class UpdatePublicKey
{
    public const string Pem = """
        -----BEGIN PUBLIC KEY-----
        MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA05zQVjJSzKuBf8+90BoA
        m2gUR/TScsH/xC0f0bIp4SS0aoTJLzzT8gzUj8WK44gU9dtKK5V+YDZJtSTWJVku
        8oR+4ptpNHKU9pDuxxDOy8/kXRNgsacvpFGbwgW/5/9B/u5TRbBQam8mpeP5y5Lt
        xRsQ5+w48u72tffYM8XxlG18Pzt1jbtwSFZ5O4jxT68en/ZiY2aUJrwFuSYWEwgM
        TuS6qPaFC2ZxTQmxpv0zr2os5QdWRGsA6Z91kpQlRrgP5PwegNYf1JU3OD9uhEK7
        h9tunAGwgUVzqgc0Dz60wveVLGLC+EB1Ga/qaSfF6Ucj1MI9Xtxry7jzEbVXOPRJ
        jQIDAQAB
        -----END PUBLIC KEY-----
        """;

    public static bool IsConfigured => !Pem.Contains("REPLACE_WITH_PUBLIC_KEY", StringComparison.Ordinal);
}

using System.Security.Cryptography;
using System.Text.Json;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class BinaryIntegrityTests : IDisposable
{
    private readonly string _tempDir;

    public BinaryIntegrityTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_integrity_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void VerifyManifest_PassesForUnchanged_DetectsTamperedAndMissing()
    {
        var dllA = Path.Combine(_tempDir, "core.dll");
        var dllB = Path.Combine(_tempDir, "app.dll");
        File.WriteAllText(dllA, "original-core");
        File.WriteAllText(dllB, "original-app");

        var manifestPath = Path.Combine(_tempDir, "integrity.manifest.json");
        var entries = BinaryIntegrityChecker.GenerateManifest(_tempDir, new[] { "core.dll", "app.dll" });
        BinaryIntegrityChecker.SaveManifest(manifestPath, entries);

        var ok = BinaryIntegrityChecker.VerifyManifest(_tempDir, manifestPath);
        Assert.True(ok.IsValid);
        Assert.Empty(ok.MismatchedFiles);
        Assert.Empty(ok.MissingFiles);

        // Tamper core.dll and delete app.dll
        File.WriteAllText(dllA, "tampered-core");
        File.Delete(dllB);

        var failed = BinaryIntegrityChecker.VerifyManifest(_tempDir, manifestPath);
        Assert.False(failed.IsValid);
        Assert.Contains("core.dll", failed.MismatchedFiles);
        Assert.Contains("app.dll", failed.MissingFiles);
    }

    [Fact]
    public void VerifyManifest_ReturnsInvalidWhenMissing_AndRejectsTraversalAndRootedPaths()
    {
        var missingResult = BinaryIntegrityChecker.VerifyManifest(_tempDir, Path.Combine(_tempDir, "nonexistent.manifest.json"));
        Assert.False(missingResult.IsValid);

        // Create a real file outside _tempDir to prove traversal entries cannot resolve and pass
        var appDir = Path.Combine(_tempDir, "app");
        Directory.CreateDirectory(appDir);
        var outsideFile = Path.Combine(_tempDir, "outside.dll");
        File.WriteAllText(outsideFile, "outside-payload");
        var outsideHash = BinaryIntegrityChecker.ComputeSha256Hex(outsideFile);

        var traversalManifest = Path.Combine(appDir, "traversal.manifest.json");
        BinaryIntegrityChecker.SaveManifest(traversalManifest, new[]
        {
            new FileIntegrityEntry("../outside.dll", outsideHash),
            new FileIntegrityEntry(@"sub\..\..\outside.dll", outsideHash),
            new FileIntegrityEntry(outsideFile, outsideHash) // rooted path
        });

        var result = BinaryIntegrityChecker.VerifyManifest(appDir, traversalManifest);
        Assert.False(result.IsValid);
        Assert.Contains("../outside.dll", result.MismatchedFiles);
        Assert.Contains(@"sub\..\..\outside.dll", result.MismatchedFiles);
        Assert.Contains(outsideFile, result.MismatchedFiles);
    }

    [Fact]
    public void IntegrityManifestVerifier_RejectsPathTraversalEntries()
    {
        var appDir = Path.Combine(_tempDir, "install");
        Directory.CreateDirectory(appDir);
        var outsideFile = Path.Combine(_tempDir, "secret.txt");
        File.WriteAllText(outsideFile, "secret");
        var outsideHash = BinaryIntegrityChecker.ComputeSha256Hex(outsideFile);

        var maliciousJson = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["../secret.txt"] = outsideHash,
            [outsideFile] = outsideHash
        });

        var res = IntegrityManifestVerifier.VerifyManifest(appDir, maliciousJson);
        Assert.False(res.IsValid);
        Assert.Contains(res.Mismatches, m => m.Contains("../secret.txt", StringComparison.Ordinal));
        Assert.Contains(res.Mismatches, m => m.Contains(outsideFile, StringComparison.Ordinal));
    }

    [Fact]
    public void SaveAndVerifySignedManifest_EnforcesRsaSignatureAndDetectsTampering()
    {
        using var rsa = RSA.Create(2048);
        using var otherRsa = RSA.Create(2048);
        var pubPem = rsa.ExportSubjectPublicKeyInfoPem();
        var privPem = rsa.ExportPkcs8PrivateKeyPem();
        var otherPubPem = otherRsa.ExportSubjectPublicKeyInfoPem();

        var dllPath = Path.Combine(_tempDir, "pos.dll");
        File.WriteAllText(dllPath, "signed-binary-v1");

        var manifestPath = Path.Combine(_tempDir, "signed.manifest.json");
        var entries = BinaryIntegrityChecker.GenerateManifest(_tempDir, new[] { "pos.dll" });
        BinaryIntegrityChecker.SaveSignedManifest(manifestPath, entries, privPem);

        // Valid signature + untouched file
        Assert.True(BinaryIntegrityChecker.VerifySignedManifest(_tempDir, manifestPath, pubPem).IsValid);

        // Wrong public key
        Assert.False(BinaryIntegrityChecker.VerifySignedManifest(_tempDir, manifestPath, otherPubPem).IsValid);

        // Tampered signature in manifest JSON
        var signed = JsonSerializer.Deserialize<SignedIntegrityManifest>(File.ReadAllText(manifestPath))!;
        var sigChars = signed.SignatureBase64.ToCharArray();
        sigChars[10] = sigChars[10] == 'A' ? 'B' : 'A';
        var tamperedSigPath = Path.Combine(_tempDir, "tampered_sig.manifest.json");
        File.WriteAllText(tamperedSigPath, JsonSerializer.Serialize(signed with { SignatureBase64 = new string(sigChars) }));
        Assert.False(BinaryIntegrityChecker.VerifySignedManifest(_tempDir, tamperedSigPath, pubPem).IsValid);

        // Tampered file bytes on disk
        File.WriteAllText(dllPath, "tampered-binary");
        var tamperedFileRes = BinaryIntegrityChecker.VerifySignedManifest(_tempDir, manifestPath, pubPem);
        Assert.False(tamperedFileRes.IsValid);
        Assert.Contains("pos.dll", tamperedFileRes.MismatchedFiles);

        // Missing file
        File.Delete(dllPath);
        var missingRes = BinaryIntegrityChecker.VerifySignedManifest(_tempDir, manifestPath, pubPem);
        Assert.False(missingRes.IsValid);
        Assert.Contains("pos.dll", missingRes.MissingFiles);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }
}

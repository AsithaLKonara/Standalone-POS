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

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }
}

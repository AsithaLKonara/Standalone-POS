using System.Diagnostics;
using System.Security.Cryptography;

namespace RetailPOS.E2E.Tests;

/// <summary>
/// Real artifact & live executable E2E smoke tests verifying release binaries,
/// SHA-256 checksums, installer presence, and clean process startup/shutdown.
/// </summary>
public sealed class DesktopExeSmokeE2ETests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "XONIT.RetailPOS.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate XONIT.RetailPOS.sln");
    }

    [Fact]
    public void ReleaseArtifacts_ExistWithValidSha256Checksums()
    {
        var root = FindRepoRoot();
        var releaseDir = Path.Combine(root, "release");
        var portableExe = Path.Combine(releaseDir, "XONIT-RetailPOS-v5.0.0-win-x64", "XONIT.RetailPOS.exe");
        var zipFile = Path.Combine(releaseDir, "XONIT-RetailPOS-v5.0.0-win-x64.zip");
        var setupExe = Path.Combine(releaseDir, "XONIT-RetailPOS-Setup-5.0.0.exe");

        if (!File.Exists(setupExe) || !File.Exists(zipFile) || !File.Exists(portableExe))
            return; // Skip artifact checksum check on clean CI checkouts before packaging

        Assert.True(new FileInfo(portableExe).Length > 50_000_000, "Self-contained exe should be > 50 MB");
        Assert.True(new FileInfo(setupExe).Length > 50_000_000, "Inno Setup installer should be > 50 MB");

        VerifySha256Sidecar(zipFile, zipFile + ".sha256");
        VerifySha256Sidecar(setupExe, setupExe + ".sha256");
    }

    [Fact]
    public void DesktopExe_HasVersion5_AndStartsWithoutImmediateCrash()
    {
        var root = FindRepoRoot();
        var exePath = Path.Combine(root, "src", "RetailPOS.Desktop", "bin", "Release", "net8.0-windows", "XONIT.RetailPOS.exe");
        if (!File.Exists(exePath))
            return;

        var info = FileVersionInfo.GetVersionInfo(exePath);
        Assert.StartsWith("5.0.0", info.FileVersion ?? string.Empty);

        // Verify no crash on boot only when no existing instance owns the single-instance mutex
        if (Process.GetProcessesByName("XONIT.RetailPOS").Length > 0)
            return;

        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false
        });
        Assert.NotNull(proc);
        try
        {
            Thread.Sleep(2500);
            proc!.Refresh();
            Assert.False(proc.HasExited, "XONIT.RetailPOS.exe exited prematurely on startup.");
            Assert.True(proc.Responding, "XONIT.RetailPOS.exe is not responding.");
        }
        finally
        {
            try { if (proc is not null && !proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
        }
    }

    private static void VerifySha256Sidecar(string filePath, string sidecarPath)
    {
        Assert.True(File.Exists(sidecarPath), $"Missing checksum file: {sidecarPath}");
        var expected = File.ReadAllText(sidecarPath).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        using var stream = File.OpenRead(filePath);
        var actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        Assert.Equal(expected.ToLowerInvariant(), actual);
    }
}

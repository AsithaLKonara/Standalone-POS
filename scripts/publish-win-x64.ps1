# XONIT Retail POS v5.0.0 — Clean Windows x64 Release Packager
# Usage:
#   Framework-dependent single-file (tiny exe, requires .NET 8 Desktop Runtime):
#     .\scripts\publish-win-x64.ps1
#   Fully self-contained single-file (no .NET runtime required; downloads ~150MB win-x64 pack if uncached):
#     .\scripts\publish-win-x64.ps1 -SelfContained
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$Version = "5.4.5",
    [string]$ReleaseRoot = "release",
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

$modeTag = if ($SelfContained) { "self-contained" } else { "portable" }
$packageName = "XONIT-RetailPOS-v$Version-$Runtime"
$packageDir = Join-Path $ReleaseRoot $packageName
$zipPath = Join-Path $ReleaseRoot "$packageName.zip"
$scFlag = if ($SelfContained) { "true" } else { "false" }

Write-Host "=== Cleaning previous output at $packageDir ($modeTag) ==="
if (Test-Path $packageDir) { Remove-Item $packageDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

New-Item -ItemType Directory -Force -Path `
    $packageDir,
    (Join-Path $packageDir "app"),
    (Join-Path $packageDir "updater"),
    (Join-Path $packageDir "config"),
    (Join-Path $packageDir "docs"),
    (Join-Path $packageDir "scripts"),
    (Join-Path $packageDir "installer") | Out-Null

$r2rFlag = if ($SelfContained) { "true" } else { "false" }

Write-Host "=== Publishing XONIT.RetailPOS.exe ($modeTag single-file, $Runtime) ==="
$desktopArgs = @(
    "publish", "src/RetailPOS.Desktop/RetailPOS.Desktop.csproj",
    "-c", $Configuration,
    "-r", $Runtime,
    "--self-contained", $scFlag,
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=$scFlag",
    "-p:PublishReadyToRun=$r2rFlag",
    "-p:DebugType=None",
    "-p:DebugSymbols=false",
    "-o", $packageDir
)
if (-not $SelfContained) { $desktopArgs += "--no-restore" }
& dotnet @desktopArgs
if ($LASTEXITCODE -ne 0) { throw "Desktop publish failed with exit code $LASTEXITCODE" }

Write-Host "=== Publishing RetailPOS.Updater.exe ($modeTag single-file, $Runtime) ==="
$updaterArgs = @(
    "publish", "src/RetailPOS.Updater/RetailPOS.Updater.csproj",
    "-c", $Configuration,
    "-r", $Runtime,
    "--self-contained", $scFlag,
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:DebugType=None",
    "-p:DebugSymbols=false",
    "-o", (Join-Path $packageDir "updater")
)
if (-not $SelfContained) { $updaterArgs += "--no-restore" }
& dotnet @updaterArgs
if ($LASTEXITCODE -ne 0) { throw "Updater publish failed with exit code $LASTEXITCODE" }

Write-Host "=== Copying branding assets, docs, installer & launcher helpers ==="
Copy-Item "src/RetailPOS.Desktop/Assets/xonit_icon.ico" (Join-Path $packageDir "app\xonit_icon.ico") -Force
Copy-Item "src/RetailPOS.Desktop/Assets/xonit_logo.png" (Join-Path $packageDir "app\xonit_logo.png") -Force
Copy-Item "installer/XONIT.RetailPOS.iss" (Join-Path $packageDir "installer\XONIT.RetailPOS.iss") -Force
Copy-Item "scripts/run-watchdog.ps1" (Join-Path $packageDir "scripts\run-watchdog.ps1") -Force

$docsToCopy = @(
    "Docs/XONIT_V5_ENTERPRISE_MARKET_REPORT_AND_PLAN.md",
    "Docs/XONIT_V4_LAN_ARCHITECTURE.md",
    "Docs/Touch UIUX Plan.md",
    "Docs/QA_RELEASE_CHECKLIST.md"
)
foreach ($doc in $docsToCopy) {
    if (Test-Path $doc) {
        Copy-Item $doc (Join-Path $packageDir "docs") -Force
    }
}

@"
@echo off
start "" "%~dp0XONIT.RetailPOS.exe" --kiosk
"@ | Set-Content -Path (Join-Path $packageDir "Start-XONIT-Kiosk.bat") -Encoding ASCII

@"
# XONIT Retail POS v$Version uses an EMBEDDED RSA-2048 public key for offline
# lifetime license verification — no manual key file setup is required.
# Activation codes (XONIT1.xxx.xxx) are issued per hardware Device Code (XDEV-...).
"@ | Set-Content -Path (Join-Path $packageDir "config\README-LICENSE-CONFIG.txt") -Encoding UTF8

$runtimeReqLine = if ($SelfContained) {
    "3. No .NET runtime installation is required (self-contained Windows x64 build)."
} else {
    "3. Requires .NET 8 Desktop Runtime (x64). Already installed on Windows dev PCs;" + "`r`n   to produce a zero-runtime bundle, run: .\scripts\publish-win-x64.ps1 -SelfContained"
}

@"
XONIT Retail POS v$Version ($Runtime, $modeTag) — Release Package
=================================================================

Quick Start
-----------
1. Double-click  XONIT.RetailPOS.exe  to launch normally.
   Or run        Start-XONIT-Kiosk.bat  for borderless fullscreen touchscreen mode.
2. On first launch, create your Administrator account and save the one-time
   recovery code safely.
$runtimeReqLine

Package Structure
-----------------
  XONIT.RetailPOS.exe        Main touch-first supermarket POS terminal
  Start-XONIT-Kiosk.bat      Fullscreen kiosk mode launcher (--kiosk)
  CHECKSUMS.txt              SHA-256 verification hashes for release binaries
  app\                       Application icon & logo assets
  updater\                   Standalone release updater (RetailPOS.Updater.exe)
  config\                    Offline license configuration notes
  docs\                      Architecture, Touch UI/UX, V5 plan & QA checklist
  installer\                 Inno Setup script (compile with ISCC.exe if desired)

Runtime Data Location (Never overwritten on updates)
----------------------------------------------------
  C:\ProgramData\XONIT\RetailPOS\
    Database\retailpos.db
    Backups\daily\
    Backups\manual\
    Logs\
    Config\
    Updates\
"@ | Set-Content -Path (Join-Path $packageDir "README-INSTALL.txt") -Encoding UTF8

Write-Host "=== Generating SHA-256 CHECKSUMS.txt ==="
# Do NOT write an unsigned integrity.manifest.json here: BinaryIntegrityChecker.VerifySignedManifest
# rejects unsigned manifests at startup when UpdatePublicKey.IsConfigured is true.
# A publisher-signed integrity.manifest.json (covering core POS binaries and excluding
# updater\RetailPOS.Updater.exe) must be generated separately with the private RSA key
# using BinaryIntegrityChecker.SaveSignedManifest before packaging/signing the release.
$checksumLines = New-Object System.Collections.Generic.List[string]
foreach ($rel in @("XONIT.RetailPOS.exe", "updater\RetailPOS.Updater.exe")) {
    $full = Join-Path $packageDir $rel
    if (Test-Path $full) {
        $hash = (Get-FileHash -Path $full -Algorithm SHA256).Hash.ToLowerInvariant()
        $checksumLines.Add("$hash  $rel")
    }
}
$checksumLines | Set-Content -Path (Join-Path $packageDir "CHECKSUMS.txt") -Encoding ASCII
Write-Host "NOTE: Generate a publisher-signed integrity.manifest.json separately with the private RSA key using BinaryIntegrityChecker.SaveSignedManifest."

Write-Host "=== Creating portable ZIP archive ==="
Compress-Archive -Path "$packageDir\*" -DestinationPath $zipPath -CompressionLevel Optimal
$zipHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
"$zipHash  $packageName.zip" | Set-Content -Path (Join-Path $ReleaseRoot "$packageName.zip.sha256") -Encoding ASCII

Write-Host "=== Done! ==="
Write-Host "Folder : $packageDir"
Write-Host "Archive: $zipPath"

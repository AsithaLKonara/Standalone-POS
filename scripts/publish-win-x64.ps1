# XONIT Retail POS — Self-contained win-x64 publish script
# Run on Windows (or macOS/Linux with .NET 8/10 SDK) before building the Inno Setup installer.
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$OutputDir = "publish/win-x64"
)

$ErrorActionPreference = "Stop"

Write-Host "Publishing XONIT Retail POS ($Configuration, $Runtime) -> $OutputDir"
dotnet publish "src/RetailPOS.Desktop/RetailPOS.Desktop.csproj" `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:PublishReadyToRun=true `
    -o $OutputDir

Write-Host "Publishing RetailPOS.Updater ($Configuration, $Runtime) -> $OutputDir/updater"
dotnet publish "src/RetailPOS.Updater/RetailPOS.Updater.csproj" `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -o "$OutputDir/updater"

Write-Host "Done. Next step: compile installer/XONIT.RetailPOS.iss with Inno Setup (ISCC.exe)."

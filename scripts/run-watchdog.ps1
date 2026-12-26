# XONIT Retail POS — Auto-Restart Crash Watchdog Launcher (Windows)
# Restarts XONIT.RetailPOS.exe within 2 seconds if it exits unexpectedly (non-zero exit code).
param(
    [string]$ExePath = "$PSScriptRoot\..\XONIT.RetailPOS.exe",
    [int]$RestartDelaySeconds = 2
)

Write-Host "Starting XONIT Retail POS Watchdog for: $ExePath"
while ($true) {
    $proc = Start-Process -FilePath $ExePath -PassThru -Wait
    if ($proc.ExitCode -eq 0) {
        Write-Host "XONIT Retail POS exited normally (code 0). Watchdog stopping."
        break
    }
    Write-Warning "XONIT Retail POS exited unexpectedly (code $($proc.ExitCode)). Restarting in $RestartDelaySeconds s..."
    Start-Sleep -Seconds $RestartDelaySeconds
}

# Installs Tessera for every Revit version (2023-2026) found on this computer, for the current user.
# Run with Revit closed:  right-click > Run with PowerShell   (or: powershell -ExecutionPolicy Bypass -File Install-Tessera.ps1)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (Get-Process Revit -ErrorAction SilentlyContinue) { Write-Host "Close Revit first, then run this again." -ForegroundColor Yellow; Read-Host "Press Enter"; exit 1 }
$done = @()
foreach ($v in 2023, 2024, 2025, 2026) {
    $src = Join-Path $here $v
    if (-not (Test-Path $src)) { continue }
    if (-not (Test-Path "C:\Program Files\Autodesk\Revit $v")) { continue }
    $dst = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$v"
    New-Item -ItemType Directory -Force $dst | Out-Null
    # Tessera was called DocumentLink before 1.0: remove the old add-in so Revit does not load both.
    Remove-Item (Join-Path $dst "DocumentLink.addin") -Force -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $dst "DocumentLink") -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $dst "Tessera") -Recurse -Force -ErrorAction SilentlyContinue
    Copy-Item (Join-Path $src "Tessera.addin") $dst -Force
    Copy-Item (Join-Path $src "Tessera") $dst -Recurse -Force
    $done += $v
}
if ($done.Count -eq 0) { Write-Host "No Revit 2023-2026 found." -ForegroundColor Yellow }
else { Write-Host "Tessera installed for Revit $($done -join ', '). Start Revit: the Tessera tab is in the ribbon." -ForegroundColor Green }
Read-Host "Press Enter"

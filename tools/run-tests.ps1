# Runs the automated tests and writes a report to test-reports/auto/.
# See docs/suite/80_AUTOMATED_TESTING.md.
# Skeleton written without access to Windows/Revit: milestone T0 finishes and verifies it.
#
#   ./tools/run-tests.ps1                         # L1 + L2 for Revit 2025
#   ./tools/run-tests.ps1 -Versions 2023,2024,2025,2026
#   ./tools/run-tests.ps1 -Filter Sheets          # only tests whose name contains "Sheets"
#   ./tools/run-tests.ps1 -SkipRevit              # L1 only
#   ./tools/run-tests.ps1 -Push                   # commit + push the report file
param(
    [int[]]$Versions = @(2025),
    [string]$Filter = "",
    [switch]$SkipRevit,
    [switch]$Push
)

$ErrorActionPreference = "Stop"
$root    = Split-Path $PSScriptRoot -Parent
$stamp   = Get-Date -Format "yyyy-MM-dd_HHmm"
$results = Join-Path $root "TestResults\$stamp"
$outDir  = Join-Path $root "test-reports\auto"
New-Item -ItemType Directory -Force -Path $results, $outDir | Out-Null

$unitProj  = Join-Path $root "tests\Suite.Core.Tests\Suite.Core.Tests.csproj"
$revitProj = Join-Path $root "tests\Suite.Revit.Tests\Suite.Revit.Tests.csproj"
$filterArg = if ($Filter) { @("--filter", "FullyQualifiedName~$Filter") } else { @() }

$rows    = New-Object System.Collections.Generic.List[string]
$timings = New-Object System.Collections.Generic.List[string]
$failed  = 0

function Add-TrxResults([string]$trxDir, [string]$label) {
    Get-ChildItem $trxDir -Filter *.trx -ErrorAction SilentlyContinue | ForEach-Object {
        [xml]$trx = Get-Content $_.FullName
        foreach ($r in $trx.TestRun.Results.UnitTestResult) {
            $msg = ""
            if ($r.outcome -ne "Passed") {
                $script:failed++
                $msg = ($r.Output.ErrorInfo.Message -replace "\r?\n", " ")
                if ($msg.Length -gt 300) { $msg = $msg.Substring(0, 300) + "…" }
            }
            $script:rows.Add("| $label | $($r.testName) | $($r.outcome) | $($r.duration) | $msg |")
            $std = $r.Output.StdOut
            if ($std) {
                foreach ($line in ($std -split "\r?\n")) {
                    if ($line -match "^TIMING ") { $script:timings.Add("$label $line") }
                }
            }
        }
    }
}

# --- L1: unit tests (no Revit) ---
if (Test-Path $unitProj) {
    Write-Host "=== L1 unit tests ===" -ForegroundColor Cyan
    $dir = Join-Path $results "L1"
    dotnet test $unitProj -c Release --logger "trx" --results-directory $dir @filterArg
    Add-TrxResults $dir "L1"
} else { Write-Warning "Unit test project not found yet ($unitProj) — create it in milestone T0." }

# --- L2: tests inside Revit, one run per version ---
if (-not $SkipRevit) {
    if (Get-Process Revit -ErrorAction SilentlyContinue) { throw "Close Revit before running L2 tests." }
    if (Test-Path $revitProj) {
        foreach ($v in $Versions) {
            Write-Host "=== L2 Revit $v ===" -ForegroundColor Cyan
            $dir = Join-Path $results "R$v"
            dotnet test $revitProj -c Release -p:RevitVersion=$v --logger "trx" --results-directory $dir @filterArg
            Add-TrxResults $dir "R$v"
        }
    } else { Write-Warning "Revit test project not found yet ($revitProj) — create it in milestone T0." }
}

# --- Budgets (tests/budgets.json: { "<test>/<step>": maxMs }) ---
$budgetFile = Join-Path $root "tests\budgets.json"
$budgets = if (Test-Path $budgetFile) { Get-Content $budgetFile -Raw | ConvertFrom-Json } else { $null }
$timingRows = foreach ($t in $timings) {
    # "<label> TIMING <test> <step> <ms>"
    $p = $t -split " "
    $key = "$($p[2])/$($p[3])"; $ms = [int]$p[4]
    $max = if ($budgets -and $budgets.$key) { [int]$budgets.$key } else { $null }
    $ok  = if ($max) { if ($ms -le $max) { "ok" } else { "**over**" } } else { "-" }
    "| $($p[0]) | $key | $ms | $max | $ok |"
}

# --- Report ---
$commit = (git -C $root rev-parse --short HEAD) 2>$null
$branch = (git -C $root rev-parse --abbrev-ref HEAD) 2>$null
$report = Join-Path $outDir "$($stamp)_R$($Versions -join '-').md"
@(
    "# Automated test run — $stamp",
    "",
    "- Commit ``$commit`` on ``$branch``; Revit versions: $($Versions -join ', '); filter: '$Filter'",
    "- Result: **$(if ($failed -eq 0) { 'all passed' } else { "$failed failed" })**",
    "",
    "## Tests",
    "| Layer | Test | Outcome | Duration | Message |",
    "|---|---|---|---|---|"
) + $rows + @(
    "",
    "## Timings",
    "| Layer | Test/step | ms | budget | |",
    "|---|---|---|---|---|"
) + $timingRows | Set-Content -Encoding UTF8 $report
Write-Host "Report: $report" -ForegroundColor Green

if ($Push) {
    git -C $root add -- $report
    git -C $root commit -m "Test report $stamp ($(if ($failed -eq 0) { 'pass' } else { "$failed failed" }))" -- $report
    git -C $root push
}
if ($failed -gt 0) { exit 1 }

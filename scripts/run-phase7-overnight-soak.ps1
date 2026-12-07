<#
.SYNOPSIS
    Gannet Phase 7 unattended 12-24 h production burn-in launcher.
.DESCRIPTION
    Builds the solution, then runs the SAME FinalSoak codepath as the live
    10-minute qualification soak for a full unattended wall-clock burn-in.
    The launcher propagates dotnet test's exact exit code.
#>
param(
    [ValidateRange(1, 24)][double]$Hours = 12,
    [ValidateRange(25, 500)][int]$ChaosKills = 100,
    [int]$FuzzIterations = 10000,
    [string]$ReportDir = "docs/artifacts"
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmssZ')
$report = Join-Path $ReportDir "phase7-overnight-soak-$stamp.json"
$reportFull = [System.IO.Path]::GetFullPath((Join-Path $repo $report))
$null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $reportFull)

$localDotnet = Join-Path $repo '.tmp-ui\dotnet\dotnet.exe'
$localSdkRoot = Join-Path $repo '.tmp-ui\dotnet\sdk'
$hasNet10Sdk = (Test-Path $localDotnet -PathType Leaf) -and (Test-Path $localSdkRoot -PathType Container) -and
    (@(Get-ChildItem -Path $localSdkRoot -Directory -Filter '10.*' -ErrorAction SilentlyContinue).Count -gt 0)
$dotnet = if ($hasNet10Sdk) { $localDotnet } else { 'dotnet' }
& $dotnet build Gannet.sln -c Release -warnaserror --verbosity minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$env:GANNET_RUN_FINAL_SOAK = '1'
$env:GANNET_SOAK_HOURS = [string]$Hours
$env:GANNET_CHAOS_KILLS = [string]$ChaosKills
$env:GANNET_FUZZ_ITERATIONS = [string]$FuzzIterations
$env:GANNET_SOAK_REPORT_PATH = $reportFull

Write-Host "Phase 7 burn-in: $Hours h, $ChaosKills kills, $FuzzIterations fuzz iterations"
Write-Host "Evidence report: $reportFull"

& $dotnet test src/Gannet.Core.Tests/Gannet.Core.Tests.csproj -c Release --no-build `
    --filter "Category=FinalSoak" --logger "console;verbosity=normal"
exit $LASTEXITCODE

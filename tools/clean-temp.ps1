[CmdletBinding()]
param(
    [switch]$Apply,
    [double]$OlderThanDays = 0
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-ItemSizeBytes {
    param([Parameter(Mandatory = $true)][System.IO.FileSystemInfo]$Item)
    if ($Item -is [System.IO.FileInfo]) {
        return [int64]$Item.Length
    }
    if (($Item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        return [int64]0
    }
    [int64]$total = 0
    try {
        $files = Get-ChildItem -LiteralPath $Item.FullName -Recurse -File -Force -ErrorAction SilentlyContinue
        foreach ($f in $files) {
            $total += [int64]$f.Length
        }
    }
    catch {
    }
    return $total
}

function Test-IsUnderRoot {
    param(
        [Parameter(Mandatory = $true)][string]$CandidatePath,
        [Parameter(Mandatory = $true)][string]$RootPath
    )
    $fullRoot = [System.IO.Path]::GetFullPath($RootPath).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    $fullCandidate = [System.IO.Path]::GetFullPath($CandidatePath)
    return $fullCandidate.StartsWith($fullRoot, [System.StringComparison]::OrdinalIgnoreCase)
}

function Get-TempCounts {
    param(
        [Parameter(Mandatory = $true)][string]$TempRoot,
        [Parameter(Mandatory = $true)][string]$TestRunsRoot
    )
    $topItems = @(Get-ChildItem -LiteralPath $TempRoot -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like 'gannet-*' -and $_.Name -ine 'Gannet-TestRuns' })
    $allRunDirs = @()
    $sentinelRunDirs = @()
    if (Test-Path -LiteralPath $TestRunsRoot -PathType Container) {
        $allRunDirs = @(Get-ChildItem -LiteralPath $TestRunsRoot -Directory -Force -ErrorAction SilentlyContinue)
        $sentinelRunDirs = @($allRunDirs | Where-Object {
            Test-Path -LiteralPath (Join-Path $_.FullName 'test-run.json') -PathType Leaf
        })
    }
    return [pscustomobject]@{
        TopGannetCount   = $topItems.Count
        TestRunsCount    = $allRunDirs.Count
        SentinelRunCount = $sentinelRunDirs.Count
        TopItems         = $topItems
        SentinelRunDirs  = $sentinelRunDirs
    }
}

$tempRootRaw = $env:TEMP
if ([string]::IsNullOrWhiteSpace($tempRootRaw)) {
    $tempRootRaw = [System.IO.Path]::GetTempPath()
}
$tempRoot = [System.IO.Path]::GetFullPath($tempRootRaw).TrimEnd('\', '/')
$testRunsRoot = Join-Path $tempRoot 'Gannet-TestRuns'
$cutoff = if ($OlderThanDays -gt 0) { (Get-Date).AddDays(-$OlderThanDays) } else { $null }

$before = Get-TempCounts -TempRoot $tempRoot -TestRunsRoot $testRunsRoot

$candidates = New-Object System.Collections.Generic.List[object]

foreach ($item in $before.TopItems) {
    if ($null -ne $cutoff -and $item.LastWriteTime -gt $cutoff) { continue }
    if (-not (Test-IsUnderRoot -CandidatePath $item.FullName -RootPath $tempRoot)) { continue }
    $sizeBytes = Get-ItemSizeBytes -Item $item
    $candidates.Add([pscustomobject]@{
        Kind      = 'top-level'
        Path      = $item.FullName
        SizeBytes = $sizeBytes
        AgeDays   = [math]::Round(((Get-Date) - $item.LastWriteTime).TotalDays, 2)
        Item      = $item
    })
}

foreach ($dir in $before.SentinelRunDirs) {
    if ($null -ne $cutoff -and $dir.LastWriteTime -gt $cutoff) { continue }
    if (-not (Test-IsUnderRoot -CandidatePath $dir.FullName -RootPath $testRunsRoot)) { continue }
    $sizeBytes = Get-ItemSizeBytes -Item $dir
    $candidates.Add([pscustomobject]@{
        Kind      = 'sentinel-profile'
        Path      = $dir.FullName
        SizeBytes = $sizeBytes
        AgeDays   = [math]::Round(((Get-Date) - $dir.LastWriteTime).TotalDays, 2)
        Item      = $dir
    })
}

$mode = if ($Apply) { 'APPLY' } else { 'DRY-RUN' }
$candidateBytes = [int64]0
foreach ($c in $candidates) { $candidateBytes += $c.SizeBytes }
$candidateMb = [math]::Round($candidateBytes / 1MB, 2)

Write-Output "Mode: $mode"
Write-Output "Temp root: $tempRoot"
Write-Output "OlderThanDays: $OlderThanDays"
Write-Output "Before: top-level gannet-* = $($before.TopGannetCount), Gannet-TestRuns subdirs = $($before.TestRunsCount) (with test-run.json = $($before.SentinelRunCount))"
Write-Output "Candidates: $($candidates.Count) item(s), $candidateMb MB"

foreach ($c in $candidates) {
    $mb = [math]::Round($c.SizeBytes / 1MB, 2)
    Write-Output "  [$($c.Kind)] $($c.Path) ($mb MB, $($c.AgeDays) days)"
}

[int64]$freedBytes = 0
$deletedCount = 0
$failedCount = 0

if ($Apply) {
    foreach ($c in $candidates) {
        if (-not (Test-IsUnderRoot -CandidatePath $c.Path -RootPath $tempRoot)) {
            Write-Output "  SKIP (outside temp root): $($c.Path)"
            $failedCount++
            continue
        }
        try {
            if (Test-Path -LiteralPath $c.Path) {
                Remove-Item -LiteralPath $c.Path -Recurse -Force -ErrorAction Stop
                $freedBytes += $c.SizeBytes
                $deletedCount++
            }
        }
        catch {
            Write-Output "  WARN (could not delete): $($c.Path) - $($_.Exception.Message)"
            $failedCount++
        }
    }
}

$after = Get-TempCounts -TempRoot $tempRoot -TestRunsRoot $testRunsRoot
$freedMb = [math]::Round($freedBytes / 1MB, 2)

Write-Output "After: top-level gannet-* = $($after.TopGannetCount), Gannet-TestRuns subdirs = $($after.TestRunsCount) (with test-run.json = $($after.SentinelRunCount))"
if ($Apply) {
    Write-Output "Deleted: $deletedCount item(s), failed: $failedCount, freed: $freedMb MB"
}
else {
    Write-Output "Dry run complete: 0 item(s) deleted, 0 MB freed (would target $candidateMb MB). Re-run with -Apply to delete."
}

exit 0

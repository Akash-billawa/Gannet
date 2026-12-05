<#
.SYNOPSIS
Stages pinned, SHA-256 verified third-party CLI tools (aria2c, yt-dlp, FFmpeg)
and their license texts into publish_out/ for packaging\build-installer.ps1.

.DESCRIPTION
Fail-closed SHA-256 verification:
- Every binary in the manifest is verified against its pinned SHA-256 hash.
- If an existing binary matches its pinned SHA-256, downloading is skipped.
- If a downloaded or extracted binary fails SHA-256 verification, the script
  throws immediately and never copies the unverified binary into publish_out/.
- In -VerifyOnly mode, missing or hash-mismatched binaries throw immediately
  without attempting any network download; missing license files emit warnings.

How to update pins:
1. Download the release artifact from the official upstream source listed below.
2. For archive releases (.zip), extract the target .exe before hashing.
3. Compute the SHA-256 hash of the .exe (Get-FileHash -Algorithm SHA256).
4. Update Version, Url, and Sha256 together in the manifest entry (and update
   InnerPath / LicenseUrl if the upstream tag or layout changed).

Per-tool licenses and upstream sources:
- yt-dlp (yt-dlp.exe): Unlicense (public domain dedication)
  Source: https://github.com/yt-dlp/yt-dlp
- FFmpeg (ffmpeg.exe): GPLv3
  Source: https://ffmpeg.org/download.html
- aria2 (aria2c.exe): GPLv2
  Source: https://github.com/aria2/aria2/releases
#>
param(
  [string]$PublishOut = (Join-Path $PSScriptRoot '..\publish_out'),
  [switch]$VerifyOnly
)

$ErrorActionPreference = 'Stop'

$tools = @(
  @{
    Name        = 'aria2c.exe'
    Version     = '1.37.0'
    Url         = 'https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-64bit-build1.zip'
    Archive     = $true
    InnerPath   = 'aria2-1.37.0-win-64bit-build1/aria2c.exe'
    Sha256      = 'BE2099C214F63A3CB4954B09A0BECD6E2E34660B886D4C898D260FEBFE9D70C2'
    LicenseFile = 'aria2-COPYING.txt'
    LicenseUrl  = 'https://raw.githubusercontent.com/aria2/aria2/release-1.37.0/COPYING'
  },
  @{
    Name        = 'yt-dlp.exe'
    Version     = '2026.10.26'
    Url         = 'https://github.com/yt-dlp/yt-dlp/releases/download/2026.10.26/yt-dlp.exe'
    Archive     = $false
    InnerPath   = ''
    Sha256      = 'F5389D3698ECDE4EF06F4E6B1CE0294FE9AC1396228C8990B8D3416D6D177A7D'
    LicenseFile = 'yt-dlp-LICENSE.txt'
    LicenseUrl  = 'https://raw.githubusercontent.com/yt-dlp/yt-dlp/2026.10.26/LICENSE'
  },
  @{
    Name        = 'ffmpeg.exe'
    Version     = 'N-127989-gc6f044e604-20261023 (BtbN FFmpeg-Builds master GPL)'
    Url         = 'https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip'
    Archive     = $true
    InnerPath   = 'ffmpeg-master-latest-win64-gpl/bin/ffmpeg.exe'
    Sha256      = '755BE569577CD9A5A712020FE6F895965712BE494635F03C32FBC419B533D915'
    LicenseFile = 'ffmpeg-GPL-3.0.txt'
    LicenseUrl  = 'https://www.gnu.org/licenses/gpl-3.0.txt'
  }
)

if (-not $VerifyOnly) {
  New-Item -ItemType Directory -Path $PublishOut -Force | Out-Null
}

$licDir = Join-Path $PublishOut 'licenses'
if (-not $VerifyOnly) {
  New-Item -ItemType Directory -Path $licDir -Force | Out-Null
}

$results = @()

foreach ($tool in $tools) {
  $target = Join-Path $PublishOut $tool.Name
  $expected = $tool.Sha256.ToUpperInvariant()
  $status = ''

  if (Test-Path -Path $target -PathType Leaf) {
    $actual = (Get-FileHash -Path $target -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actual -eq $expected) {
      Write-Host "verified-present: $($tool.Name) ($($tool.Version))"
      $status = 'verified'
    } else {
      if ($VerifyOnly) {
        throw "SHA-256 verification failed for $($tool.Name) at '$target'. Expected: $expected, Actual: $actual"
      }
    }
  } else {
    if ($VerifyOnly) {
      throw "Missing required tool $($tool.Name) at '$target'. Expected SHA-256: $expected"
    }
  }

  if (-not $status) {
    $tempDir = Join-Path ([IO.Path]::GetTempPath()) ("gannet-fetch-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
    try {
      $downloadName = if ($tool.Archive) { 'download.zip' } else { $tool.Name }
      $downloadPath = Join-Path $tempDir $downloadName

      Write-Host "Downloading $($tool.Name) ($($tool.Version)) from $($tool.Url)"
      Invoke-WebRequest -Uri $tool.Url -OutFile $downloadPath

      if ($tool.Archive) {
        $extractDir = Join-Path $tempDir 'extracted'
        Expand-Archive -Path $downloadPath -DestinationPath $extractDir -Force
        $normalizedInner = $tool.InnerPath -replace '/', [IO.Path]::DirectorySeparatorChar
        $candidatePath = Join-Path $extractDir $normalizedInner
        if (-not (Test-Path -Path $candidatePath -PathType Leaf)) {
          throw "Expected binary '$($tool.InnerPath)' not found in archive for $($tool.Name)."
        }
      } else {
        $candidatePath = $downloadPath
      }

      $actual = (Get-FileHash -Path $candidatePath -Algorithm SHA256).Hash.ToUpperInvariant()
      if ($actual -ne $expected) {
        throw "SHA-256 mismatch after download for $($tool.Name). Expected: $expected, Actual: $actual"
      }

      Copy-Item -Path $candidatePath -Destination $target -Force
      $status = 'downloaded'
    } finally {
      Remove-Item -Path $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
  }

  $licPath = Join-Path $licDir $tool.LicenseFile
  $licState = if (Test-Path -Path $licPath -PathType Leaf) { 'present' } else { 'missing' }
  if ($licState -eq 'missing') {
    if ($VerifyOnly) {
      Write-Warning "License file missing for $($tool.Name): $licPath"
    } else {
      Write-Host "Downloading license for $($tool.Name) from $($tool.LicenseUrl)"
      Invoke-WebRequest -Uri $tool.LicenseUrl -OutFile $licPath
      $licState = 'present'
    }
  }

  $results += [pscustomobject]@{
    Name         = $tool.Name
    Version      = $tool.Version
    Status       = $status
    LicenseFile  = $tool.LicenseFile
    LicenseState = $licState
  }
}

Write-Host 'Summary:'
foreach ($r in $results) {
  Write-Host ("  {0} | version={1} | status={2} | license={3} ({4})" -f $r.Name, $r.Version, $r.Status, $r.LicenseFile, $r.LicenseState)
}

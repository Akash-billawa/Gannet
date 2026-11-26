# Builds the one-file Gannet installer (SetupGannet.exe):
#   1. Release self-contained publishes of Shell (app/) + Host (host/)
#   2. yt-dlp.exe + ffmpeg.exe + aria2c.exe from publish_out/ are staged into app/ with notices
#   3. payload.zip = those two folders
#   4. Installer publish (Release self-contained single-file) with payload.zip embedded
#   5. dist\SetupGannet.exe
# Payload size is dominated by the self-contained WPF app and FFmpeg (~100-300 MB
# by design in v1; framework-dependent layout is a later optimization).
# Note: run the dev smokes from src\ReaDM.Installer\bin (Debug) per docs/02; this script
# produces the END USER artifact only.

$ErrorActionPreference = 'Stop'
$root = 'C:\REA\ReaDM'
$sdkCandidates = @('C:\REA\tools\dotnet-sdk8', "$env:USERPROFILE\.dotnet")
foreach ($sdkDir in $sdkCandidates) {
  if (Test-Path (Join-Path $sdkDir 'dotnet.exe')) {
    $env:PATH = "$sdkDir;$env:PATH"
    break
  }
}

$zipPath = Join-Path $root 'src\ReaDM.Installer\payload.zip'
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
$stale = Get-ChildItem (Join-Path $zipPath '..') -Filter 'payload-*'
if ($stale) { $stale | Remove-Item -Recurse -Force }
foreach ($stage in 'stage-app', 'stage-host', 'stage-payload') {
  $path = Join-Path $root "packaging\$stage"
  if (Test-Path $path) { Remove-Item $path -Recurse -Force }
}

Write-Host '= 1 =', 'publish Shell (self-contained folder)'
dotnet publish (Join-Path $root 'src\ReaDM.Shell\ReaDM.Shell.csproj') -c Release -r win-x64 --self-contained true -o (Join-Path $root 'packaging\stage-app') | Select-String -Pattern 'error|Error' | Select-Object -First 10

Write-Host '= 1b =', 'stage yt-dlp + FFmpeg'
$stageApp = Join-Path $root 'packaging\stage-app'
$toolRoot = Join-Path $root 'publish_out'
foreach ($tool in 'yt-dlp.exe', 'ffmpeg.exe', 'aria2c.exe') {
  $src = Join-Path $toolRoot $tool
  if (-not (Test-Path $src)) { throw "missing $src - put $tool in publish_out before building the installer" }
  Copy-Item $src $stageApp -Force
}
$notices = @(
  'Gannet — Dives fast. Brings it back.',
  'Third-party notices',
  '',
  'yt-dlp (yt-dlp.exe)',
  'License: Unlicense (public domain dedication)',
  'Source: https://github.com/yt-dlp/yt-dlp',
  '',
  'FFmpeg (ffmpeg.exe)',
  'License: GPLv3 (this build uses --enable-gpl --enable-version3)',
  'License text: https://www.gnu.org/licenses/gpl-3.0.html',
  'Source: https://ffmpeg.org/download.html',
  '',
  'aria2 (aria2c.exe)',
  'License: GPLv2 (same compatibility as the FFmpeg build we ship)',
  'License text: https://www.gnu.org/licenses/gpl-2.0.html',
  'Source: https://github.com/aria2/aria2/releases'
)
Set-Content -Path (Join-Path $stageApp 'THIRD-PARTY-NOTICES.txt') -Value $notices -Encoding utf8

Write-Host '= 2 =', 'publish Host (self-contained folder)'
dotnet publish (Join-Path $root 'src\ReaDM.Host\ReaDM.Host.csproj') -c Release -r win-x64 --self-contained true -o (Join-Path $root 'packaging\stage-host') | Select-String -Pattern 'error|Error' | Select-Object -First 10

Write-Host '= 3 =', 'zip payload'
$payloadRoot = Join-Path $root 'packaging\stage-payload'
if (Test-Path $payloadRoot) { Remove-Item $payloadRoot -Recurse -Force }
New-Item -ItemType Directory -Path (Join-Path $payloadRoot 'app') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $payloadRoot 'host') -Force | Out-Null
Copy-Item (Join-Path $root 'packaging\stage-app\*') (Join-Path $payloadRoot 'app') -Recurse -Force
Copy-Item (Join-Path $root 'packaging\stage-host\*') (Join-Path $payloadRoot 'host') -Recurse -Force
Compress-Archive -Path (Join-Path $payloadRoot '*') -DestinationPath $zipPath
$zipSize = (Get-Item $zipPath).Length / 1MB
Write-Host ("payload.zip = {0:N0} MB" -f $zipSize)

# Clean stage folders immediately to reclaim ~1 GB of disk space before single-file bundling
Remove-Item (Join-Path $root 'packaging\stage-app'), (Join-Path $root 'packaging\stage-host'), (Join-Path $root 'packaging\stage-payload') -Recurse -Force -ErrorAction SilentlyContinue

Write-Host '= 4 =', 'publish installer (single-file, payload embedded)'
$pub = Join-Path $env:TEMP 'readm-installer-publish'
if (Test-Path $pub) { Remove-Item $pub -Recurse -Force }
dotnet publish (Join-Path $root 'src\ReaDM.Installer\ReaDM.Installer.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $pub
if ($LASTEXITCODE -ne 0) { throw "dotnet publish installer failed with exit code $LASTEXITCODE" }

$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$exe = Join-Path $dist 'SetupGannet.exe'
Copy-Item (Join-Path $pub 'ReaDM.Installer.exe') $exe -Force
Write-Host ("SetupGannet.exe = {0:N0} MB at {1}" -f ((Get-Item $exe).Length / 1MB) , $exe)

Remove-Item (Join-Path $root 'packaging\stage-app'), (Join-Path $root 'packaging\stage-host'), (Join-Path $root 'packaging\stage-payload') -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'BUILD DONE'

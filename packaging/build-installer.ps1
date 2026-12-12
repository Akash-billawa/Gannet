# Builds the end-user Gannet installer:
#   1. framework-dependent publishes of Shell + CrashReporter (app/), Host (host/)
#      and the managed installer (installer/) - no runtime copied into each one
#   2. yt-dlp.exe + ffmpeg.exe + aria2c.exe staged into app/ with notices
#   3. ONE private .NET 10 Desktop Runtime staged into runtime/ (shared by the
#      shell, crash reporter, and browser host)
#   4. tiny Win32 launchers (packaging\native-launcher.c) replace the apphosts:
#      they set DOTNET_ROOT and run the managed dll through runtime\dotnet.exe
#   5. payload.zip = app/ + host/ + runtime/ + installer/
#   6. payload.zip is appended to the native bootstrap -> dist\SetupGannet.exe
#
# Result: one small native download; one runtime copy instead of two; the
# installer no longer carries a .NET runtime just to unzip the payload.
# Browser connector note: extension-firefox/ is generated (gitignored) and is
# rebuilt by this script before staging.

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$sdkCandidates = @("$env:USERPROFILE\.dotnet", 'C:\Program Files\dotnet')
$selectedSdkRoot = $null
foreach ($sdkDir in $sdkCandidates) {
  $sdkSub = Join-Path $sdkDir 'sdk'
  if ((Test-Path -LiteralPath (Join-Path $sdkDir 'dotnet.exe') -PathType Leaf) -and (Test-Path -LiteralPath $sdkSub -PathType Container)) {
    $hasNet10 = Get-ChildItem -LiteralPath $sdkSub -Directory -Filter '10.*' | Select-Object -First 1
    if ($hasNet10) {
      $selectedSdkRoot = $sdkDir
      $env:PATH = "$sdkDir;$env:PATH"
      break
    }
  }
}
if (-not $selectedSdkRoot) {
  throw ".NET 10 SDK not found in any candidate root ($($sdkCandidates -join ', '))"
}

function Get-Tool([string[]]$names, [string]$label) {
  foreach ($n in $names) {
    $c = Get-Command $n -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
  }
  throw "$label not found (looked for: $($names -join ', '))"
}
$clang = Get-Tool @('clang', 'C:\Program Files\LLVM\bin\clang.exe') 'clang'
$lld   = Get-Tool @('lld-link', 'C:\Program Files\LLVM\bin\lld-link.exe') 'lld-link'

$winsdk = 'C:\Program Files (x86)\Windows Kits\10'
$sdkVer = Get-ChildItem (Join-Path $winsdk 'Include') -Directory |
  Where-Object { Test-Path (Join-Path $_.FullName 'um\windows.h') } |
  Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty Name
if (-not $sdkVer) { throw 'Windows SDK with um\windows.h not found' }
$rcExe = Join-Path $winsdk "bin\$sdkVer\x64\rc.exe"
if (-not (Test-Path $rcExe)) { $rcExe = Get-Tool @('rc.exe', 'llvm-rc') 'rc.exe' }
$inc = @("-I$winsdk\Include\$sdkVer\um", "-I$winsdk\Include\$sdkVer\shared", "-I$winsdk\Include\$sdkVer\ucrt")
$lib = @("/libpath:$winsdk\Lib\$sdkVer\um\x64")

function Build-Native([string]$define, [string]$out, [string]$subsystem = 'windows', [string]$iconPath = '', [string]$manifestPath = '') {
  $obj = Join-Path $env:TEMP ("gannet-native-" + [guid]::NewGuid().ToString('N') + '.obj')
  $res = $null
  $rc  = $null
  & $clang -target x86_64-pc-windows-msvc -c (Join-Path $root 'packaging\native-launcher.c') "-D$define" @inc -o $obj
  if ($LASTEXITCODE -ne 0) { throw "clang failed for $define" }
  $linkInputs = @($obj)
  if ($iconPath -or $manifestPath) {
    $rc = Join-Path $env:TEMP ("gannet-native-" + [guid]::NewGuid().ToString('N') + '.rc')
    $res = Join-Path $env:TEMP ("gannet-native-" + [guid]::NewGuid().ToString('N') + '.res')
    $rcLines = @()
    if ($iconPath) { $rcLines += "1 ICON `"$($iconPath.Replace('\', '\\'))`"" }
    if ($manifestPath) { $rcLines += "1 24 `"$($manifestPath.Replace('\', '\\'))`"" }
    Set-Content -Path $rc -Value $rcLines -Encoding ascii
    & $rcExe /nologo /fo $res $rc
    if ($LASTEXITCODE -ne 0) { throw "rc.exe failed for $define" }
    $linkInputs += $res
  }
  $entry = if ($subsystem -eq 'console') { 'wmain' } else { 'wWinMain' }
  & $lld @linkInputs "/out:$out" /nodefaultlib "/entry:$entry" "/subsystem:$subsystem" @lib kernel32.lib user32.lib shell32.lib
  if ($LASTEXITCODE -ne 0) { throw "lld-link failed for $define" }
  Remove-Item $obj, $rc, $res -Force -ErrorAction SilentlyContinue
}

$zipPath = Join-Path $root 'src\Gannet.Installer\payload.zip'
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
foreach ($stage in 'stage-app', 'stage-host', 'stage-installer', 'stage-runtime', 'stage-connector', 'stage-payload') {
  $p = Join-Path $root "packaging\$stage"
  if (Test-Path $p) { Remove-Item $p -Recurse -Force }
}
$stageApp = Join-Path $root 'packaging\stage-app'
$stageHost = Join-Path $root 'packaging\stage-host'
$stageInstaller = Join-Path $root 'packaging\stage-installer'
$stageRuntime = Join-Path $root 'packaging\stage-runtime'
$stageConnector = Join-Path $root 'packaging\stage-connector'
$stagePayload = Join-Path $root 'packaging\stage-payload'
[IO.Directory]::CreateDirectory($stageRuntime) | Out-Null

Write-Host '= 1 = publish Shell / CrashReporter / Host / Installer (framework-dependent)'
foreach ($job in @(
    @{ proj = 'src\Gannet.Shell\Gannet.Shell.csproj'; out = $stageApp },
    @{ proj = 'src\Gannet.CrashReporter\Gannet.CrashReporter.csproj'; out = $stageApp },
    @{ proj = 'src\Gannet.Host\Gannet.Host.csproj'; out = $stageHost },
    @{ proj = 'src\Gannet.Installer\Gannet.Installer.csproj'; out = $stageInstaller })) {
  & dotnet publish (Join-Path $root $job.proj) -c Release -r win-x64 --self-contained false -o $job.out
  if ($LASTEXITCODE -ne 0) { throw "publish failed: $($job.proj)" }
}
$provisionScript = Join-Path $root 'packaging\runtime-provision.ps1'
if (-not (Test-Path $provisionScript)) { throw "missing $provisionScript" }
Copy-Item $provisionScript $stageInstaller -Force

Write-Host '= 1b = stage yt-dlp + FFmpeg + aria2c'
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
$licenseDir = Join-Path $toolRoot 'licenses'
if (Test-Path $licenseDir) {
  Copy-Item (Join-Path $licenseDir '*.txt') $stageApp -ErrorAction SilentlyContinue
}
$updateKeysSrc = Join-Path $root 'packaging\update-public-keys.json'
if (Test-Path $updateKeysSrc) {
  Copy-Item $updateKeysSrc $stageApp -Force
} else {
  Write-Warning 'update-public-keys.json missing; updates will fail closed'
}

Write-Host '= 1c = stage ONE shared .NET 10 Desktop Runtime'
$dotnetRoot = Split-Path (Get-Command dotnet).Source -Parent
$coreRoot = Join-Path $dotnetRoot 'shared\Microsoft.NETCore.App'
$runtimeVer = $null
if (Test-Path -LiteralPath $coreRoot -PathType Container) {
  $runtimeVer = Get-ChildItem -LiteralPath $coreRoot -Directory |
    Where-Object {
      $_.Name -match '^10\.0\.\d+$' -and
      (Test-Path -LiteralPath (Join-Path $dotnetRoot "shared\Microsoft.WindowsDesktop.App\$($_.Name)") -PathType Container) -and
      (Test-Path -LiteralPath (Join-Path $dotnetRoot "host\fxr\$($_.Name)\hostfxr.dll") -PathType Leaf)
    } |
    Sort-Object { [version]$_.Name } -Descending |
    Select-Object -First 1 -ExpandProperty Name
}
if (-not $runtimeVer) {
  throw "No installed .NET 10.0.x runtime found under $dotnetRoot (need Microsoft.NETCore.App + Microsoft.WindowsDesktop.App + hostfxr)."
}
$coreSrc = Join-Path $dotnetRoot "shared\Microsoft.NETCore.App\$runtimeVer"
$deskSrc = Join-Path $dotnetRoot "shared\Microsoft.WindowsDesktop.App\$runtimeVer"
$fxrSrc  = Join-Path $dotnetRoot "host\fxr\$runtimeVer\hostfxr.dll"
$dotnetExeSrc = Join-Path $dotnetRoot 'dotnet.exe'
if (-not (Test-Path -LiteralPath $coreSrc -PathType Container)) { throw "Missing .NET $runtimeVer runtime directory: $coreSrc" }
if (-not (Test-Path -LiteralPath $deskSrc -PathType Container)) { throw "Missing .NET $runtimeVer desktop runtime directory: $deskSrc" }
if (-not (Test-Path -LiteralPath $fxrSrc  -PathType Leaf))      { throw "Missing .NET $runtimeVer hostfxr.dll: $fxrSrc" }
if (-not (Test-Path -LiteralPath $dotnetExeSrc -PathType Leaf)) { throw "Missing dotnet.exe: $dotnetExeSrc" }
foreach ($f in 'dotnet.exe', 'LICENSE.txt', 'ThirdPartyNotices.txt') {
  $p = Join-Path $dotnetRoot $f
  if (Test-Path -LiteralPath $p -PathType Leaf) { Copy-Item -LiteralPath $p -Destination $stageRuntime -Force }
}
$fxrDstDir = Join-Path $stageRuntime "host\fxr\$runtimeVer"
[IO.Directory]::CreateDirectory($fxrDstDir) | Out-Null
Copy-Item -LiteralPath $fxrSrc -Destination $fxrDstDir -Force
foreach ($pair in @(
    @{ name = 'Microsoft.NETCore.App'; src = $coreSrc },
    @{ name = 'Microsoft.WindowsDesktop.App'; src = $deskSrc })) {
  $dst = Join-Path $stageRuntime "shared\$($pair.name)\$runtimeVer"
  [IO.Directory]::CreateDirectory($dst) | Out-Null
  Copy-Item (Join-Path $pair.src '*') $dst -Recurse -Force
}
$runtimeSize = (Get-ChildItem $stageRuntime -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("shared runtime = {0:N0} MB (one copy)" -f $runtimeSize)

Write-Host '= 1d = stage browser connector'
# extension-firefox/ is gitignored build output: regenerate it from extension/ so
# a clean checkout always stages a complete, current Firefox package.
& (Join-Path $root 'extension\build-firefox.ps1') -NoZip
[IO.Directory]::CreateDirectory($stageConnector) | Out-Null
$connectorDevOnly = @('*.test.mjs', 'build-firefox.ps1', 'register-host.ps1', 'README-install.md', 'README.md', 'com.gannet.host.json')
foreach ($pair in @(
    @{ src = 'extension'; dst = 'chromium' },
    @{ src = 'extension-firefox'; dst = 'firefox' })) {
  $srcDir = Join-Path $root $pair.src
  $dstDir = Join-Path $stageConnector $pair.dst
  [IO.Directory]::CreateDirectory($dstDir) | Out-Null
  Copy-Item (Join-Path $srcDir '*') $dstDir -Recurse -Force
  foreach ($pat in $connectorDevOnly) {
    Get-ChildItem $dstDir -Recurse -File -Filter $pat | Remove-Item -Force
  }
}
$linksSrc = Join-Path $root 'packaging\connector-links.json'
$linksDst = Join-Path $stageConnector 'links.json'
if (Test-Path $linksSrc) {
  Copy-Item $linksSrc $linksDst -Force
} else {
  Set-Content -Path $linksDst -Value '{}' -Encoding utf8
}
$connectorCount = (Get-ChildItem $stageConnector -Recurse -File | Measure-Object).Count
Write-Host "staged connector = $connectorCount files"

Write-Host '= 2 = compile tiny native launchers'
$shellIcon = Join-Path $root 'src\Gannet.Shell\app.ico'
$shellManifest = Join-Path $root 'src\Gannet.Shell\app.manifest'
$reporterManifest = Join-Path $root 'src\Gannet.CrashReporter\app.manifest'
$hostManifest = Join-Path $root 'src\Gannet.Host\app.manifest'
$instIcon = Join-Path $root 'src\Gannet.Installer\app.ico'
$instManifest = Join-Path $root 'src\Gannet.Installer\app.manifest'
Build-Native 'LAUNCH_SHELL' (Join-Path $stageApp 'Gannet.Shell.exe') 'windows' $shellIcon $shellManifest
Build-Native 'LAUNCH_REPORTER' (Join-Path $stageApp 'Gannet.CrashReporter.exe') 'windows' $shellIcon $reporterManifest
Build-Native 'LAUNCH_HOST' (Join-Path $stageHost 'Gannet.Host.exe') 'console' '' $hostManifest
Build-Native 'LAUNCH_INSTALLER' (Join-Path $stageInstaller 'Gannet.Installer.exe') 'windows' $instIcon $instManifest
$bootstrap = Join-Path $root 'packaging\SetupGannet.native.exe'
Build-Native 'BOOTSTRAP' $bootstrap 'windows' $instIcon $instManifest

Write-Host '= 3 = zip payload'
[IO.Directory]::CreateDirectory((Join-Path $stagePayload 'app')) | Out-Null
[IO.Directory]::CreateDirectory((Join-Path $stagePayload 'host')) | Out-Null
[IO.Directory]::CreateDirectory((Join-Path $stagePayload 'runtime')) | Out-Null
[IO.Directory]::CreateDirectory((Join-Path $stagePayload 'installer')) | Out-Null
[IO.Directory]::CreateDirectory((Join-Path $stagePayload 'connector')) | Out-Null
Copy-Item (Join-Path $stageApp '*') (Join-Path $stagePayload 'app') -Recurse -Force
Copy-Item (Join-Path $stageHost '*') (Join-Path $stagePayload 'host') -Recurse -Force
Copy-Item (Join-Path $stageRuntime '*') (Join-Path $stagePayload 'runtime') -Recurse -Force
Copy-Item (Join-Path $stageInstaller '*') (Join-Path $stagePayload 'installer') -Recurse -Force
Copy-Item (Join-Path $stageConnector '*') (Join-Path $stagePayload 'connector') -Recurse -Force
$pruneLangs = @('cs', 'it', 'ja', 'ko', 'pl', 'pt-BR', 'tr', 'zh-Hans', 'zh-Hant')
@(Get-ChildItem (Join-Path $stagePayload 'runtime') -Recurse -Directory) |
  Where-Object { $_.Name -in $pruneLangs } |
  ForEach-Object { if (Test-Path $_.FullName) { Remove-Item $_.FullName -Recurse -Force } }

$stagedRuntimeRoot = ([IO.Path]::GetFullPath((Join-Path $stagePayload 'runtime'))).TrimEnd('\', '/')
$manifestExcludes = @('LICENSE.txt', 'ThirdPartyNotices.txt')
$manifestEntries = @{}
$sha256 = [Security.Cryptography.SHA256]::Create()
try {
  foreach ($file in (Get-ChildItem -LiteralPath $stagedRuntimeRoot -Recurse -File)) {
    $rel = $file.FullName.Substring($stagedRuntimeRoot.Length + 1).Replace('\', '/')
    if ($manifestExcludes -contains $rel) { continue }
    $stream = [IO.File]::OpenRead($file.FullName)
    try {
      $hashBytes = $sha256.ComputeHash($stream)
    } finally {
      $stream.Dispose()
    }
    $hex = ([BitConverter]::ToString($hashBytes) -replace '-', '').ToUpperInvariant()
    $manifestEntries[$rel] = $hex
  }
} finally {
  $sha256.Dispose()
}
$sortedRels = [string[]]@($manifestEntries.Keys)
[Array]::Sort($sortedRels, [StringComparer]::Ordinal)
$manifestLines = [string[]]@(foreach ($rel in $sortedRels) { "$($manifestEntries[$rel])  $rel" })
$manifestPath = Join-Path $stagePayload "installer\runtime-$runtimeVer.sha256"
[IO.File]::WriteAllLines($manifestPath, $manifestLines, [Text.UTF8Encoding]::new($false))
Write-Host "runtime manifest = $($manifestLines.Count) entries ($manifestPath)"

if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
  $stagePayload,
  $zipPath,
  [System.IO.Compression.CompressionLevel]::SmallestSize,
  $false
)
Write-Host ("payload.zip = {0:N0} MB" -f ((Get-Item $zipPath).Length / 1MB))

Write-Host '= 4 = append payload to the native bootstrap'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$exe = Join-Path $dist 'SetupGannet.exe'
$fs = [IO.File]::Open($exe, [IO.FileMode]::Create, [IO.FileAccess]::Write)
try {
  $stub = [IO.File]::ReadAllBytes($bootstrap)
  $fs.Write($stub, 0, $stub.Length)
  $marker = [Text.Encoding]::ASCII.GetBytes('READEM_PAYLOAD_V1')
  $fs.Write($marker, 0, $marker.Length)
  $len = [BitConverter]::GetBytes([int64](Get-Item $zipPath).Length)
  $fs.Write($len, 0, $len.Length)
  $zip = [IO.File]::ReadAllBytes($zipPath)
  $fs.Write($zip, 0, $zip.Length)
} finally { $fs.Dispose() }
Write-Host ("SetupGannet.exe = {0:N0} MB at {1}" -f ((Get-Item $exe).Length / 1MB), $exe)

foreach ($stage in 'stage-app', 'stage-host', 'stage-installer', 'stage-runtime', 'stage-connector', 'stage-payload') {
  $p = Join-Path $root "packaging\$stage"
  if (Test-Path $p) { Remove-Item $p -Recurse -Force }
}
Remove-Item $bootstrap -Force -ErrorAction SilentlyContinue
Write-Host 'BUILD DONE'

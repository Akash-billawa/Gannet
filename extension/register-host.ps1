# Registers the ReaDM native messaging host for the CURRENT USER (HKCU keys,
# no admin required). Generates the real host manifests (built ReaDM.Host.exe
# path + extension ids) into %LOCALAPPDATA%\ReaDM - the same directory the shell
# writes - then points each selected browser's NativeMessagingHosts key at the
# manifest shape that browser reads:
#
#   Chromium (Chrome, Edge, Opera, forks): allowed_origins  com.readm.host.json
#   Firefox:                               allowed_extensions com.readm.host.firefox.json
#
# Usage (after "Load unpacked" / "Load Temporary Add-on" shows the id):
#   pwsh extension\register-host.ps1 -ExtensionId "abcdefghijklmnopqrstuvwxyzabcdef"
#   pwsh extension\register-host.ps1 -ExtensionId "..." -Browsers Chrome,Edge,Opera
#   pwsh extension\register-host.ps1 -Browsers Firefox
#   pwsh extension\register-host.ps1 -ExtensionId "..." -Browsers Chrome,Firefox -FirefoxId "my-dev-id@readm"
#
# Optional: -HostExe <path> to override auto-detection (searches Release then
# Debug builds under src\ReaDM.Host\bin).
param(
    [string[]]$ExtensionId = @(),
    [string[]]$Browsers = @("Chrome", "Edge"),
    [string]$FirefoxId = "readm-connector@example.com",
    [string]$HostExe = ""
)

$ErrorActionPreference = "Stop"

# Normalize comma-separated values: "pwsh -File ... -Browsers Chrome,Edge"
# passes a single literal string (no array splitting with -File).
$ExtensionId = @($ExtensionId | ForEach-Object { $_ -split "," } | Where-Object { $_ } | ForEach-Object { $_.Trim() })
$Browsers = @($Browsers | ForEach-Object { $_ -split "," } | Where-Object { $_ } | ForEach-Object { $_.Trim() })
foreach ($b in $Browsers) {
    if ($b -notin @("Chrome", "Edge", "Opera", "Firefox")) {
        throw "Unknown browser '$b' (valid: Chrome, Edge, Opera, Firefox)"
    }
}
$chromiumBrowsers = @($Browsers | Where-Object { $_ -ne "Firefox" })
if ($chromiumBrowsers.Count -gt 0 -and $ExtensionId.Count -eq 0) {
    throw "Pass -ExtensionId for the Chromium browser(s): $($chromiumBrowsers -join ', ')"
}
if ($Browsers -contains "Firefox" -and (-not $FirefoxId -or $FirefoxId -notmatch "@")) {
    throw "FirefoxId must be the add-on id with an '@' (got '$FirefoxId')."
}

if (-not $HostExe) {
    $candidates = @(
        (Join-Path $PSScriptRoot "..\src\ReaDM.Host\bin\Release\net8.0\ReaDM.Host.exe"),
        (Join-Path $PSScriptRoot "..\src\ReaDM.Host\bin\Debug\net8.0\ReaDM.Host.exe")
    )
    $HostExe = ($candidates | Where-Object { Test-Path $_ } | Select-Object -First 1)
    if (-not $HostExe) { throw "ReaDM.Host.exe not found (build it first) or pass -HostExe." }
}
$HostExe = (Resolve-Path $HostExe).Path

$manifestDir = Join-Path $env:LOCALAPPDATA "ReaDM"
New-Item -ItemType Directory -Force -Path $manifestDir | Out-Null

$chromiumManifestPath = Join-Path $manifestDir "com.readm.host.json"
$firefoxManifestPath = Join-Path $manifestDir "com.readm.host.firefox.json"

if ($chromiumBrowsers.Count -gt 0) {
    [ordered]@{
        name            = "com.readm.host"
        description     = "ReaDM native messaging host"
        path            = $HostExe
        type            = "stdio"
        allowed_origins = @($ExtensionId | ForEach-Object {
            if ($_ -like "chrome-extension://*") { $_ } else { "chrome-extension://$_/" }
        })
    } | ConvertTo-Json | Set-Content -Path $chromiumManifestPath -Encoding utf8
}
if ($Browsers -contains "Firefox") {
    [ordered]@{
        name               = "com.readm.host"
        description        = "ReaDM native messaging host"
        path               = $HostExe
        type               = "stdio"
        allowed_extensions = @($FirefoxId)
    } | ConvertTo-Json | Set-Content -Path $firefoxManifestPath -Encoding utf8
}

foreach ($browser in $Browsers) {
    switch ($browser) {
        "Chrome"  { $keyPath = "HKCU:\Software\Google\Chrome\NativeMessagingHosts\com.readm.host"; $target = $chromiumManifestPath }
        "Edge"    { $keyPath = "HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\com.readm.host"; $target = $chromiumManifestPath }
        "Opera"   { $keyPath = "HKCU:\Software\Opera Software\NativeMessagingHosts\com.readm.host"; $target = $chromiumManifestPath }
        "Firefox" { $keyPath = "HKCU:\Software\Mozilla\NativeMessagingHosts\com.readm.host"; $target = $firefoxManifestPath }
    }
    New-Item -Path $keyPath -Force | Out-Null
    Set-Item -Path $keyPath -Value $target
}

Write-Host "Registered ReaDM host for: $($Browsers -join ', ')"
Write-Host "  host exe: $HostExe"
if ($chromiumBrowsers.Count -gt 0) { Write-Host "  chromium manifest: $chromiumManifestPath" }
if ($Browsers -contains "Firefox") { Write-Host "  firefox manifest:  $firefoxManifestPath (id: $FirefoxId)" }

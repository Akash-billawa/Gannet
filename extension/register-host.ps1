# Registers the ReaDM native messaging host for the CURRENT USER (HKCU keys,
# no admin required). Generates the real host manifest with the built
# ReaDM.Host.exe path and the extension id(s) you pass in, then points each
# supported browser's NativeMessagingHosts registry key at it.
#
# Usage (after "Load unpacked" shows the extension id):
#   pwsh extension\register-host.ps1 -ExtensionId "abcdefghijklmnopqrstuvwxyzabcdef"
#   pwsh extension\register-host.ps1 -ExtensionId "..." -Browsers Chrome,Edge,Firefox
#   pwsh extension\register-host.ps1 -ExtensionId "..." -FirefoxId "my-dev-id@readm"
#
# Optional: -HostExe <path> to override auto-detection (searches Debug then
# Release builds under src\ReaDM.Host\bin).
param(
    [Parameter(Mandatory = $true)][string[]]$ExtensionId,
    [string[]]$Browsers = @("Chrome", "Edge"),
    [string]$FirefoxId = "",
    [string]$HostExe = ""
)

$ErrorActionPreference = "Stop"

# Normalize comma-separated values: "pwsh -File ... -Browsers Chrome,Edge"
# passes a single literal string (no array splitting with -File).
$ExtensionId = @($ExtensionId | ForEach-Object { $_ -split "," } | Where-Object { $_ } | ForEach-Object { $_.Trim() })
$Browsers = @($Browsers | ForEach-Object { $_ -split "," } | Where-Object { $_ } | ForEach-Object { $_.Trim() })
foreach ($b in $Browsers) {
    if ($b -notin @("Chrome", "Edge", "Firefox")) { throw "Unknown browser '$b' (valid: Chrome, Edge, Firefox)" }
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

$manifestDir = Join-Path $env:LOCALAPPDATA "ReaDM.Host"
New-Item -ItemType Directory -Force -Path $manifestDir | Out-Null

$manifest = [ordered]@{
    name            = "com.readm.host"
    description     = "ReaDM native messaging host"
    path            = $HostExe
    type            = "stdio"
    allowed_origins = @($ExtensionId | ForEach-Object { "chrome-extension://$_/" })
}
if ($FirefoxId) { $manifest["allowed_extensions"] = @($FirefoxId) }

$manifestPath = Join-Path $manifestDir "com.readm.host.json"
$manifest | ConvertTo-Json | Set-Content -Path $manifestPath -Encoding utf8

foreach ($browser in $Browsers) {
    $keyPath = switch ($browser) {
        "Chrome"  { "HKCU:\Software\Google\Chrome\NativeMessagingHosts\com.readm.host" }
        "Edge"    { "HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\com.readm.host" }
        "Firefox" { "HKCU:\Software\Mozilla\NativeMessagingHosts\com.readm.host" }
    }
    New-Item -Path $keyPath -Force | Out-Null
    Set-Item -Path $keyPath -Value $manifestPath
}

Write-Host "Registered ReaDM host for: $($Browsers -join ', ')"
Write-Host "  host exe: $HostExe"
Write-Host "  manifest: $manifestPath"

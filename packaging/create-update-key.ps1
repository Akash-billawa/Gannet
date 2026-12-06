param(
    [string]$KeyId = "stable",
    [string]$PrivateKeyPath = (Join-Path $env:USERPROFILE ".gannet-update-private.key"),
    [string]$PublicKeysPath = (Join-Path $PSScriptRoot "update-public-keys.json")
)

$ErrorActionPreference = 'Stop'

$pythonCmd = Get-Command python -ErrorAction SilentlyContinue
if (-not $pythonCmd) {
    $pythonCmd = Get-Command py -ErrorAction SilentlyContinue
}
if (-not $pythonCmd) {
    throw 'Python (python or py) was not found on PATH.'
}

$repoRootNoSep = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\', '/')
$repoRootPrefix = $repoRootNoSep + [System.IO.Path]::DirectorySeparatorChar
$resolvedPrivate = [System.IO.Path]::GetFullPath($PrivateKeyPath)

if ($resolvedPrivate.Equals($repoRootNoSep, [System.StringComparison]::OrdinalIgnoreCase) -or
    $resolvedPrivate.StartsWith($repoRootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw 'private key must live outside the repo.'
}

$ed25519Script = Join-Path $PSScriptRoot 'ed25519.py'
& $pythonCmd.Source $ed25519Script generate --out-private $resolvedPrivate --out-public-json $PublicKeysPath --key-id $KeyId
if ($LASTEXITCODE -ne 0) {
    throw "ed25519.py generate failed with exit code $LASTEXITCODE"
}

Write-Host ''
Write-Host 'Next steps:'
Write-Host '1. Commit ONLY packaging/update-public-keys.json.'
Write-Host "2. Store the contents of $resolvedPrivate as the GitHub repository secret UPDATE_SIGNING_PRIVATE_KEY_B64."
Write-Host '3. Never commit or share the private key file.'

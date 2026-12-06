param(
    [Parameter(Mandatory = $true)]
    [string]$PayloadFile,
    [string]$OutFile = (Join-Path (Join-Path $PSScriptRoot '..') 'dist\stable.json'),
    [string]$KeyId = "stable",
    [string]$PublicKeysPath = (Join-Path $PSScriptRoot 'update-public-keys.json')
)

$ErrorActionPreference = 'Stop'

$privateB64 = $env:UPDATE_SIGNING_PRIVATE_KEY_B64
if ([string]::IsNullOrWhiteSpace($privateB64)) {
    throw "UPDATE_SIGNING_PRIVATE_KEY_B64 is not set; refusing to produce an unsigned manifest."
}

$pythonCmd = Get-Command python -ErrorAction SilentlyContinue
if (-not $pythonCmd) {
    $pythonCmd = Get-Command py -ErrorAction SilentlyContinue
}
if (-not $pythonCmd) {
    throw 'Python (python or py) was not found on PATH.'
}

$ed25519Script = Join-Path $PSScriptRoot 'ed25519.py'
& $pythonCmd.Source $ed25519Script sign --private-key-base64 $privateB64.Trim() --payload-file $PayloadFile --key-id $KeyId --out $OutFile
if ($LASTEXITCODE -ne 0) {
    throw "ed25519.py sign failed with exit code $LASTEXITCODE"
}

& $pythonCmd.Source $ed25519Script verify --public-keys-json $PublicKeysPath --envelope $OutFile
if ($LASTEXITCODE -ne 0) {
    throw "ed25519.py verify failed with exit code $LASTEXITCODE"
}

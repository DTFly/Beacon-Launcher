param(
    [string]$OutputPath = "",
    [switch]$Force
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $repoRoot "build\update-signing-key.local.pem"
}

$OutputPath = [System.IO.Path]::GetFullPath($OutputPath)

if ((Test-Path $OutputPath) -and -not $Force) {
    throw "Signing key already exists: $OutputPath. Use -Force only when rotating keys; old installs cannot trust the new key."
}

$openssl = Get-Command openssl -ErrorAction SilentlyContinue
if ($null -eq $openssl) {
    throw "openssl was not found."
}

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutputPath) | Out-Null

& $openssl.Source ecparam -name prime256v1 -genkey -noout -out $OutputPath
if ($LASTEXITCODE -ne 0) {
    throw "Failed to generate the private key."
}

$tempDer = [System.IO.Path]::GetTempFileName()
try {
    & $openssl.Source ec -in $OutputPath -pubout -outform DER -out $tempDer 2>$null
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to export the public key."
    }

    $publicKey = [Convert]::ToBase64String(
        [System.IO.File]::ReadAllBytes($tempDer))
}
finally {
    Remove-Item -Force -ErrorAction SilentlyContinue $tempDer
}

Write-Host "Private key: $OutputPath"
Write-Host "Back it up. Losing it means installed launchers cannot verify future updates."
Write-Host ""
Write-Host "Paste this public key into UpdateTrust.PublicKeyBase64:"
Write-Host $publicKey

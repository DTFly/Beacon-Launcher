param(
    [string]$Version = "",
    [string]$Notes = "",
    [string]$Repository = "DTFly/Beacon-Launcher",
    [string]$OutputDirectory = "",
    [string]$PrivateKeyPath = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$props = Get-Content (Join-Path $repoRoot "Directory.Build.props")
    $Version = $props.Project.PropertyGroup.VersionPrefix
}

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repoRoot "build\release"
}

if ([string]::IsNullOrWhiteSpace($PrivateKeyPath)) {
    $PrivateKeyPath = Join-Path $repoRoot "build\update-signing-key.local.pem"
}

$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
$PrivateKeyPath = [System.IO.Path]::GetFullPath($PrivateKeyPath)

if (-not (Test-Path $PrivateKeyPath)) {
    throw "Update signing key not found: $PrivateKeyPath. Run build\generate-update-key.ps1 first."
}

# The private key must never be tracked by Git.
if ($PrivateKeyPath.StartsWith($repoRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
    $relativeKey = $PrivateKeyPath.Substring($repoRoot.Length).TrimStart([char[]]@('\', '/'))
    $trackedKey = & git -C $repoRoot ls-files -- $relativeKey 2>$null
    if (-not [string]::IsNullOrWhiteSpace($trackedKey)) {
        throw "The update signing key is tracked by Git. Remove it and clean history before releasing."
    }
}

$openssl = Get-Command openssl -ErrorAction SilentlyContinue
if ($null -eq $openssl) {
    throw "openssl is required to sign the update manifest."
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

& (Join-Path $PSScriptRoot "publish.ps1") `
    -Configuration Release `
    -Runtime win-x64 `
    -OutputDirectory $OutputDirectory `
    -Version $Version

$publishedExe = Join-Path $OutputDirectory "Beacon.App.exe"
if (-not (Test-Path $publishedExe)) {
    throw "Beacon.App.exe was not found in the publish output."
}

$assetName = "BeaconLauncher-$Version-win-x64.exe"
$assetPath = Join-Path $OutputDirectory $assetName
Move-Item -Force -Path $publishedExe -Destination $assetPath

$hash = (Get-FileHash -Algorithm SHA256 -Path $assetPath).Hash.ToUpperInvariant()
$size = (Get-Item $assetPath).Length
$publishedAt = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
$assetUrl = "https://github.com/$Repository/releases/download/v$Version/$assetName"

$manifest = [ordered]@{
    version = $Version
    publishedAt = $publishedAt
    notes = $Notes
    assets = @(
        [ordered]@{
            rid = "win-x64"
            urls = @($assetUrl)
            sha256 = $hash
            size = $size
        }
    )
}

$manifestJson = $manifest | ConvertTo-Json -Depth 6
$manifestPath = Join-Path $OutputDirectory "latest.json"
$signaturePath = Join-Path $OutputDirectory "latest.json.sig"

# Windows PowerShell's utf8 encoding writes a BOM; sign exact bytes without one.
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($manifestPath, $manifestJson, $utf8)

& $openssl.Source dgst -sha256 -sign $PrivateKeyPath -out $signaturePath $manifestPath
if ($LASTEXITCODE -ne 0) {
    throw "Failed to sign the update manifest."
}

Write-Host "Release files:"
Write-Host "  $assetPath"
Write-Host "  $manifestPath"
Write-Host "  $signaturePath"
Write-Host ""
Write-Host "Upload all three files to a GitHub release tagged v$Version."

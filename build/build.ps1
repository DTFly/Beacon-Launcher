param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot

dotnet build (Join-Path $repoRoot "Beacon.sln") -c $Configuration
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

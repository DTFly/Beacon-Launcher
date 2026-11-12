param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$testProject = Join-Path $repoRoot "tests\Beacon.Core.Tests\Beacon.Core.Tests.csproj"

# xUnit v3 uses Microsoft.Testing.Platform. Running the test executable
# directly avoids VSTest/named-pipe issues in restricted environments.
dotnet run --project $testProject -c $Configuration
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

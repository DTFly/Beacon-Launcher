param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug"
)

# Unit tests only. Do not add repeated UI window-size/resize/drag checks here;
# once window behavior has passed, it must not be re-tested.
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$testProject = Join-Path $repoRoot "tests\Beacon.Core.Tests\Beacon.Core.Tests.csproj"
$testDll = Join-Path $repoRoot "tests\Beacon.Core.Tests\bin\$Configuration\net10.0\Beacon.Core.Tests.dll"

# xUnit v3 uses Microsoft.Testing.Platform. Run the test host through the
# dotnet driver so the process keeps the caller's integrity level even in
# restricted environments; avoid VSTest/named-pipe indirection.
dotnet build $testProject -c $Configuration
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

dotnet exec $testDll
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

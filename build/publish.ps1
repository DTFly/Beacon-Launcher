param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$OutputDirectory = "",
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repoRoot "build\publish"
}
elseif (-not [System.IO.Path]::IsPathRooted($OutputDirectory)) {
    $OutputDirectory = Join-Path $repoRoot $OutputDirectory
}
$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)

$project = Join-Path $repoRoot "src\Beacon.App\Beacon.App.csproj"

$versionArgs = @()
if (-not [string]::IsNullOrWhiteSpace($Version)) {
    $assemblyVersion = if (($Version -split '\.').Count -ge 4) {
        $Version
    }
    else {
        "$Version.0"
    }

    $versionArgs = @(
        "-p:Version=$Version",
        "-p:VersionPrefix=$Version",
        "-p:AssemblyVersion=$assemblyVersion",
        "-p:FileVersion=$assemblyVersion"
    )
}

# Trim only framework/Avalonia assemblies marked trimmable. Beacon assemblies stay intact
# so reflection-based JSON serialization keeps working. IL2026/IL2104 are related analyzer hints.
dotnet publish $project `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:PublishTrimmed=true `
    -p:TrimMode=partial `
    -p:NoWarn=IL2026%3BIL2104 `
    -p:DebugType=None `
    -o $OutputDirectory `
    @versionArgs

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

Write-Host "Published to: $OutputDirectory"

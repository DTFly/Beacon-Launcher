param(
    [switch]$SkipGradleBuild,
    [string]$ManualTestDirectory = ""
)

$ErrorActionPreference = "Stop"

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
if ([string]::IsNullOrWhiteSpace($ManualTestDirectory)) {
    $localProperties = Join-Path $repositoryRoot "local.properties"
    if (Test-Path -LiteralPath $localProperties) {
        $entry = Get-Content -Encoding UTF8 -LiteralPath $localProperties |
            Where-Object { $_ -match '^\s*beacon\.manualTestDirectory\s*=' } |
            Select-Object -First 1
        if ($entry) {
            $ManualTestDirectory = ($entry -split '=', 2)[1].Trim()
        }
    }
}
$projectDirectory = Join-Path $PSScriptRoot "portable-bootstrap"
$manifestFile = Join-Path $projectDirectory "Cargo.toml"
$portableDirectory = Join-Path $repositoryRoot "app\build\portable"
$payloadDirectory = Join-Path $portableDirectory "payload"
$dependenciesManifest = Join-Path $portableDirectory "dependencies.tsv"
$payloadArchive = Join-Path $portableDirectory "payload.zip"
$outputDirectory = Join-Path $repositoryRoot "dist"
$outputExecutable = Join-Path $outputDirectory "BeaconLauncher.exe"

if ($SkipGradleBuild) {
    $payloadJar = Join-Path $payloadDirectory "app.jar"
    $sourceRoots = @(
        (Join-Path $repositoryRoot "app\src\main"),
        (Join-Path $repositoryRoot "core"),
        (Join-Path $repositoryRoot "infrastructure"),
        (Join-Path $repositoryRoot "library")
    )
    $latestSource = $sourceRoots |
        Where-Object { Test-Path -LiteralPath $_ } |
        ForEach-Object { Get-ChildItem -LiteralPath $_ -Recurse -File -Filter "*.kt" } |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First 1
    if (-not (Test-Path -LiteralPath $payloadJar)) {
        throw "Portable payload is missing. Run the build without -SkipGradleBuild."
    }
    if ($null -ne $latestSource -and (Get-Item -LiteralPath $payloadJar).LastWriteTimeUtc -lt $latestSource.LastWriteTimeUtc) {
        throw "Portable payload is older than the Kotlin sources. Run the build without -SkipGradleBuild."
    }
}

if (-not $SkipGradleBuild) {
    & (Join-Path $repositoryRoot "gradlew.bat") ":app:preparePortableRuntime" "--no-configuration-cache" "--console=plain"
    if ($LASTEXITCODE -ne 0) {
        throw "Gradle portable runtime preparation failed with exit code $LASTEXITCODE."
    }
}

if (-not (Test-Path -LiteralPath $payloadDirectory)) {
    throw "The portable payload directory was not found: $payloadDirectory"
}
if (-not (Test-Path -LiteralPath $dependenciesManifest)) {
    throw "The dependency manifest was not found: $dependenciesManifest"
}

New-Item -ItemType Directory -Force -Path $portableDirectory, $outputDirectory | Out-Null
if (Test-Path -LiteralPath $payloadArchive) {
    Remove-Item -LiteralPath $payloadArchive -Force
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::Open(
    $payloadArchive,
    [System.IO.Compression.ZipArchiveMode]::Create
)
try {
    foreach ($file in Get-ChildItem -LiteralPath $payloadDirectory -Filter "*.jar" -File | Sort-Object Name) {
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $archive,
            $file.FullName,
            $file.Name,
            [System.IO.Compression.CompressionLevel]::Optimal
        )
    }
    [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $archive,
        $dependenciesManifest,
        "dependencies.tsv",
        [System.IO.Compression.CompressionLevel]::Optimal
    )
}
finally {
    $archive.Dispose()
}

$previousPayload = $env:BEACON_PAYLOAD
$previousDependencies = $env:BEACON_DEPENDENCIES
$env:BEACON_PAYLOAD = $payloadArchive
$env:BEACON_DEPENDENCIES = $dependenciesManifest
try {
    & cargo build --manifest-path $manifestFile --release --locked
    if ($LASTEXITCODE -ne 0) {
        throw "Portable bootstrap build failed with exit code $LASTEXITCODE."
    }
}
finally {
    if ($null -eq $previousPayload) {
        Remove-Item Env:BEACON_PAYLOAD -ErrorAction SilentlyContinue
    }
    else {
        $env:BEACON_PAYLOAD = $previousPayload
    }
    if ($null -eq $previousDependencies) {
        Remove-Item Env:BEACON_DEPENDENCIES -ErrorAction SilentlyContinue
    }
    else {
        $env:BEACON_DEPENDENCIES = $previousDependencies
    }
}

$builtExecutable = Join-Path $projectDirectory "target\release\beacon-launcher-bootstrap.exe"
if (-not (Test-Path -LiteralPath $builtExecutable)) {
    throw "Expected Rust bootstrap was not produced at $builtExecutable"
}
Copy-Item -LiteralPath $builtExecutable -Destination $outputExecutable -Force

if (-not [string]::IsNullOrWhiteSpace($ManualTestDirectory) -and (Test-Path -LiteralPath $ManualTestDirectory)) {
    Copy-Item -LiteralPath $outputExecutable -Destination (Join-Path $ManualTestDirectory "BeaconLauncher.exe") -Force
}

$file = Get-Item -LiteralPath $outputExecutable
$hash = (Get-FileHash -LiteralPath $outputExecutable -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Output "Portable executable: $outputExecutable"
Write-Output "UI toolkit: Kotlin + Compose Desktop + Material 3 foundation"
Write-Output "Java mode: system Java 17+ (no bundled runtime)"
Write-Output "Dependencies: verified files in .bl\dependencies; build runtime in .bl\runtime"
Write-Output "Size: $([math]::Round($file.Length / 1MB, 2)) MB"
Write-Output "SHA-256: $hash"

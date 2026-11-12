namespace Beacon.Core.Versions;

public sealed record VersionSummary(
    string FolderName,
    string VersionId,
    string? BaseVersion,
    LoaderKind Loader,
    string? LoaderVersion,
    int? JavaMajor,
    bool Isolated,
    string GameDirectory,
    bool ClientJarExists,
    bool AssetIndexExists,
    int ApplicableLibraries,
    int MissingLibraries,
    string VersionJsonPath);

public sealed record VersionScanError(string Path, string Message);

public sealed record VersionScanResult(
    IReadOnlyList<VersionSummary> Versions,
    IReadOnlyList<VersionScanError> Errors);

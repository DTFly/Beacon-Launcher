using Beacon.Core.Auth;
using Beacon.Core.Files;
using Beacon.Core.Java;
using Beacon.Core.Versions;

namespace Beacon.Core.Launching;

public sealed record ClasspathEntry(string Path, bool Exists, string Kind);

public sealed record MissingFile(string Path, string Kind, string? Url);

public sealed record LaunchPlan(
    string FolderId,
    string FolderName,
    string FolderPath,
    string VersionName,
    string VersionId,
    string? BaseVersion,
    LoaderKind Loader,
    string? LoaderVersion,
    bool Isolated,
    string GameDirectory,
    string VersionDirectory,
    string AssetsDirectory,
    string? AssetIndexId,
    string AssetIndexPath,
    bool AssetIndexExists,
    string ClientJarPath,
    bool ClientJarExists,
    string NativesDirectory,
    bool ModernNatives,
    string MainClass,
    int MemoryMinMb,
    int MemoryMaxMb,
    JavaInfo Java,
    int? RequiredJavaMajor,
    string JavaMode,
    string? JavaWarning,
    LaunchSession Session,
    IReadOnlyList<string> JvmArguments,
    IReadOnlyList<string> GameArguments,
    IReadOnlyList<ClasspathEntry> Classpath,
    IReadOnlyList<ClasspathEntry> NativeJars,
    IReadOnlyList<MissingFile> MissingFiles,
    IReadOnlyList<string> Warnings,
    string CommandPreview,
    LegacyAssetLayout? LegacyAssets = null);

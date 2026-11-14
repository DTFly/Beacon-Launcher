using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Versions;

namespace Beacon.Core.Install;

public sealed class InstallException : Exception
{
    public InstallException(string message) : base(message)
    {
    }

    public InstallException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed record MinecraftVersionInfo(
    string Id,
    string Type,
    string Url,
    string? Sha1,
    long? Size,
    DateTimeOffset ReleaseTime)
{
    public bool IsRelease => string.Equals(Type, "release", StringComparison.OrdinalIgnoreCase);
}

public sealed record LoaderVersionInfo(
    LoaderKind Loader,
    string Version,
    bool Stable,
    string? Label = null);

public sealed record GameInstallRequest(
    GameFolder Folder,
    string InstanceName,
    string MinecraftVersion,
    LoaderKind Loader,
    string? LoaderVersion,
    string? JavaPath,
    MirrorMode Mirror);

public sealed record InstallProgress(
    string Phase,
    int Completed,
    int Total,
    string? CurrentItem = null,
    bool IsBytes = false);

public sealed record GameInstallResult(
    string FolderId,
    string FolderName,
    string InstanceName,
    string MinecraftVersion,
    LoaderKind Loader,
    string? LoaderVersion,
    string VersionDirectory,
    string VersionJsonPath,
    string ClientJarPath,
    IReadOnlyList<string> Warnings);

public sealed record InstanceDetails(
    GameFolder Folder,
    VersionSummary Summary,
    string VersionDirectory,
    string VersionJsonPath,
    string? MinecraftVersion,
    LoaderKind Loader,
    string? LoaderVersion);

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

public enum MinecraftVersionKind
{
    Release,
    Snapshot,
    AprilFools,
    OldBeta,
    OldAlpha,
    Unknown,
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

    public MinecraftVersionKind Kind
    {
        get
        {
            if (IsRelease)
                return MinecraftVersionKind.Release;

            if (string.Equals(Type, "old_beta", StringComparison.OrdinalIgnoreCase))
                return MinecraftVersionKind.OldBeta;

            if (string.Equals(Type, "old_alpha", StringComparison.OrdinalIgnoreCase))
                return MinecraftVersionKind.OldAlpha;

            if (string.Equals(Type, "snapshot", StringComparison.OrdinalIgnoreCase))
            {
                var releaseDate = ReleaseTime.ToOffset(TimeSpan.FromHours(8));
                return releaseDate.Month == 4 && releaseDate.Day == 1
                    ? MinecraftVersionKind.AprilFools
                    : MinecraftVersionKind.Snapshot;
            }

            return MinecraftVersionKind.Unknown;
        }
    }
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

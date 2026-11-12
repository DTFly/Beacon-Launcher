using Beacon.Core.Install;

namespace Beacon.App.Views.Download;

public sealed record ManifestVersionItem(
    string Id,
    string Type,
    string TypeLabel,
    string ReleaseText,
    VersionManifestEntry Entry);

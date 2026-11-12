using Beacon.Core.Configuration;

namespace Beacon.Core.GameFolders;

public sealed class GameFolder
{
    public const string CurrentId = "current";
    public const string OfficialId = "official";

    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Path { get; init; }
    public GameFolderKind Kind { get; init; }
    public bool Exists { get; init; }
    public string? Error { get; init; }

    public bool IsBuiltIn => Kind is GameFolderKind.Current or GameFolderKind.Official;
    public string VersionDirectory => System.IO.Path.Combine(Path, "versions");
}

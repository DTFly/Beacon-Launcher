namespace Beacon.Core.Mods;

public enum ModSource
{
    CurseForge,
    Modrinth,
}

public enum ModSort
{
    Default,
    Popular,
    Updated,
    Downloads,
    Name,
    Relevance,
    Newest,
}

public sealed record ModProject(
    ModSource Source,
    string Id,
    string Slug,
    string Name,
    string Summary,
    string? Author,
    long DownloadCount,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<string> Categories,
    string? IconUrl);

public sealed record ModFile(
    ModSource Source,
    string ProjectId,
    string Id,
    string DisplayName,
    string FileName,
    int ReleaseType,
    DateTimeOffset? Date,
    long Length,
    string? Sha1,
    IReadOnlyList<string> GameVersions,
    IReadOnlyList<string> Loaders,
    string? DownloadUrl)
{
    public string ReleaseLabel => ReleaseType switch
    {
        1 => "正式版",
        2 => "测试版",
        3 => "Alpha",
        _ => "未知",
    };
}

public sealed record ModCategory(string Id, string Name);

public sealed record ModSearchResult(
    IReadOnlyList<ModProject> Projects,
    int TotalCount);

public sealed record ModFilePage(
    IReadOnlyList<ModFile> Files,
    int TotalCount);

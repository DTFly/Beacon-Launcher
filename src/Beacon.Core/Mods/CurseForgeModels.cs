namespace Beacon.Core.Mods;

public sealed class CurseForgeException : Exception
{
    public CurseForgeException(string message) : base(message)
    {
    }

    public CurseForgeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed record CurseForgeMod(
    int Id,
    string Name,
    string Slug,
    string Summary,
    string? Author,
    long DownloadCount,
    DateTimeOffset? DateModified,
    string? IconUrl);

public sealed record CurseForgeFile(
    int Id,
    int ModId,
    string DisplayName,
    string FileName,
    int ReleaseType,
    DateTimeOffset? FileDate,
    long FileLength,
    string? Sha1,
    IReadOnlyList<string> GameVersions)
{
    public string ReleaseLabel => ReleaseType switch
    {
        1 => "正式版",
        2 => "测试版",
        3 => "Alpha",
        _ => "未知",
    };
}

public sealed record CurseForgeCategory(int Id, string Name);

public sealed record CurseForgeSearchResult(
    IReadOnlyList<CurseForgeMod> Mods,
    int TotalCount);

public sealed record CurseForgeFilePage(
    IReadOnlyList<CurseForgeFile> Files,
    int TotalCount);

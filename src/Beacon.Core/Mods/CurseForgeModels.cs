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

public sealed record CurseForgeFilePage(
    IReadOnlyList<CurseForgeFile> Files,
    int TotalCount);

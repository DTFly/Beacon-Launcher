namespace Beacon.Core.Files;

public enum RepairItemKind
{
    ClientJar,
    Library,
    Native,
    AssetIndex,
    AssetObject,
    LoggingConfig,
    VersionJson,
}

public sealed record RepairItem(
    string Path,
    RepairItemKind Kind,
    string? Url,
    string? Sha1,
    long? Size,
    string DisplayName)
{
    public string KindName => GetKindName(Kind);

    public static string GetKindName(RepairItemKind kind) => kind switch
    {
        RepairItemKind.ClientJar => "客户端 Jar",
        RepairItemKind.Library => "类路径库",
        RepairItemKind.Native => "本地库",
        RepairItemKind.AssetIndex => "资源索引",
        RepairItemKind.AssetObject => "资源对象",
        RepairItemKind.LoggingConfig => "日志配置",
        RepairItemKind.VersionJson => "版本 JSON",
        _ => "文件",
    };
}

public sealed record RepairIssue(string Path, RepairItemKind Kind, string Message);

public sealed record RepairProgress(
    string Phase,
    int Completed,
    int Total,
    long BytesDownloaded,
    long BytesPerSecond,
    string? CurrentFile);

public sealed record RepairFailure(string Path, string Kind, string Message);

public sealed record RepairResult(
    int Checked,
    int Downloaded,
    int Skipped,
    int Failed,
    long BytesDownloaded,
    long HttpRequests,
    TimeSpan Duration,
    IReadOnlyList<RepairFailure> Failures,
    IReadOnlyList<string> Warnings)
{
    public bool Succeeded => Failed == 0;
}

public sealed record AssetRepairPlan(
    IReadOnlyList<RepairItem> Items,
    IReadOnlyList<RepairIssue> Issues,
    IReadOnlyList<string> Warnings);

public sealed record DownloadOutcome(bool Downloaded, long BytesDownloaded, int HttpRequests);

public sealed class RepairException : Exception
{
    public RepairException(string message) : base(message)
    {
    }

    public RepairException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public sealed class DownloadFailedException : Exception
{
    public DownloadFailedException(string message) : base(message)
    {
    }

    public DownloadFailedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

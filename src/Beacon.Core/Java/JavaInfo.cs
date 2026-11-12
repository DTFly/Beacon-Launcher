namespace Beacon.Core.Java;

public sealed record JavaInfo(
    string Path,
    int MajorVersion,
    bool Is64Bit,
    string Source,
    string VersionString)
{
    public string BitnessText => Is64Bit ? "64 位" : "32 位";

    public string DisplayName => $"Java {MajorVersion} · {BitnessText} · {Source}";

    public string DisplayLine => $"{DisplayName} · {Path}";
}

public sealed record JavaScanResult(
    IReadOnlyList<JavaInfo> Javas,
    IReadOnlyList<string> Warnings);

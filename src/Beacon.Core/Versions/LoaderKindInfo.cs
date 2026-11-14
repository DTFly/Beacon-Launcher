namespace Beacon.Core.Versions;

public static class LoaderKindInfo
{
    public static string DisplayName(this LoaderKind loader) => loader switch
    {
        LoaderKind.Fabric => "Fabric",
        LoaderKind.Forge => "Forge",
        LoaderKind.NeoForge => "NeoForge",
        LoaderKind.Quilt => "Quilt",
        _ => "原版",
    };

    public static string Format(this VersionSummary version)
    {
        var name = version.Loader.DisplayName();
        return string.IsNullOrWhiteSpace(version.LoaderVersion)
            ? name
            : $"{name} {version.LoaderVersion}";
    }

    public static string NormalizeToken(string loader) => loader.ToLowerInvariant() switch
    {
        "fabric" => "Fabric",
        "forge" => "Forge",
        "neoforge" => "NeoForge",
        "quilt" => "Quilt",
        "liteloader" => "LiteLoader",
        "rift" => "Rift",
        _ => loader,
    };
}

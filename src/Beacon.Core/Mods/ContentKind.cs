namespace Beacon.Core.Mods;

public enum ContentKind
{
    Mod,
    Modpack,
    ResourcePack,
    Shader,
    DataPack,
    World,
}

public static class ContentKindInfo
{
    public static string DisplayName(this ContentKind kind) => kind switch
    {
        ContentKind.Mod => "Mod",
        ContentKind.Modpack => "整合包",
        ContentKind.ResourcePack => "资源包",
        ContentKind.Shader => "光影",
        ContentKind.DataPack => "数据包",
        ContentKind.World => "地图",
        _ => "内容",
    };

    public static int CurseForgeClassId(this ContentKind kind) => kind switch
    {
        ContentKind.Mod => 6,
        ContentKind.Modpack => 4471,
        ContentKind.ResourcePack => 12,
        ContentKind.DataPack => 6945,
        ContentKind.Shader => 6552,
        ContentKind.World => 17,
        _ => 6,
    };

    public static string? ModrinthProjectType(this ContentKind kind) => kind switch
    {
        ContentKind.Mod => "mod",
        ContentKind.Modpack => "modpack",
        ContentKind.ResourcePack => "resourcepack",
        ContentKind.Shader => "shader",
        ContentKind.DataPack => "datapack",
        ContentKind.World => null,
        _ => "mod",
    };

    public static string InstallFolder(this ContentKind kind) => kind switch
    {
        ContentKind.Mod => "mods",
        ContentKind.ResourcePack => "resourcepacks",
        ContentKind.Shader => "shaderpacks",
        ContentKind.DataPack => "datapacks",
        ContentKind.World => "saves",
        _ => "mods",
    };

    public static bool SupportsLoader(this ContentKind kind) =>
        kind is ContentKind.Mod or ContentKind.Modpack;

    public static bool SupportsModrinth(this ContentKind kind) =>
        kind != ContentKind.World;
}

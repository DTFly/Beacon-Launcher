namespace Beacon.App.Views.Download;

public enum DownloadSection
{
    Vanilla,
    Mod,
    Modpack,
    ResourcePack,
    DataPack,
    ShaderPack,
    Map,
}

public static class DownloadSectionInfo
{
    public static string Title(DownloadSection section) => section switch
    {
        DownloadSection.Mod => "Mod",
        DownloadSection.Modpack => "整合包",
        DownloadSection.ResourcePack => "资源包",
        DownloadSection.DataPack => "数据包",
        DownloadSection.ShaderPack => "光影",
        DownloadSection.Map => "地图",
        _ => "原版游戏",
    };
}

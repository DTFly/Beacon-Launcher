namespace Beacon.Core.Versions;

/// <summary>
/// 生成 Minecraft 中文 Wiki 的版本页面地址。
/// 现代版本直接打开“Java版&lt;版本号&gt;”；旧版/特殊版本回退到 Wiki 搜索。
/// </summary>
public static class VersionWiki
{
    public const string BaseUrl = "https://zh.minecraft.wiki";

    public static string GetUrl(string versionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(versionId);
        var id = versionId.Trim();

        if (NeedsSearch(id))
        {
            var query = Uri.EscapeDataString($"Java版 {id}");
            return $"{BaseUrl}/w/Special:Search?search={query}";
        }

        return $"{BaseUrl}/w/{Uri.EscapeDataString("Java版" + id)}";
    }

    private static bool NeedsSearch(string id)
    {
        if (id.StartsWith("a", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("b", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("c", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("in-", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("inf-", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("rd-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return id.Contains("combat", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("experimental-snapshot", StringComparison.OrdinalIgnoreCase);
    }
}

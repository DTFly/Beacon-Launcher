namespace Beacon.Core.Files;

public enum MirrorMode
{
    Auto,
    Official,
    Bmclapi,
}

public static class MirrorResolver
{
    private const string BmclapiHost = "bmclapi2.bangbang93.com";

    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "libraries.minecraft.net",
        "resources.download.minecraft.net",
        "piston-meta.mojang.com",
        "piston-data.mojang.com",
        "launchermeta.mojang.com",
        "launcher.mojang.com",
        "maven.fabricmc.net",
        "maven.neoforged.net",
        "maven.minecraftforge.net",
        "maven.quiltmc.org",
        "files.minecraftforge.net",
        BmclapiHost,
    };

    public static MirrorMode Parse(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "official" => MirrorMode.Official,
            "bmclapi" or "bmcl" => MirrorMode.Bmclapi,
            _ => MirrorMode.Auto,
        };

    public static string Describe(MirrorMode mode) =>
        mode switch
        {
            MirrorMode.Official => "官方",
            MirrorMode.Bmclapi => "BMCLAPI",
            _ => "自动（优先 BMCLAPI，失败回退官方）",
        };

    public static IReadOnlyList<Uri> GetCandidates(string url, MirrorMode mode)
    {
        var original = Validate(url);
        var mirror = ToMirror(original);

        return mode switch
        {
            MirrorMode.Official => [original],
            MirrorMode.Bmclapi => mirror is null ? [original] : [mirror],
            _ => mirror is null || SameUri(mirror, original) ? [original] : [mirror, original],
        };
    }

    public static Uri Validate(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw new DownloadFailedException($"下载地址无效：{url}");

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            throw new DownloadFailedException($"只允许 HTTPS 下载地址：{url}");

        if (!AllowedHosts.Contains(uri.Host))
            throw new DownloadFailedException($"下载主机不在白名单中：{uri.Host}");

        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new DownloadFailedException($"下载地址不能包含用户信息：{url}");

        return uri;
    }

    private static Uri? ToMirror(Uri original)
    {
        string? path = original.Host.ToLowerInvariant() switch
        {
            "libraries.minecraft.net" => "/maven" + original.AbsolutePath,
            "maven.fabricmc.net" => "/maven" + original.AbsolutePath,
            "maven.minecraftforge.net" => "/maven" + original.AbsolutePath,
            "maven.neoforged.net" => "/maven" + StripRepositoryPrefix(original.AbsolutePath),
            "resources.download.minecraft.net" => "/assets" + original.AbsolutePath,
            "piston-meta.mojang.com" => original.AbsolutePath,
            "launchermeta.mojang.com" => original.AbsolutePath,
            "launcher.mojang.com" => original.AbsolutePath,
            _ => null,
        };

        if (path is null)
            return null;

        var builder = new UriBuilder(original)
        {
            Host = BmclapiHost,
            Path = path,
        };
        return builder.Uri;
    }

    private static string StripRepositoryPrefix(string path)
    {
        foreach (var prefix in new[] { "/releases", "/snapshots" })
        {
            if (path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
                return path[prefix.Length..];
        }

        return path;
    }

    private static bool SameUri(Uri left, Uri right) =>
        string.Equals(left.AbsoluteUri, right.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
}

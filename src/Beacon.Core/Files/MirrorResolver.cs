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
        "meta.fabricmc.net",
        "maven.fabricmc.net",
        "maven.neoforged.net",
        "maven.minecraftforge.net",
        "maven.quiltmc.org",
        "files.minecraftforge.net",
        "edge.forgecdn.net",
        "mediafilez.forgecdn.net",
        "media.forgecdn.net",
        "cdn.modrinth.com",
        "mod.mcimirror.top",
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

    public static Uri ValidateRedirect(Uri original, Uri redirected)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(redirected);

        if (!string.Equals(redirected.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            throw new DownloadFailedException($"只允许 HTTPS 重定向地址：{redirected}");

        if (!string.IsNullOrEmpty(redirected.UserInfo))
            throw new DownloadFailedException($"重定向地址不能包含用户信息：{redirected}");

        if (AllowedHosts.Contains(redirected.Host))
            return redirected;

        // BMCLAPI 会把 maven 请求转交给它自己的镜像节点。只对明确来自
        // BMCLAPI 的请求放行这类镜像重定向，其他来源仍然必须命中白名单。
        if (string.Equals(original.Host, BmclapiHost, StringComparison.OrdinalIgnoreCase) &&
            IsBmclapiRedirectTarget(redirected))
        {
            return redirected;
        }

        // CurseForge 的文件 CDN 会在 edge/mediafilez 等子域之间跳转。
        if (original.Host.EndsWith(".forgecdn.net", StringComparison.OrdinalIgnoreCase) &&
            redirected.Host.EndsWith(".forgecdn.net", StringComparison.OrdinalIgnoreCase))
        {
            return redirected;
        }

        // MCIM 文件地址会回源到 CurseForge / Modrinth 的 CDN。
        if (string.Equals(original.Host, "mod.mcimirror.top", StringComparison.OrdinalIgnoreCase) &&
            (redirected.Host.EndsWith(".forgecdn.net", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(redirected.Host, "cdn.modrinth.com", StringComparison.OrdinalIgnoreCase)))
        {
            return redirected;
        }

        throw new DownloadFailedException($"重定向主机不在白名单中：{redirected.Host}");
    }

    private static bool IsBmclapiRedirectTarget(Uri redirected)
    {
        var host = redirected.Host;
        if (string.Equals(host, BmclapiHost, StringComparison.OrdinalIgnoreCase) ||
            host.Contains("bmclapi", StringComparison.OrdinalIgnoreCase) ||
            host.Contains("bmcl-api", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".bangbang93.com", StringComparison.OrdinalIgnoreCase) ||
            (host.StartsWith("bmcl-", StringComparison.OrdinalIgnoreCase) &&
             host.EndsWith(".moiu.cn", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return redirected.AbsolutePath.StartsWith("/bmclapi/", StringComparison.OrdinalIgnoreCase);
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
            "piston-data.mojang.com" => original.AbsolutePath,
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

using Beacon.Core.Utilities;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Beacon.Core.Files;
using Beacon.Core.Versions;

namespace Beacon.Core.Install;

internal sealed class LoaderCatalog
{
    private const string FabricLoaderListUrl = "https://meta.fabricmc.net/v2/versions/loader";
    private const string ForgePromotionsUrl =
        "https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json";
    private const string ForgeMetadataUrl =
        "https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.xml";
    private const string NeoForgeMetadataUrl =
        "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml";
    private const string NeoForgeLegacyMetadataUrl =
        "https://maven.neoforged.net/releases/net/neoforged/forge/maven-metadata.xml";

    private static readonly TimeSpan MetadataMaxAge = TimeSpan.FromHours(1);

    private readonly MetadataClient _metadata;

    public LoaderCatalog(MetadataClient metadata)
    {
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
    }

    public async Task<IReadOnlyList<LoaderVersionInfo>> GetVersionsAsync(
        LoaderKind loader,
        string minecraftVersion,
        MirrorMode mirror,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(minecraftVersion);

        return loader switch
        {
            LoaderKind.Fabric => await GetFabricVersionsAsync(
                    minecraftVersion,
                    mirror,
                    cancellationToken)
                .ConfigureAwait(false),
            LoaderKind.Forge => await GetForgeVersionsAsync(minecraftVersion, mirror, cancellationToken)
                .ConfigureAwait(false),
            LoaderKind.NeoForge => await GetNeoForgeVersionsAsync(
                    minecraftVersion,
                    mirror,
                    cancellationToken)
                .ConfigureAwait(false),
            LoaderKind.Vanilla => [],
            _ => throw new InstallException($"暂不支持安装 {loader}。"),
        };
    }

    public async Task<string?> GetRecommendedVersionAsync(
        LoaderKind loader,
        string minecraftVersion,
        MirrorMode mirror,
        CancellationToken cancellationToken = default)
    {
        var versions = await GetVersionsAsync(loader, minecraftVersion, mirror, cancellationToken)
            .ConfigureAwait(false);

        if (loader == LoaderKind.Forge)
        {
            var promotions = await GetForgePromotionsAsync(mirror, cancellationToken)
                .ConfigureAwait(false);
            if (promotions.TryGetValue(minecraftVersion + "-recommended", out var recommended) &&
                versions.Any(item => string.Equals(item.Version, recommended, StringComparison.OrdinalIgnoreCase)))
            {
                return recommended;
            }

            if (promotions.TryGetValue(minecraftVersion + "-latest", out var latest) &&
                versions.Any(item => string.Equals(item.Version, latest, StringComparison.OrdinalIgnoreCase)))
            {
                return latest;
            }
        }

        return versions.FirstOrDefault(item => item.Stable)?.Version
               ?? versions.FirstOrDefault()?.Version;
    }

    public static string GetFabricProfileUrl(string minecraftVersion, string loaderVersion) =>
        "https://meta.fabricmc.net/v2/versions/loader/" +
        Uri.EscapeDataString(minecraftVersion) + "/" +
        Uri.EscapeDataString(loaderVersion) + "/profile/json";

    public static string GetForgeInstallerUrl(string minecraftVersion, string loaderVersion)
    {
        var version = $"{minecraftVersion}-{loaderVersion}";
        return $"https://maven.minecraftforge.net/net/minecraftforge/forge/{version}/" +
               $"forge-{version}-installer.jar";
    }

    public static bool IsNeoForgeLegacy(string minecraftVersion) =>
        string.Equals(minecraftVersion, "1.20.1", StringComparison.OrdinalIgnoreCase);

    public static string GetNeoForgeInstallerUrl(string minecraftVersion, string loaderVersion)
    {
        if (IsNeoForgeLegacy(minecraftVersion))
        {
            var version = $"{minecraftVersion}-{loaderVersion}";
            return $"https://maven.neoforged.net/releases/net/neoforged/forge/{version}/" +
                   $"forge-{version}-installer.jar";
        }

        return "https://maven.neoforged.net/releases/net/neoforged/neoforge/" +
               $"{loaderVersion}/neoforge-{loaderVersion}-installer.jar";
    }

    public static string GetInstallerCacheName(
        LoaderKind loader,
        string minecraftVersion,
        string loaderVersion) =>
        loader switch
        {
            LoaderKind.Forge =>
                $"forge/forge-{minecraftVersion}-{loaderVersion}-installer.jar",
            LoaderKind.NeoForge when IsNeoForgeLegacy(minecraftVersion) =>
                $"neoforge/forge-{minecraftVersion}-{loaderVersion}-installer.jar",
            LoaderKind.NeoForge =>
                $"neoforge/neoforge-{loaderVersion}-installer.jar",
            _ => throw new InstallException($"加载器 {loader} 没有安装器。"),
        };

    public static string GetInstallerUrl(
        LoaderKind loader,
        string minecraftVersion,
        string loaderVersion) =>
        loader switch
        {
            LoaderKind.Forge => GetForgeInstallerUrl(minecraftVersion, loaderVersion),
            LoaderKind.NeoForge => GetNeoForgeInstallerUrl(minecraftVersion, loaderVersion),
            _ => throw new InstallException($"加载器 {loader} 没有安装器。"),
        };

    public static string GetInstallerDisplayName(
        LoaderKind loader,
        string minecraftVersion,
        string loaderVersion) =>
        loader switch
        {
            LoaderKind.Forge => $"Forge {loaderVersion}（{minecraftVersion}）",
            LoaderKind.NeoForge => $"NeoForge {loaderVersion}（{minecraftVersion}）",
            _ => $"{loader} {loaderVersion}",
        };

    private async Task<IReadOnlyList<LoaderVersionInfo>> GetFabricVersionsAsync(
        string minecraftVersion,
        MirrorMode mirror,
        CancellationToken cancellationToken)
    {
        var url = FabricLoaderListUrl + "/" + Uri.EscapeDataString(minecraftVersion);
        var cacheName = "fabric/loader-versions-" + PathUtility.SafeCacheName(minecraftVersion) + ".json";
        using var document = await _metadata
            .GetJsonAsync(
                url,
                cacheName,
                MetadataMaxAge,
                mirror,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var root = document.RootElement;
        if (root.ValueKind != System.Text.Json.JsonValueKind.Array)
            throw new InstallException("Fabric 加载器版本清单格式无效。");

        var result = new List<LoaderVersionInfo>();
        foreach (var entry in root.EnumerateArray())
        {
            if (entry.ValueKind != System.Text.Json.JsonValueKind.Object ||
                !entry.TryGetProperty("loader", out var loader) ||
                loader.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                continue;
            }

            var version = loader.GetString("version");
            if (string.IsNullOrWhiteSpace(version))
                continue;

            var stable = loader.TryGetProperty("stable", out var stableElement) &&
                         stableElement.ValueKind == System.Text.Json.JsonValueKind.True;
            result.Add(new LoaderVersionInfo(
                LoaderKind.Fabric,
                version,
                stable,
                Label: stable ? "稳定版" : "正式版"));
        }

        return result
            .OrderByDescending(item => item.Version, VersionComparer.Instance)
            .ToList();
    }

    private async Task<IReadOnlyList<LoaderVersionInfo>> GetForgeVersionsAsync(
        string minecraftVersion,
        MirrorMode mirror,
        CancellationToken cancellationToken)
    {
        var promotions = await GetForgePromotionsAsync(mirror, cancellationToken)
            .ConfigureAwait(false);

        var xml = await _metadata
            .GetTextAsync(
                ForgeMetadataUrl,
                "forge/maven-metadata.xml",
                MetadataMaxAge,
                mirror,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var prefix = minecraftVersion + "-";
        var versions = ParseMavenVersions(xml)
            .Where(version => version.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(version => version[prefix.Length..])
            .Where(version => version.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var recommended = promotions.GetValueOrDefault(minecraftVersion + "-recommended");
        var latest = promotions.GetValueOrDefault(minecraftVersion + "-latest");

        // Maven 元数据可能落后于 promotions；两个来源合并，避免漏掉刚发布的版本。
        foreach (var extra in new[] { recommended, latest })
        {
            if (!string.IsNullOrWhiteSpace(extra) &&
                !versions.Contains(extra, StringComparer.OrdinalIgnoreCase))
            {
                versions.Add(extra);
            }
        }

        return versions
            .OrderByDescending(version => version, VersionComparer.Instance)
            .Select(version => new LoaderVersionInfo(
                LoaderKind.Forge,
                version,
                Stable: string.Equals(version, recommended, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(version, latest, StringComparison.OrdinalIgnoreCase),
                Label: string.Equals(version, recommended, StringComparison.OrdinalIgnoreCase)
                    ? "推荐"
                    : string.Equals(version, latest, StringComparison.OrdinalIgnoreCase)
                        ? "最新"
                        : IsTestVersion(version)
                            ? "测试版"
                            : "正式版"))
            .ToList();
    }

    private async Task<IReadOnlyList<LoaderVersionInfo>> GetNeoForgeVersionsAsync(
        string minecraftVersion,
        MirrorMode mirror,
        CancellationToken cancellationToken)
    {
        var legacy = IsNeoForgeLegacy(minecraftVersion);
        var url = legacy ? NeoForgeLegacyMetadataUrl : NeoForgeMetadataUrl;
        var cacheName = legacy ? "neoforge/forge-maven-metadata.xml" : "neoforge/maven-metadata.xml";

        var xml = await _metadata
            .GetTextAsync(
                url,
                cacheName,
                MetadataMaxAge,
                mirror,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var versions = new List<string>();
        foreach (var fullVersion in ParseMavenVersions(xml))
        {
            string? loaderVersion;
            if (legacy)
            {
                var prefix = minecraftVersion + "-";
                if (!fullVersion.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                loaderVersion = fullVersion[prefix.Length..];
            }
            else
            {
                if (!string.Equals(
                        GetNeoForgeMinecraftVersion(fullVersion),
                        minecraftVersion,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                loaderVersion = fullVersion;
            }

            if (string.IsNullOrWhiteSpace(loaderVersion))
                continue;

            if (!versions.Contains(loaderVersion, StringComparer.OrdinalIgnoreCase))
                versions.Add(loaderVersion);
        }

        versions.Sort(VersionComparer.Instance);
        versions.Reverse();

        return versions
            .Select((version, index) =>
            {
                var test = IsTestVersion(version);
                return new LoaderVersionInfo(
                    LoaderKind.NeoForge,
                    version,
                    Stable: !test,
                    Label: index == 0
                        ? test ? "测试版" : "最新"
                        : null);
            })
            .ToList();
    }

    private static bool IsTestVersion(string version) =>
        version.Contains("+snapshot", StringComparison.OrdinalIgnoreCase) ||
        version.Contains("-alpha", StringComparison.OrdinalIgnoreCase) ||
        version.Contains("-beta", StringComparison.OrdinalIgnoreCase);

    public static string? GetNeoForgeMinecraftVersion(string neoForgeVersion)
    {
        var value = neoForgeVersion;
        var suffix = value.IndexOfAny(['+', '-']);
        if (suffix >= 0)
            value = value[..suffix];

        var parts = value.Split('.');
        if (parts.Length < 2 ||
            !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minor))
        {
            return null;
        }

        if (major is < 20 or > 99)
            return null;

        // Minecraft 26 起版本号不再带前缀 1（例如 26.1）。
        if (major >= 26)
            return $"{major}.{minor}";

        return minor == 0
            ? $"1.{major}"
            : $"1.{major}.{minor}";
    }

    private async Task<IReadOnlyDictionary<string, string>> GetForgePromotionsAsync(
        MirrorMode mirror,
        CancellationToken cancellationToken)
    {
        using var document = await _metadata
            .GetJsonAsync(
                ForgePromotionsUrl,
                "forge/promotions_slim.json",
                MetadataMaxAge,
                mirror,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (document.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("promos", out var promos) ||
            promos.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            return result;
        }

        foreach (var property in promos.EnumerateObject())
        {
            if (property.Value.ValueKind == System.Text.Json.JsonValueKind.String &&
                property.Value.GetString() is { Length: > 0 } version)
            {
                result[property.Name] = version;
            }
        }

        return result;
    }

    private static IEnumerable<string> ParseMavenVersions(string xml)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new InstallException("Maven 元数据 XML 解析失败。", ex);
        }

        var versions = document.Root?
            .Element("versioning")?
            .Element("versions")?
            .Elements("version");

        if (versions is null)
            yield break;

        foreach (var element in versions)
        {
            if (!string.IsNullOrWhiteSpace(element.Value))
                yield return element.Value.Trim();
        }
    }


    private sealed class VersionComparer : IComparer<string>
    {
        public static VersionComparer Instance { get; } = new();

        public int Compare(string? left, string? right)
        {
            if (ReferenceEquals(left, right))
                return 0;
            if (left is null)
                return -1;
            if (right is null)
                return 1;

            var leftParts = left.Split('.', '-', '+');
            var rightParts = right.Split('.', '-', '+');
            var count = Math.Min(leftParts.Length, rightParts.Length);
            for (var index = 0; index < count; index++)
            {
                var leftPart = leftParts[index];
                var rightPart = rightParts[index];
                var comparison = int.TryParse(leftPart, out var leftNumber) &&
                                 int.TryParse(rightPart, out var rightNumber)
                    ? leftNumber.CompareTo(rightNumber)
                    : string.Compare(leftPart, rightPart, StringComparison.OrdinalIgnoreCase);
                if (comparison != 0)
                    return comparison;
            }

            return leftParts.Length.CompareTo(rightParts.Length);
        }
    }
}

using Beacon.Core.Utilities;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Beacon.Core.Files;

namespace Beacon.Core.Install;

internal sealed record DownloadInfo(string Url, string? Sha1, long? Size);

internal sealed class MojangVersionService
{
    private const string ManifestUrl =
        "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";

    private static readonly TimeSpan ManifestMaxAge = TimeSpan.FromHours(1);

    private readonly MetadataClient _metadata;

    public MojangVersionService(MetadataClient metadata)
    {
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
    }

    public async Task<IReadOnlyList<MinecraftVersionInfo>> GetVersionsAsync(
        bool includeSnapshots,
        MirrorMode mirror,
        CancellationToken cancellationToken = default)
    {
        using var document = await _metadata
            .GetJsonAsync(
                ManifestUrl,
                "mojang/version_manifest_v2.json",
                ManifestMaxAge,
                mirror,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return ParseVersions(document.RootElement, includeSnapshots);
    }

    internal static IReadOnlyList<MinecraftVersionInfo> ParseVersions(
        JsonElement root,
        bool includeSnapshots)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("versions", out var versions) ||
            versions.ValueKind != JsonValueKind.Array)
        {
            throw new InstallException("Mojang 版本清单格式无效。");
        }

        var result = new List<MinecraftVersionInfo>();
        foreach (var entry in versions.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                continue;

            var id = entry.GetString("id");
            var type = entry.GetString("type");
            var url = entry.GetString("url");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(type) ||
                string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            if (!includeSnapshots &&
                !string.Equals(type, "release", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            DateTimeOffset releaseTime = default;
            if (entry.TryGetProperty("releaseTime", out var releaseElement) &&
                releaseElement.ValueKind == JsonValueKind.String)
            {
                DateTimeOffset.TryParse(
                    releaseElement.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out releaseTime);
            }

            result.Add(new MinecraftVersionInfo(
                id,
                type,
                url,
                entry.GetString("sha1"),
                // version_manifest_v2 的条目只有 sha1，没有 size；
                // 缺失时必须保持 null，不能当成 0 去校验 Content-Length。
                entry.GetNullableLong("size"),
                releaseTime));
        }

        return result;
    }

    public async Task<JsonObject> GetVersionJsonAsync(
        string id,
        MirrorMode mirror,
        CancellationToken cancellationToken = default)
    {
        var versions = await GetVersionsAsync(
                includeSnapshots: true,
                mirror,
                cancellationToken)
            .ConfigureAwait(false);

        var version = versions.FirstOrDefault(item =>
            string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InstallException($"Mojang 版本清单中没有 {id}。");

        return await GetVersionJsonAsync(version, mirror, cancellationToken).ConfigureAwait(false);
    }

    public async Task<JsonObject> GetVersionJsonAsync(
        MinecraftVersionInfo version,
        MirrorMode mirror,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        var cacheName = "mojang/versions/" + PathUtility.SanitizeFileName(version.Id, "version") + ".json";
        return await _metadata
            .GetJsonObjectAsync(
                version.Url,
                cacheName,
                TimeSpan.FromDays(7),
                mirror,
                version.Sha1,
                version.Size,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public static DownloadInfo? GetClientDownload(JsonObject vanillaJson)
    {
        var downloads = vanillaJson["downloads"] as JsonObject;
        var client = downloads?["client"] as JsonObject;
        return ToDownloadInfo(client);
    }

    public static DownloadInfo? GetClientMappings(JsonObject vanillaJson)
    {
        var downloads = vanillaJson["downloads"] as JsonObject;
        var mappings = downloads?["client_mappings"] as JsonObject;
        return ToDownloadInfo(mappings);
    }

    public static int? GetJavaMajorVersion(JsonObject vanillaJson)
    {
        var javaVersion = vanillaJson["javaVersion"] as JsonObject;
        if (javaVersion?["majorVersion"] is not JsonValue value ||
            !value.TryGetValue<int>(out var major))
        {
            return null;
        }

        return major;
    }

    private static DownloadInfo? ToDownloadInfo(JsonObject? value)
    {
        if (value is null)
            return null;

        var url = value.GetString("url");
        if (string.IsNullOrWhiteSpace(url))
            return null;

        return new DownloadInfo(
            url,
            value.GetString("sha1"),
            value.GetLong("size"));
    }
}

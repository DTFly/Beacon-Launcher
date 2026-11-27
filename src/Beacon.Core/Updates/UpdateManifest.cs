using System.Text.Json;
using System.Text.Json.Serialization;

namespace Beacon.Core.Updates;

public sealed class UpdateException : Exception
{
    public UpdateException(string message)
        : base(message)
    {
    }

    public UpdateException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>通过签名校验后的更新清单。</summary>
public sealed record UpdateRelease(
    LauncherVersion Version,
    DateTimeOffset? PublishedAt,
    string? Notes,
    IReadOnlyList<UpdateAsset> Assets);

public sealed record UpdateAsset(
    string Rid,
    IReadOnlyList<Uri> Urls,
    string Sha256,
    long Size);

/// <summary>只负责解析和校验，不信任清单里的任何字段。</summary>
public static class UpdateManifestParser
{
    public const long MaxPackageBytes = 512L * 1024 * 1024;
    private const int MaxAssets = 16;
    private const int MaxUrlsPerAsset = 8;

    public static UpdateRelease Parse(ReadOnlySpan<byte> utf8Json)
    {
        UpdateManifestDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize(
                utf8Json,
                UpdateJsonContext.Default.UpdateManifestDto);
        }
        catch (JsonException ex)
        {
            throw new UpdateException("更新清单格式无效。", ex);
        }

        if (dto is null)
            throw new UpdateException("更新清单为空。");

        if (!LauncherVersion.TryParse(dto.Version, out var version))
            throw new UpdateException($"更新清单中的版本号无效：{dto.Version}");

        if (dto.Assets is null || dto.Assets.Count == 0)
            throw new UpdateException("更新清单没有可用的文件。");

        if (dto.Assets.Count > MaxAssets)
            throw new UpdateException("更新清单中的文件数量过多。");

        var assets = new List<UpdateAsset>(dto.Assets.Count);
        foreach (var item in dto.Assets)
        {
            if (string.IsNullOrWhiteSpace(item.Rid))
                throw new UpdateException("更新清单缺少运行平台标识。");

            if (string.IsNullOrWhiteSpace(item.Sha256) || !IsSha256(item.Sha256))
                throw new UpdateException($"更新清单中的 SHA-256 无效：{item.Rid}");

            if (item.Size <= 0 || item.Size > MaxPackageBytes)
                throw new UpdateException($"更新包大小无效：{item.Rid}");

            if (item.Urls is null || item.Urls.Count == 0)
                throw new UpdateException($"更新清单缺少下载地址：{item.Rid}");

            if (item.Urls.Count > MaxUrlsPerAsset)
                throw new UpdateException($"更新清单中的下载地址过多：{item.Rid}");

            var urls = new List<Uri>(item.Urls.Count);
            foreach (var value in item.Urls)
            {
                if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
                    throw new UpdateException($"更新下载地址无效：{value}");

                // 正式更新必须走 HTTPS；仅允许本机回环地址用于开发测试。
                if (uri.Scheme != Uri.UriSchemeHttps &&
                    !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
                {
                    throw new UpdateException($"更新下载地址必须使用 HTTPS：{value}");
                }

                urls.Add(uri);
            }

            assets.Add(new UpdateAsset(
                item.Rid.Trim(),
                urls,
                item.Sha256.Trim().ToUpperInvariant(),
                item.Size));
        }

        return new UpdateRelease(version, dto.PublishedAt, dto.Notes, assets);
    }

    public static UpdateAsset? SelectAsset(UpdateRelease release, string rid) =>
        release.Assets.FirstOrDefault(asset =>
            asset.Rid.Equals(rid, StringComparison.OrdinalIgnoreCase));

    public static bool IsSha256(string value)
    {
        if (value.Trim().Length != 64)
            return false;

        foreach (var c in value)
        {
            if (!Uri.IsHexDigit(c))
                return false;
        }

        return true;
    }
}

internal sealed record UpdateManifestDto(
    string? Version,
    DateTimeOffset? PublishedAt,
    string? Notes,
    List<UpdateAssetDto>? Assets);

internal sealed record UpdateAssetDto(
    string? Rid,
    List<string?>? Urls,
    string? Sha256,
    long Size);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(UpdateManifestDto))]
[JsonSerializable(typeof(UpdateState))]
internal partial class UpdateJsonContext : JsonSerializerContext
{
}

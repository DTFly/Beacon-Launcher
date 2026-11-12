using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using Beacon.Core.Versions;

namespace Beacon.Core.Install;

public sealed record LoaderVersion(string Version, bool Stable);

public sealed class LoaderMetaClient
{
    private const string FabricBase = "https://meta.fabricmc.net/v2/versions/loader";
    private const string QuiltBase = "https://meta.quiltmc.org/v3/versions/loader";

    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, IReadOnlyList<LoaderVersion>> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public LoaderMetaClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<IReadOnlyList<LoaderVersion>> GetLoaderVersionsAsync(
        LoaderKind loader,
        string gameVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameVersion);

        var key = $"{loader}/{gameVersion}";
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        var url = $"{BaseUrl(loader)}/{Uri.EscapeDataString(gameVersion)}";
        using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InstallException(
                $"获取 {LoaderDisplayName(loader)} 版本列表失败：HTTP {(int)response.StatusCode}");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new InstallException($"{LoaderDisplayName(loader)} 版本列表格式无效。");

        var result = new List<LoaderVersion>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (!item.TryGetProperty("loader", out var loaderInfo) ||
                !loaderInfo.TryGetProperty("version", out var versionElement) ||
                versionElement.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var version = versionElement.GetString();
            if (string.IsNullOrWhiteSpace(version))
                continue;

            var stable = loader == LoaderKind.Fabric &&
                         loaderInfo.TryGetProperty("stable", out var stableElement) &&
                         stableElement.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? stableElement.GetBoolean()
                : LooksStable(version);

            result.Add(new LoaderVersion(version, stable));
        }

        _cache[key] = result;
        return result;
    }

    public async Task<string> GetProfileJsonAsync(
        LoaderKind loader,
        string gameVersion,
        string loaderVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(loaderVersion);

        var url =
            $"{BaseUrl(loader)}/{Uri.EscapeDataString(gameVersion)}/" +
            $"{Uri.EscapeDataString(loaderVersion)}/profile/json";

        using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InstallException(
                $"获取 {LoaderDisplayName(loader)} {loaderVersion} 配置失败：HTTP {(int)response.StatusCode}");

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("id", out var id) ||
            id.ValueKind != JsonValueKind.String ||
            !document.RootElement.TryGetProperty("inheritsFrom", out var inheritsFrom) ||
            inheritsFrom.ValueKind != JsonValueKind.String)
        {
            throw new InstallException($"{LoaderDisplayName(loader)} 配置 JSON 缺少 id/inheritsFrom。");
        }

        return json;
    }

    public static string LoaderDisplayName(LoaderKind loader) => loader switch
    {
        LoaderKind.Fabric => "Fabric",
        LoaderKind.Quilt => "Quilt",
        _ => loader.ToString(),
    };

    private static string BaseUrl(LoaderKind loader) => loader switch
    {
        LoaderKind.Fabric => FabricBase,
        LoaderKind.Quilt => QuiltBase,
        _ => throw new InstallException($"不支持的加载器：{loader}"),
    };

    private static bool LooksStable(string version) =>
        !version.Contains("beta", StringComparison.OrdinalIgnoreCase) &&
        !version.Contains("pre", StringComparison.OrdinalIgnoreCase) &&
        !version.Contains("rc", StringComparison.OrdinalIgnoreCase);
}

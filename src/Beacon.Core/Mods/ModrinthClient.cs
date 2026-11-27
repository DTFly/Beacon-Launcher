using Beacon.Core.Utilities;
using System.Text.Json;
using Beacon.Core.Versions;

namespace Beacon.Core.Mods;

/// <summary>
/// Modrinth v2 客户端。默认走 MCIM 镜像，失败时由 ModCatalog 回退到官方接口。
/// </summary>
public sealed class ModrinthClient
{
    private const string OfficialApiBase = "https://api.modrinth.com/v2";
    private const int MaxPageSize = 100;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan VersionCacheAge = TimeSpan.FromMinutes(5);

    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly object _cacheLock = new();
    private readonly Dictionary<string, (DateTimeOffset Fetched, IReadOnlyList<ModFile> Files)> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public ModrinthClient(HttpClient http, string baseUrl = OfficialApiBase)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _baseUrl = baseUrl.TrimEnd('/');
    }

    /// <summary>
    /// 按关键词搜索一页工程。排序交给上层统一处理，这里固定按相关度请求。
    /// </summary>
    public async Task<ModSearchPage> SearchAsync(
        ContentKind kind,
        string? query,
        int offset,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (kind.ModrinthProjectType() is not { } projectType)
            return new ModSearchPage([], 0);

        var facets = JsonSerializer.Serialize(new List<List<string>>
        {
            new() { "project_type:" + projectType },
        });

        var parameters = new UrlQuery()
            .Add("index", "relevance")
            .Add("offset", Math.Max(0, offset))
            .Add("limit", Math.Clamp(limit, 1, MaxPageSize))
            .Add("facets", facets);

        if (!string.IsNullOrWhiteSpace(query))
            parameters.Add("query", query.Trim());

        using var document = await GetAsync(
                parameters.Apply("/search"),
                cancellationToken)
            .ConfigureAwait(false);

        var root = document.RootElement;
        if (!root.TryGetProperty("hits", out var hits) ||
            hits.ValueKind != JsonValueKind.Array)
        {
            throw new CurseForgeException("Modrinth 返回的搜索列表格式无效。");
        }

        var projects = new List<ModProject>();
        foreach (var hit in hits.EnumerateArray())
        {
            if (hit.ValueKind != JsonValueKind.Object)
                continue;

            projects.Add(new ModProject(
                ModSource.Modrinth,
                hit.GetString("project_id") ?? hit.GetString("slug") ?? string.Empty,
                hit.GetString("slug") ?? string.Empty,
                hit.GetString("title") ?? "未知 Mod",
                hit.GetString("description") ?? string.Empty,
                hit.GetString("author"),
                hit.GetLong("downloads"),
                hit.GetDate("date_modified"),
                hit.GetStringArray("categories"),
                hit.GetString("icon_url")));
        }

        return new ModSearchPage(projects, root.GetInt("total_hits"));
    }

    public async Task<ModFilePage> GetFilesAsync(
        string projectId,
        string? gameVersion,
        LoaderKind? loader,
        int offset,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);

        var cacheKey = $"{projectId}|{gameVersion}|{GetLoaderName(loader)}";
        IReadOnlyList<ModFile> allFiles;

        lock (_cacheLock)
        {
            if (_cache.TryGetValue(cacheKey, out var cached) &&
                DateTimeOffset.UtcNow - cached.Fetched < VersionCacheAge)
            {
                allFiles = cached.Files;
                return Slice(allFiles, offset, pageSize);
            }
        }

        var parameters = new UrlQuery();
        if (!string.IsNullOrWhiteSpace(gameVersion))
            parameters.Add("game_versions", JsonSerializer.Serialize(new[] { gameVersion }));

        if (GetLoaderName(loader) is { } loaderName)
            parameters.Add("loaders", JsonSerializer.Serialize(new[] { loaderName }));

        var path = parameters.Apply($"/project/{Uri.EscapeDataString(projectId)}/version");

        using var document = await GetAsync(path, cancellationToken).ConfigureAwait(false);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new CurseForgeException("Modrinth 返回的版本列表格式无效。");

        var files = new List<ModFile>();
        foreach (var version in document.RootElement.EnumerateArray())
        {
            if (version.ValueKind != JsonValueKind.Object)
                continue;

            if (!version.TryGetProperty("files", out var versionFiles) ||
                versionFiles.ValueKind != JsonValueKind.Array ||
                versionFiles.GetArrayLength() == 0)
            {
                continue;
            }

            var primary = versionFiles.EnumerateArray()
                .FirstOrDefault(file =>
                    file.ValueKind == JsonValueKind.Object &&
                    file.TryGetProperty("primary", out var isPrimary) &&
                    isPrimary.ValueKind == JsonValueKind.True);

            if (primary.ValueKind != JsonValueKind.Object)
                primary = versionFiles.EnumerateArray()
                    .FirstOrDefault(file => file.ValueKind == JsonValueKind.Object);

            if (primary.ValueKind != JsonValueKind.Object)
                continue;

            var versionName = version.GetString("name")
                ?? version.GetString("version_number")
                ?? "未命名版本";
            var fileName = primary.GetString("filename") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(fileName))
                continue;

            files.Add(new ModFile(
                ModSource.Modrinth,
                projectId,
                version.GetString("id") ?? string.Empty,
                versionName,
                fileName,
                ReleaseType(version.GetString("version_type")),
                version.GetDate("date_published"),
                primary.GetLong("size"),
                GetSha1(primary),
                version.GetStringArray("game_versions"),
                version.GetStringArray("loaders"),
                primary.GetString("url")));
        }

        files.Sort((left, right) =>
            (right.Date ?? DateTimeOffset.MinValue).CompareTo(left.Date ?? DateTimeOffset.MinValue));

        lock (_cacheLock)
        {
            _cache[cacheKey] = (DateTimeOffset.UtcNow, files);
        }

        return Slice(files, offset, pageSize);
    }

    private Task<JsonDocument> GetAsync(
        string path,
        CancellationToken cancellationToken) =>
        JsonApiClient.GetAsync(
            _http,
            _baseUrl + path,
            RequestTimeout,
            "Modrinth",
            static (message, inner) => inner is null
                ? new CurseForgeException(message)
                : new CurseForgeException(message, inner),
            configureRequest: null,
            cancellationToken);

    private static ModFilePage Slice(IReadOnlyList<ModFile> files, int offset, int pageSize)
    {
        var start = Math.Clamp(offset, 0, files.Count);
        var count = Math.Clamp(pageSize, 1, MaxPageSize);
        return new ModFilePage(
            files.Skip(start).Take(count).ToList(),
            files.Count);
    }

    private static string? GetLoaderName(LoaderKind? loader) => loader switch
    {
        LoaderKind.Fabric => "fabric",
        LoaderKind.Quilt => "quilt",
        LoaderKind.Forge => "forge",
        LoaderKind.NeoForge => "neoforge",
        _ => null,
    };

    private static int ReleaseType(string? value) => value switch
    {
        "release" => 1,
        "beta" => 2,
        "alpha" => 3,
        _ => 1,
    };

    private static string? GetSha1(JsonElement file)
    {
        if (!file.TryGetProperty("hashes", out var hashes) ||
            hashes.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return hashes.GetString("sha1");
    }
}

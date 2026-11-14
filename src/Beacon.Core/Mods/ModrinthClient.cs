using Beacon.Core.Utilities;
using System.Globalization;
using System.Text.Json;
using Beacon.Core.Build;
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

    public async Task<ModSearchResult> SearchAsync(
        string? gameVersion,
        LoaderKind? loader,
        string? category,
        string? query,
        int offset,
        int limit,
        ModSort sort,
        string projectType = "mod",
        CancellationToken cancellationToken = default)
    {
        var facets = new List<List<string>>
        {
            new() { "project_type:" + projectType },
        };

        if (!string.IsNullOrWhiteSpace(gameVersion))
            facets.Add(new() { "versions:" + gameVersion });

        if (GetLoaderName(loader) is { } loaderName)
            facets.Add(new() { "categories:" + loaderName });

        if (!string.IsNullOrWhiteSpace(category))
            facets.Add(new() { "categories:" + category });

        var index = sort switch
        {
            ModSort.Updated => "updated",
            ModSort.Newest => "newest",
            ModSort.Default or ModSort.Relevance or ModSort.Name => "relevance",
            _ => "downloads",
        };

        var parameters = new List<string>
        {
            "query=" + Uri.EscapeDataString((query ?? string.Empty).Trim()),
            "facets=" + Uri.EscapeDataString(JsonSerializer.Serialize(facets)),
            "index=" + index,
            "offset=" + Math.Max(0, offset),
            "limit=" + Math.Clamp(limit, 1, MaxPageSize),
        };

        using var document = await GetAsync(
                "/search?" + string.Join("&", parameters),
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

        return new ModSearchResult(projects, root.GetInt("total_hits"));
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

        var parameters = new List<string>();
        if (!string.IsNullOrWhiteSpace(gameVersion))
        {
            parameters.Add(
                "game_versions=" +
                Uri.EscapeDataString(JsonSerializer.Serialize(new[] { gameVersion })));
        }

        if (GetLoaderName(loader) is { } loaderName)
        {
            parameters.Add(
                "loaders=" +
                Uri.EscapeDataString(JsonSerializer.Serialize(new[] { loaderName })));
        }

        var path = $"/project/{Uri.EscapeDataString(projectId)}/version";
        if (parameters.Count > 0)
            path += "?" + string.Join("&", parameters);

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

    public async Task<IReadOnlyList<ModCategory>> GetCategoriesAsync(
        string projectType = "mod",
        CancellationToken cancellationToken = default)
    {
        using var document = await GetAsync("/tag/category", cancellationToken).ConfigureAwait(false);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            return [];

        var categories = new List<ModCategory>();
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object ||
                !string.Equals(entry.GetString("project_type"), projectType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var name = entry.GetString("name");
            if (string.IsNullOrWhiteSpace(name))
                continue;

            categories.Add(new ModCategory(name, DisplayCategoryName(name)));
        }

        return categories
            .OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private async Task<JsonDocument> GetAsync(
        string path,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);

        using var request = new HttpRequestMessage(HttpMethod.Get, _baseUrl + path);
        request.Headers.TryAddWithoutValidation("User-Agent", BuildInfo.UserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        try
        {
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new CurseForgeException(
                    $"Modrinth 请求失败（HTTP {(int)response.StatusCode}）。");
            }

            var text = await response.Content
                .ReadAsStringAsync(timeout.Token)
                .ConfigureAwait(false);
            return JsonDocument.Parse(text);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CurseForgeException("Modrinth 请求超时。");
        }
        catch (HttpRequestException ex)
        {
            throw new CurseForgeException("无法连接 Modrinth。", ex);
        }
        catch (JsonException ex)
        {
            throw new CurseForgeException("Modrinth 返回了无效数据。", ex);
        }
    }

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

    private static string DisplayCategoryName(string name) =>
        name.Length == 0
            ? name
            : char.ToUpperInvariant(name[0]) + name[1..];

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

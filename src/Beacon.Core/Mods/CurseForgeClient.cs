using Beacon.Core.Utilities;
using System.Globalization;
using System.Text.Json;
using Beacon.Core.Build;
using Beacon.Core.Versions;

namespace Beacon.Core.Mods;

/// <summary>
/// CurseForge 只通过 x-api-key 请求头认证，密钥不会出现在 URL、日志或异常信息里。
/// </summary>
public sealed class CurseForgeClient
{
    private const string OfficialApiBase = "https://api.curseforge.com/v1";
    private const int MinecraftGameId = 432;
    private const int MaxPageSize = 5000;

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _baseUrl;
    private readonly bool _requiresKey;

    public CurseForgeClient(
        HttpClient http,
        string? apiKey = null,
        string baseUrl = OfficialApiBase,
        bool requiresKey = true)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _apiKey = (apiKey ?? BuildSecrets.CurseForgeApiKey).Trim();
        _baseUrl = baseUrl.TrimEnd('/');
        _requiresKey = requiresKey;
    }

    public bool IsConfigured => !_requiresKey || !string.IsNullOrWhiteSpace(_apiKey);

    /// <summary>
    /// 按关键词搜索一页工程。排序交给上层统一处理，这里固定按人气请求。
    /// </summary>
    public async Task<ModSearchPage> SearchAsync(
        ContentKind kind,
        string? query,
        int offset,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var parameters = new UrlQuery()
            .Add("gameId", MinecraftGameId)
            .Add("classId", kind.CurseForgeClassId())
            .Add("sortField", 2)
            .Add("sortOrder", "desc")
            .Add("index", Math.Max(0, offset))
            .Add("pageSize", Math.Clamp(limit, 1, MaxPageSize));

        if (!string.IsNullOrWhiteSpace(query))
            parameters.Add("searchFilter", query.Trim());

        using var document = await GetAsync(
                parameters.Apply("/mods/search"),
                cancellationToken)
            .ConfigureAwait(false);

        var root = document.RootElement;
        if (!root.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array)
        {
            throw new CurseForgeException("CurseForge 返回的搜索列表格式无效。");
        }

        var projects = new List<ModProject>();
        foreach (var entry in data.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.Object)
                projects.Add(ParseProject(entry));
        }

        return new ModSearchPage(projects, GetTotalCount(root));
    }

    public async Task<CurseForgeFilePage> GetFilesAsync(
        int modId,
        string? gameVersion,
        LoaderKind? loader,
        int index,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = new UrlQuery()
            .Add("index", Math.Max(0, index))
            .Add("pageSize", Math.Clamp(pageSize, 1, MaxPageSize))
            .AddIf(!string.IsNullOrWhiteSpace(gameVersion), "gameVersion", gameVersion);

        if (loader is { } loaderKind && loaderKind != LoaderKind.Vanilla &&
            GetModLoaderType(loaderKind) is { } loaderType)
        {
            query.Add("modLoaderType", loaderType);
        }

        using var document = await GetAsync(
                query.Apply($"/mods/{modId}/files"),
                cancellationToken)
            .ConfigureAwait(false);

        var root = document.RootElement;
        if (!root.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array)
        {
            throw new CurseForgeException("CurseForge 返回的文件列表格式无效。");
        }

        var files = new List<CurseForgeFile>();
        foreach (var entry in data.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.Object)
                files.Add(ParseFile(entry, modId));
        }

        return new CurseForgeFilePage(files, GetTotalCount(root));
    }

    public async Task<string?> GetDownloadUrlAsync(
        int modId,
        int fileId,
        CancellationToken cancellationToken = default)
    {
        using var document = await GetAsync(
                $"/mods/{modId}/files/{fileId}/download-url",
                cancellationToken)
            .ConfigureAwait(false);

        return document.RootElement.TryGetProperty("data", out var data) &&
               data.ValueKind == JsonValueKind.String
            ? data.GetString()
            : null;
    }

    public static int? GetModLoaderType(LoaderKind loader) => loader switch
    {
        LoaderKind.Forge => 1,
        LoaderKind.Fabric => 4,
        LoaderKind.Quilt => 5,
        LoaderKind.NeoForge => 6,
        _ => null,
    };

    private Task<JsonDocument> GetAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
            throw new CurseForgeException("CurseForge 服务不可用。");

        return JsonApiClient.GetAsync(
            _http,
            _baseUrl + path,
            RequestTimeout,
            "CurseForge",
            static (message, inner) => inner is null
                ? new CurseForgeException(message)
                : new CurseForgeException(message, inner),
            request =>
            {
                if (!string.IsNullOrWhiteSpace(_apiKey))
                    request.Headers.TryAddWithoutValidation("x-api-key", _apiKey);
            },
            cancellationToken);
    }

    private static ModProject ParseProject(JsonElement entry) => new(
        ModSource.CurseForge,
        entry.GetInt("id").ToString(CultureInfo.InvariantCulture),
        entry.GetString("slug") ?? string.Empty,
        entry.GetString("name") ?? "未知 Mod",
        entry.GetString("summary") ?? string.Empty,
        GetFirstAuthor(entry),
        entry.GetLong("downloadCount"),
        entry.GetDate("dateModified"),
        [],
        GetIconUrl(entry));

    private static string? GetFirstAuthor(JsonElement entry)
    {
        if (!entry.TryGetProperty("authors", out var authors) ||
            authors.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var author in authors.EnumerateArray())
        {
            if (author.ValueKind == JsonValueKind.Object)
                return author.GetString("name");
        }

        return null;
    }

    private static string? GetIconUrl(JsonElement entry)
    {
        if (!entry.TryGetProperty("logo", out var logo) ||
            logo.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return logo.GetString("thumbnailUrl") ?? logo.GetString("url");
    }

    private static CurseForgeFile ParseFile(JsonElement entry, int modId)
    {
        var actualModId = entry.GetInt("modId");
        return new CurseForgeFile(
            entry.GetInt("id"),
            actualModId > 0 ? actualModId : modId,
            entry.GetString("displayName") ?? entry.GetString("fileName") ?? "未命名文件",
            entry.GetString("fileName") ?? string.Empty,
            entry.GetInt("releaseType"),
            entry.GetDate("fileDate"),
            entry.GetLong("fileLength"),
            GetSha1(entry),
            GetGameVersions(entry));
    }

    private static IReadOnlyList<string> GetGameVersions(JsonElement entry)
    {
        if (!entry.TryGetProperty("gameVersions", out var versions) ||
            versions.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<string>();
        foreach (var version in versions.EnumerateArray())
        {
            if (version.ValueKind == JsonValueKind.String)
            {
                var text = version.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                    result.Add(text);
            }
        }

        return result;
    }

    private static string? GetSha1(JsonElement entry)
    {
        if (!entry.TryGetProperty("hashes", out var hashes) ||
            hashes.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var hash in hashes.EnumerateArray())
        {
            if (hash.ValueKind == JsonValueKind.Object &&
                hash.GetInt("algo") == 1)
            {
                return hash.GetString("value");
            }
        }

        return null;
    }

    private static int GetTotalCount(JsonElement root) =>
        root.TryGetProperty("pagination", out var pagination) &&
        pagination.ValueKind == JsonValueKind.Object
            ? pagination.GetInt("totalCount")
            : 0;

}

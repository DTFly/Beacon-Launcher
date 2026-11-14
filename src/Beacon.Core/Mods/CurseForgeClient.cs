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

    public async Task<CurseForgeSearchResult> SearchModsAsync(
        string? gameVersion,
        LoaderKind? loader,
        int? categoryId,
        string? search,
        int index,
        int pageSize,
        int sortField = 2,
        bool sortDescending = true,
        int classId = 6,
        CancellationToken cancellationToken = default)
    {
        var query = new List<string>
        {
            "gameId=" + MinecraftGameId,
            "classId=" + classId,
            "sortField=" + sortField,
            "sortOrder=" + (sortDescending ? "desc" : "asc"),
            "index=" + Math.Max(0, index),
            "pageSize=" + Math.Clamp(pageSize, 1, MaxPageSize),
        };

        if (!string.IsNullOrWhiteSpace(gameVersion))
            query.Add("gameVersion=" + Uri.EscapeDataString(gameVersion));

        if (loader is { } loaderKind && loaderKind != LoaderKind.Vanilla &&
            GetModLoaderType(loaderKind) is { } loaderType)
        {
            query.Add("modLoaderType=" + loaderType);
        }

        if (categoryId is > 0)
            query.Add("categoryId=" + categoryId);

        if (!string.IsNullOrWhiteSpace(search))
            query.Add("searchFilter=" + Uri.EscapeDataString(search.Trim()));

        using var document = await GetAsync(
                "/mods/search?" + string.Join("&", query),
                cancellationToken)
            .ConfigureAwait(false);

        var root = document.RootElement;
        if (!root.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array)
        {
            throw new CurseForgeException("CurseForge 返回的 Mod 列表格式无效。");
        }

        var mods = new List<CurseForgeMod>();
        foreach (var entry in data.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.Object)
                mods.Add(ParseMod(entry));
        }

        return new CurseForgeSearchResult(mods, GetTotalCount(root));
    }

    public async Task<CurseForgeFilePage> GetFilesAsync(
        int modId,
        string? gameVersion,
        LoaderKind? loader,
        int index,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = new List<string>
        {
            "index=" + Math.Max(0, index),
            "pageSize=" + Math.Clamp(pageSize, 1, MaxPageSize),
        };

        if (!string.IsNullOrWhiteSpace(gameVersion))
            query.Add("gameVersion=" + Uri.EscapeDataString(gameVersion));

        if (loader is { } loaderKind && loaderKind != LoaderKind.Vanilla &&
            GetModLoaderType(loaderKind) is { } loaderType)
        {
            query.Add("modLoaderType=" + loaderType);
        }

        using var document = await GetAsync(
                $"/mods/{modId}/files?" + string.Join("&", query),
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

    public async Task<IReadOnlyList<CurseForgeCategory>> GetCategoriesAsync(
        int classId = 6,
        CancellationToken cancellationToken = default)
    {
        using var document = await GetAsync(
                $"/categories?gameId={MinecraftGameId}&classId={classId}",
                cancellationToken)
            .ConfigureAwait(false);

        var root = document.RootElement;
        if (!root.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var categories = new List<CurseForgeCategory>();
        foreach (var entry in data.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                continue;

            var parent = entry.GetInt("parentCategoryId");
            if (parent != 0)
                continue;

            var id = entry.GetInt("id");
            var name = entry.GetString("name");
            if (id > 0 && !string.IsNullOrWhiteSpace(name))
                categories.Add(new CurseForgeCategory(id, name));
        }

        return categories
            .OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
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

    private async Task<JsonDocument> GetAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
            throw new CurseForgeException("CurseForge 服务不可用。");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);

        using var request = new HttpRequestMessage(HttpMethod.Get, _baseUrl + path);
        if (!string.IsNullOrWhiteSpace(_apiKey))
            request.Headers.TryAddWithoutValidation("x-api-key", _apiKey);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        try
        {
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new CurseForgeException(
                    $"CurseForge 请求失败（HTTP {(int)response.StatusCode}）。");
            }

            var text = await response.Content
                .ReadAsStringAsync(timeout.Token)
                .ConfigureAwait(false);
            return JsonDocument.Parse(text);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CurseForgeException("CurseForge 请求超时。");
        }
        catch (HttpRequestException ex)
        {
            throw new CurseForgeException("无法连接 CurseForge。", ex);
        }
        catch (JsonException ex)
        {
            throw new CurseForgeException("CurseForge 返回了无效数据。", ex);
        }
    }

    private static CurseForgeMod ParseMod(JsonElement entry) => new(
        entry.GetInt("id"),
        entry.GetString("name") ?? "未知 Mod",
        entry.GetString("slug") ?? string.Empty,
        entry.GetString("summary") ?? string.Empty,
        GetFirstAuthor(entry),
        entry.GetLong("downloadCount"),
        entry.GetDate("dateModified"),
        GetIconUrl(entry));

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

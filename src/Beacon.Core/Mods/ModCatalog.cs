using System.Globalization;
using Beacon.Core.Build;
using Beacon.Core.Versions;

namespace Beacon.Core.Mods;

/// <summary>
/// 统一 CurseForge / Modrinth 的文件查询。
/// 两个来源都优先走 MCIM 镜像，失败时回退官方接口；MCIM 不接收 CurseForge API Key。
/// </summary>
public sealed class ModCatalog
{
    private const string McimCurseForgeBase = "https://mod.mcimirror.top/curseforge/v1";
    private const string McimModrinthBase = "https://mod.mcimirror.top/modrinth/v2";
    private const string OfficialModrinthBase = "https://api.modrinth.com/v2";

    private static readonly TimeSpan FileCacheLifetime = TimeSpan.FromMinutes(15);

    private readonly CurseForgeClient _curseForgeMcim;
    private readonly CurseForgeClient? _curseForgeOfficial;
    private readonly ModrinthClient _modrinthMcim;
    private readonly ModrinthClient _modrinthOfficial;
    private readonly ModCache _cache;

    public ModCatalog(HttpClient http, string? cacheDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(http);

        _curseForgeMcim = new CurseForgeClient(
            http,
            apiKey: string.Empty,
            baseUrl: McimCurseForgeBase,
            requiresKey: false);

        _curseForgeOfficial = BuildSecrets.HasCurseForgeApiKey
            ? new CurseForgeClient(http)
            : null;

        _modrinthMcim = new ModrinthClient(http, McimModrinthBase);
        _modrinthOfficial = new ModrinthClient(http, OfficialModrinthBase);
        _cache = new ModCache(cacheDirectory);
    }

    /// <summary>
    /// 查询单个来源的一页搜索结果；合并、去重和排序由上层统一处理。
    /// </summary>
    public Task<ModSearchPage> SearchSourceAsync(
        ModSource source,
        ContentKind kind,
        string? query,
        int offset,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (source == ModSource.CurseForge)
        {
            if (_curseForgeOfficial is null)
            {
                return _curseForgeMcim.SearchAsync(
                    kind, query, offset, limit, cancellationToken);
            }

            return TryWithFallbackRaceAsync(
                token => _curseForgeMcim.SearchAsync(
                    kind, query, offset, limit, token),
                token => _curseForgeOfficial.SearchAsync(
                    kind, query, offset, limit, token),
                cancellationToken);
        }

        return TryWithFallbackRaceAsync(
            token => _modrinthMcim.SearchAsync(
                kind, query, offset, limit, token),
            token => _modrinthOfficial.SearchAsync(
                kind, query, offset, limit, token),
            cancellationToken);
    }

    public async Task<ModFilePage> GetFilesAsync(
        ModSource source,
        string projectId,
        string? gameVersion,
        LoaderKind? loader,
        int offset,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var key = string.Join(
            '|',
            "files",
            source.ToString(),
            Escape(projectId),
            Escape(gameVersion),
            loader?.ToString() ?? string.Empty,
            offset.ToString(CultureInfo.InvariantCulture),
            pageSize.ToString(CultureInfo.InvariantCulture));

        if (await _cache.GetAsync<ModFilePage>(key, cancellationToken)
                .ConfigureAwait(false) is { } cached)
        {
            return cached;
        }

        ModFilePage result;
        if (source == ModSource.CurseForge)
        {
            if (!int.TryParse(projectId, out var modId))
                return new ModFilePage([], 0);

            if (_curseForgeOfficial is null)
            {
                result = await TryWithFallbackAsync(
                        () => _curseForgeMcim.GetFilesAsync(
                            modId, gameVersion, loader, offset, pageSize, cancellationToken),
                        null,
                        cancellationToken,
                        mapped => new ModFilePage(
                            mapped.Files.Select(Map).ToList(),
                            mapped.TotalCount))
                    .ConfigureAwait(false);
            }
            else
            {
                result = await TryWithFallbackRaceAsync(
                        token => _curseForgeMcim.GetFilesAsync(
                            modId, gameVersion, loader, offset, pageSize, token),
                        token => _curseForgeOfficial.GetFilesAsync(
                            modId, gameVersion, loader, offset, pageSize, token),
                        cancellationToken,
                        mapped => new ModFilePage(
                            mapped.Files.Select(Map).ToList(),
                            mapped.TotalCount))
                    .ConfigureAwait(false);
            }
        }
        else
        {
            // Modrinth 的项目版本接口没有分页，首次响应可能很大。
            // 同时尝试镜像与官方接口，先返回可用结果，避免镜像慢时白等 30 秒。
            result = await TryWithFallbackRaceAsync(
                    token => _modrinthMcim.GetFilesAsync(
                        projectId, gameVersion, loader, offset, pageSize, token),
                    token => _modrinthOfficial.GetFilesAsync(
                        projectId, gameVersion, loader, offset, pageSize, token),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await _cache
            .SetAsync(key, result, FileCacheLifetime, CancellationToken.None)
            .ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// 返回按优先级排列的下载地址：MCIM 文件 CDN 优先，原始 CDN 作为回退。
    /// </summary>
    public async Task<IReadOnlyList<string>> GetDownloadUrlsAsync(
        ModFile file,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        string? original = file.DownloadUrl;

        if (file.Source == ModSource.CurseForge &&
            int.TryParse(file.ProjectId, out var modId) &&
            int.TryParse(file.Id, out var fileId))
        {
            original = await TryWithFallbackAsync(
                    () => _curseForgeMcim.GetDownloadUrlAsync(modId, fileId, cancellationToken),
                    _curseForgeOfficial is null
                        ? null
                        : () => _curseForgeOfficial.GetDownloadUrlAsync(
                            modId,
                            fileId,
                            cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(original))
            return [];

        var mirror = ToMcimUrl(original);
        if (string.IsNullOrWhiteSpace(mirror) ||
            string.Equals(mirror, original, StringComparison.OrdinalIgnoreCase))
        {
            return [original];
        }

        return [mirror, original];
    }

    private static string Escape(string? value) =>
        Uri.EscapeDataString(value ?? string.Empty);

    private static async Task<T> TryWithFallbackAsync<T>(
        Func<Task<T>> primary,
        Func<Task<T>>? fallback,
        CancellationToken cancellationToken)
    {
        try
        {
            return await primary().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            if (fallback is null)
                throw;

            return await fallback().ConfigureAwait(false);
        }
    }

    private static async Task<T> TryWithFallbackRaceAsync<T>(
        Func<CancellationToken, Task<T>> primary,
        Func<CancellationToken, Task<T>> fallback,
        CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pending = new List<Task<T>>
        {
            primary(linked.Token),
            fallback(linked.Token),
        };
        Exception? lastError = null;

        while (pending.Count > 0)
        {
            var completed = await Task.WhenAny(pending).ConfigureAwait(false);
            pending.Remove(completed);
            try
            {
                var result = await completed.ConfigureAwait(false);
                linked.Cancel();
                foreach (var task in pending)
                    ObserveFault(task);
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        throw lastError ?? new InvalidOperationException("Mod 请求失败。");
    }

    private static async Task<TOut> TryWithFallbackRaceAsync<TIn, TOut>(
        Func<CancellationToken, Task<TIn>> primary,
        Func<CancellationToken, Task<TIn>> fallback,
        CancellationToken cancellationToken,
        Func<TIn, TOut> map)
    {
        var value = await TryWithFallbackRaceAsync(primary, fallback, cancellationToken)
            .ConfigureAwait(false);
        return map(value);
    }

    private static void ObserveFault(Task task)
    {
        _ = task.ContinueWith(
            static completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted |
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static async Task<TOut> TryWithFallbackAsync<TIn, TOut>(
        Func<Task<TIn>> primary,
        Func<Task<TIn>>? fallback,
        CancellationToken cancellationToken,
        Func<TIn, TOut> map)
    {
        var value = await TryWithFallbackAsync(primary, fallback, cancellationToken)
            .ConfigureAwait(false);
        return map(value);
    }

    private static ModFile Map(CurseForgeFile file)
    {
        var loaderTokens = new[] { "Fabric", "Forge", "NeoForge", "Quilt" };
        var loaders = file.GameVersions
            .Where(version => loaderTokens.Contains(version, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ModFile(
            ModSource.CurseForge,
            file.ModId.ToString(CultureInfo.InvariantCulture),
            file.Id.ToString(CultureInfo.InvariantCulture),
            file.DisplayName,
            file.FileName,
            file.ReleaseType,
            file.FileDate,
            file.FileLength,
            file.Sha1,
            file.GameVersions,
            loaders,
            null);
    }

    private static string? ToMcimUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var host = uri.Host.ToLowerInvariant();
        if (host is not ("edge.forgecdn.net"
            or "mediafilez.forgecdn.net"
            or "media.forgecdn.net"
            or "cdn.modrinth.com"))
        {
            return null;
        }

        return new UriBuilder(uri)
        {
            Host = "mod.mcimirror.top",
            Port = -1,
        }.Uri.AbsoluteUri;
    }
}

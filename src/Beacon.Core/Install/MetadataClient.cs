using Beacon.Core.Utilities;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Beacon.Core.Files;

namespace Beacon.Core.Install;

internal sealed class MetadataClient
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private readonly HttpClient _http;
    private readonly Downloader _downloader;
    private readonly string _cacheDirectory;

    public MetadataClient(HttpClient http, Downloader downloader, string cacheDirectory)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _cacheDirectory = Path.GetFullPath(cacheDirectory);
    }

    public string GetCachePath(string cacheName) => CachePath(cacheName);

    public async Task<string> GetTextAsync(
        string url,
        string cacheName,
        TimeSpan maxAge,
        MirrorMode mirror,
        string? sha1 = null,
        long? size = null,
        CancellationToken cancellationToken = default,
        bool force = false)
    {
        var path = CachePath(cacheName);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        if (!force &&
            File.Exists(path) &&
            IsFresh(path, maxAge) &&
            (string.IsNullOrWhiteSpace(sha1) || FileIntegrity.Matches(path, size, sha1)))
        {
            return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }

        if (File.Exists(path))
            File.Delete(path);

        var item = new RepairItem(
            path,
            RepairItemKind.VersionJson,
            url,
            sha1,
            size,
            Path.GetFileName(cacheName));
        await _downloader.DownloadAsync(item, mirror, null, cancellationToken).ConfigureAwait(false);
        return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
    }

    public async Task<JsonDocument> GetJsonAsync(
        string url,
        string cacheName,
        TimeSpan maxAge,
        MirrorMode mirror,
        string? sha1 = null,
        long? size = null,
        CancellationToken cancellationToken = default)
    {
        var path = CachePath(cacheName);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var text = await GetTextAsync(
                    url,
                    cacheName,
                    maxAge,
                    mirror,
                    sha1,
                    size,
                    cancellationToken,
                    force: attempt > 0)
                .ConfigureAwait(false);

            try
            {
                return JsonDocument.Parse(text, DocumentOptions);
            }
            catch (JsonException ex) when (attempt == 0)
            {
                _ = ex;
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (JsonException ex)
            {
                throw new InstallException($"元数据不是有效的 JSON：{path}", ex);
            }
        }

        throw new InstallException($"无法读取元数据：{path}");
    }

    public async Task<JsonObject> GetJsonObjectAsync(
        string url,
        string cacheName,
        TimeSpan maxAge,
        MirrorMode mirror,
        string? sha1 = null,
        long? size = null,
        CancellationToken cancellationToken = default)
    {
        var text = await GetTextAsync(
                url,
                cacheName,
                maxAge,
                mirror,
                sha1,
                size,
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return JsonNode.Parse(text) as JsonObject
                ?? throw new InstallException($"元数据根节点不是对象：{url}");
        }
        catch (JsonException ex)
        {
            throw new InstallException($"元数据不是有效的 JSON：{url}", ex);
        }
    }

    public async Task<string> DownloadInstallerAsync(
        string url,
        string cacheName,
        string displayName,
        MirrorMode mirror,
        CancellationToken cancellationToken = default)
    {
        var path = CachePath(cacheName);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        if (File.Exists(path) && PathUtility.IsZipArchive(path))
            return path;

        if (File.Exists(path))
            File.Delete(path);

        var sha1 = await TryGetSha1Async(url, cancellationToken).ConfigureAwait(false);
        var item = new RepairItem(
            path,
            RepairItemKind.Library,
            url,
            sha1,
            null,
            displayName);
        await _downloader.DownloadAsync(item, mirror, null, cancellationToken).ConfigureAwait(false);

        if (!PathUtility.IsZipArchive(path))
        {
            File.Delete(path);
            throw new InstallException($"安装器下载后不是有效的 ZIP 文件：{url}");
        }

        return path;
    }

    private async Task<string?> TryGetSha1Async(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var response = await _http
                .GetAsync(url + ".sha1", HttpCompletionOption.ResponseContentRead, timeout.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return null;

            var text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            var token = text
                .Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();
            return FileIntegrity.IsSha1(token) ? token : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        {
            return null;
        }
    }

    private bool IsFresh(string path, TimeSpan maxAge)
    {
        if (maxAge <= TimeSpan.Zero)
            return false;

        try
        {
            return DateTime.UtcNow - File.GetLastWriteTimeUtc(path) <= maxAge;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string CachePath(string cacheName)
    {
        if (string.IsNullOrWhiteSpace(cacheName))
            throw new ArgumentException("缓存名称不能为空。", nameof(cacheName));

        var relative = cacheName.Replace('/', Path.DirectorySeparatorChar);
        var path = Path.GetFullPath(Path.Combine(_cacheDirectory, relative));
        var root = _cacheDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InstallException($"缓存路径越界：{cacheName}");

        return path;
    }

}

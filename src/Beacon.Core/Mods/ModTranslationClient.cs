using System.Net;
using System.Text.Json;
using Beacon.Core.Utilities;

namespace Beacon.Core.Mods;

/// <summary>
/// 通过 MCIM 翻译接口读取 Modrinth / CurseForge 项目简介的中文译文。
/// 接口只提供按项目 ID 查询，不做批量翻译；结果按项目缓存在内存中。
/// </summary>
public sealed class ModTranslationClient
{
    private const string DefaultBaseUrl = "https://mod.mcimirror.top";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly object _cacheLock = new();
    private readonly Dictionary<string, ModTranslation> _cache = new(StringComparer.Ordinal);
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);

    public ModTranslationClient(HttpClient http, string baseUrl = DefaultBaseUrl)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _baseUrl = (baseUrl ?? DefaultBaseUrl).TrimEnd('/');
    }

    /// <summary>
    /// 获取简介译文。没有可用译文（例如接口返回 404）时返回 <c>null</c>；
    /// 网络或服务异常会抛出，由调用方决定是否重试。
    /// </summary>
    public async Task<ModTranslation?> TranslateAsync(
        ModSource source,
        string projectId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(projectId))
            return null;

        var key = source == ModSource.Modrinth
            ? "modrinth:" + projectId
            : "curseforge:" + projectId;

        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out var cached))
                return cached;

            if (_missing.Contains(key))
                return null;
        }

        var url = BuildUrl(source, projectId);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        HttpClients.ApplyUserAgent(request);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        try
        {
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token)
                .ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
            {
                lock (_cacheLock)
                    _missing.Add(key);
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"翻译请求失败（HTTP {(int)response.StatusCode}）。");
            }

            var text = await response.Content
                .ReadAsStringAsync(timeout.Token)
                .ConfigureAwait(false);
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;

            var original = root.GetString("original");
            var translated = root.GetString("translated");
            if (string.IsNullOrWhiteSpace(original) ||
                string.IsNullOrWhiteSpace(translated))
            {
                return null;
            }

            var result = new ModTranslation(
                original.Trim(),
                translated.Trim(),
                root.GetDate("translated_at"));

            lock (_cacheLock)
                _cache[key] = result;

            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("翻译请求超时。");
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("无法连接翻译服务。", ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("翻译服务返回了无效数据。", ex);
        }
    }

    private string BuildUrl(ModSource source, string projectId)
    {
        var escaped = Uri.EscapeDataString(projectId);
        return source == ModSource.Modrinth
            ? $"{_baseUrl}/translate/modrinth?project_id={escaped}"
            : $"{_baseUrl}/translate/curseforge?modId={escaped}";
    }
}

public sealed record ModTranslation(
    string Original,
    string Translated,
    DateTimeOffset? TranslatedAt);

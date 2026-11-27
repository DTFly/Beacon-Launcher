using System.Text.Json;

namespace Beacon.Core.Utilities;

/// <summary>
/// 统一的 JSON GET 请求：连接/超时/状态码/解析错误都使用同一种处理方式，
/// 具体异常类型由调用方提供。
/// </summary>
public static class JsonApiClient
{
    public static async Task<JsonDocument> GetAsync(
        HttpClient http,
        string url,
        TimeSpan timeout,
        string serviceName,
        Func<string, Exception?, Exception> createException,
        Action<HttpRequestMessage>? configureRequest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentNullException.ThrowIfNull(createException);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        HttpClients.ApplyUserAgent(request);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        configureRequest?.Invoke(request);

        try
        {
            using var response = await http
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutSource.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw createException(
                    $"{serviceName} 请求失败（HTTP {(int)response.StatusCode}）。",
                    null);
            }

            var text = await response.Content
                .ReadAsStringAsync(timeoutSource.Token)
                .ConfigureAwait(false);
            return JsonDocument.Parse(text);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw createException($"{serviceName} 请求超时。", null);
        }
        catch (HttpRequestException ex)
        {
            throw createException($"无法连接 {serviceName}。", ex);
        }
        catch (JsonException ex)
        {
            throw createException($"{serviceName} 返回了无效数据。", ex);
        }
    }
}

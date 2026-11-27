using System.Net;
using Beacon.Core.Build;

namespace Beacon.Core.Utilities;

/// <summary>
/// 项目统一的 HttpClient 创建入口。所有客户端都必须使用 IPv4 优先的连接回调，
/// 避免部分网络环境下 IPv6 连接静默超时。
/// </summary>
public static class HttpClients
{
    /// <summary>大文件下载：关闭重定向/解压，交给下载器自己处理镜像与校验。</summary>
    public static HttpClient CreateDownloadClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 64,
            EnableMultipleHttp2Connections = true,
            ConnectCallback = NetworkConnection.ConnectPreferIpv4Async,
        };

        var client = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };

        EnsureUserAgent(client);
        return client;
    }

    /// <summary>
    /// 启动器更新：允许自动重定向，整体不设超时（包可能有几十 MB），
    /// 连接阶段和空闲阶段分别由处理器与调用方控制。
    /// </summary>
    public static HttpClient CreateUpdateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 4,
            ConnectCallback = NetworkConnection.ConnectPreferIpv4Async,
        };

        var client = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };

        EnsureUserAgent(client);
        return client;
    }

    /// <summary>JSON API / 登录：允许自动解压，连接 15 秒、整体 30 秒超时。</summary>
    public static HttpClient CreateApiClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            MaxConnectionsPerServer = 16,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectCallback = NetworkConnection.ConnectPreferIpv4Async,
        };

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
    }

    public static void EnsureUserAgent(HttpClient client)
    {
        if (!client.DefaultRequestHeaders.Contains("User-Agent"))
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BuildInfo.UserAgent);
    }

    public static void ApplyUserAgent(HttpRequestMessage request) =>
        request.Headers.TryAddWithoutValidation("User-Agent", BuildInfo.UserAgent);
}

using System.Net;
using System.Net.Sockets;

namespace Beacon.Core.Utilities;

/// <summary>
/// 供所有 HttpClient 复用的连接策略。
/// </summary>
public static class NetworkConnection
{
    private const int ConnectTimeoutSeconds = 8;

    /// <summary>
    /// 优先 IPv4：部分网络会通告 IPv6 却静默丢弃，导致连接长时间卡住。
    /// 每个地址失败后继续尝试下一个地址，最后才报告失败。
    /// </summary>
    public static async ValueTask<Stream> ConnectPreferIpv4Async(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        var port = context.DnsEndPoint.Port;

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException ex)
        {
            throw new HttpRequestException($"无法解析主机：{host}", ex);
        }

        if (addresses.Length == 0)
            throw new HttpRequestException($"主机没有可用地址：{host}");

        var ordered = addresses
            .OrderBy(address => address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
            .ToList();

        Exception? lastError = null;
        foreach (var address in ordered)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true,
            };

            try
            {
                using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                connectTimeout.CancelAfter(TimeSpan.FromSeconds(ConnectTimeoutSeconds));
                await socket
                    .ConnectAsync(new IPEndPoint(address, port), connectTimeout.Token)
                    .ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                socket.Dispose();
                throw;
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException)
            {
                socket.Dispose();
                lastError = ex;
            }
        }

        throw new HttpRequestException($"无法连接主机：{host}:{port}", lastError);
    }
}

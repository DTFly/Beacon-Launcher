using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Beacon.Core.Build;

namespace Beacon.Core.Files;

public sealed class DownloaderOptions
{
    public int MaxAttempts { get; init; } = 3;

    public TimeSpan BaseRetryDelay { get; init; } = TimeSpan.FromMilliseconds(400);

    public TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromMinutes(5);
}

public sealed class Downloader
{
    private const int BufferSize = 81920;
    private const int MaxRedirects = 10;

    private readonly HttpClient _httpClient;
    private readonly DownloaderOptions _options;
    private long _httpRequests;

    public int MaxConcurrency { get; }

    public long HttpRequests => Interlocked.Read(ref _httpRequests);

    public Downloader(
        HttpClient httpClient,
        int maxConcurrency = 8,
        DownloaderOptions? options = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options ?? new DownloaderOptions();
        MaxConcurrency = Math.Clamp(maxConcurrency, 1, 32);

        if (!_httpClient.DefaultRequestHeaders.Contains("User-Agent"))
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BuildInfo.UserAgent);
    }

    public static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectCallback = ConnectAsync,
        };

        return new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    private static async ValueTask<Stream> ConnectAsync(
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
            throw new HttpRequestException($"无法解析下载主机：{host}", ex);
        }

        if (addresses.Length == 0)
            throw new HttpRequestException($"下载主机没有可用地址：{host}");

        // Prefer IPv4: some networks advertise IPv6 but silently drop it, which
        // turns every request into a long SYN_SENT timeout. Fall back to IPv6.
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
                connectTimeout.CancelAfter(TimeSpan.FromSeconds(10));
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

        throw new HttpRequestException($"无法连接下载主机：{host}:{port}", lastError);
    }

    public async Task<DownloadOutcome> DownloadAsync(
        RepairItem item,
        MirrorMode mirror,
        Action<long>? onBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (await FileIntegrity.MatchesAsync(item.Path, item.Size, item.Sha1, cancellationToken)
                .ConfigureAwait(false))
        {
            return new DownloadOutcome(false, 0, 0);
        }

        if (string.IsNullOrWhiteSpace(item.Url))
            throw new DownloadFailedException($"没有可用的下载地址：{item.Path}");

        if (!string.IsNullOrWhiteSpace(item.Sha1) && !FileIntegrity.IsSha1(item.Sha1))
            throw new DownloadFailedException($"版本 JSON 中的 SHA1 无效：{item.Path}");

        var candidates = MirrorResolver.GetCandidates(item.Url, mirror);
        var errors = new List<string>();
        var requests = 0;

        foreach (var candidate in candidates)
        {
            for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                requests++;

                try
                {
                    var bytes = await DownloadOnceAsync(
                            item,
                            candidate,
                            onBytes,
                            cancellationToken)
                        .ConfigureAwait(false);

                    return new DownloadOutcome(true, bytes, requests);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (TransientDownloadException ex)
                {
                    errors.Add($"{candidate.Host}: {ex.Message}");
                    if (attempt < _options.MaxAttempts)
                        await DelayBeforeRetryAsync(attempt, cancellationToken).ConfigureAwait(false);
                }
                catch (DownloadFailedException ex)
                {
                    errors.Add($"{candidate.Host}: {ex.Message}");
                    break;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
                {
                    errors.Add($"{candidate.Host}: {ex.Message}");
                    if (attempt < _options.MaxAttempts)
                        await DelayBeforeRetryAsync(attempt, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        var detail = string.Join(Environment.NewLine, errors.TakeLast(6));
        throw new DownloadFailedException(
            $"下载失败：{item.DisplayName}{Environment.NewLine}{detail}");
    }

    private async Task<long> DownloadOnceAsync(
        RepairItem item,
        Uri uri,
        Action<long>? onBytes,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(item.Path));
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var tempPath = item.Path + ".beacon-" + Guid.NewGuid().ToString("N")[..8] + ".part";

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.AttemptTimeout);

            var currentUri = uri;
            for (var redirectCount = 0; ; redirectCount++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);

                Interlocked.Increment(ref _httpRequests);
                using var response = await _httpClient
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);

                if (IsRedirect(response.StatusCode))
                {
                    if (redirectCount >= MaxRedirects)
                        throw new DownloadFailedException($"重定向次数过多：{item.DisplayName}");

                    var location = response.Headers.Location
                        ?? throw new DownloadFailedException($"重定向缺少 Location：{currentUri}");

                    var redirected = location.IsAbsoluteUri
                        ? location
                        : new Uri(currentUri, location);

                    try
                    {
                        currentUri = MirrorResolver.Validate(redirected.AbsoluteUri);
                    }
                    catch (DownloadFailedException ex)
                    {
                        throw new DownloadFailedException($"重定向地址无效：{ex.Message}");
                    }

                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    var status = (int)response.StatusCode;
                    if (status >= 500 || status is 408 or 429)
                        throw new TransientDownloadException($"HTTP {status}");

                    throw new DownloadFailedException($"HTTP {status} {response.ReasonPhrase}");
                }

                var contentLength = response.Content.Headers.ContentLength;
                if (item.Size is not null && contentLength is not null && contentLength.Value != item.Size.Value)
                {
                    throw new TransientDownloadException(
                        $"服务器文件大小 {contentLength} 与预期 {item.Size} 不一致");
                }

                long total = 0;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);

                await using (var source = await response.Content
                                 .ReadAsStreamAsync(timeout.Token)
                                 .ConfigureAwait(false))
                await using (var destination = new FileStream(
                                 tempPath,
                                 FileMode.CreateNew,
                                 FileAccess.Write,
                                 FileShare.None,
                                 BufferSize,
                                 useAsync: true))
                {
                    var buffer = new byte[BufferSize];
                    while (true)
                    {
                        var read = await source.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false);
                        if (read == 0)
                            break;

                        await destination.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                        hash.AppendData(buffer, 0, read);
                        total += read;
                        onBytes?.Invoke(read);
                    }

                    await destination.FlushAsync(timeout.Token).ConfigureAwait(false);
                }

                if (item.Size is not null && total != item.Size.Value)
                {
                    throw new TransientDownloadException(
                        $"下载大小 {total} 与预期 {item.Size} 不一致");
                }

                if (!string.IsNullOrWhiteSpace(item.Sha1))
                {
                    var actual = Convert.ToHexString(hash.GetHashAndReset());
                    if (!actual.Equals(item.Sha1, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new TransientDownloadException(
                            $"SHA1 校验失败（预期 {item.Sha1}，实际 {actual}）");
                    }
                }

                File.Move(tempPath, item.Path, overwrite: true);
                return total;
            }
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TransientDownloadException("下载超时", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new TransientDownloadException($"网络错误：{ex.Message}", ex);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static bool IsRedirect(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Redirect
            or HttpStatusCode.RedirectMethod
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private async Task DelayBeforeRetryAsync(int attempt, CancellationToken cancellationToken)
    {
        var delayMs = _options.BaseRetryDelay.TotalMilliseconds * Math.Pow(2, attempt - 1);
        if (delayMs <= 0)
            return;

        var jitterMs = Math.Min(250, delayMs / 2);
        var totalMs = delayMs + Random.Shared.NextDouble() * jitterMs;
        await Task.Delay(TimeSpan.FromMilliseconds(totalMs), cancellationToken).ConfigureAwait(false);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed class TransientDownloadException : Exception
    {
        public TransientDownloadException(string message) : base(message)
        {
        }

        public TransientDownloadException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}

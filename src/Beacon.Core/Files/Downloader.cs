using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using Beacon.Core.Build;
using Microsoft.Win32.SafeHandles;

namespace Beacon.Core.Files;

public sealed class DownloaderOptions
{
    public int MaxAttempts { get; init; } = 3;

    public TimeSpan BaseRetryDelay { get; init; } = TimeSpan.FromMilliseconds(400);

    /// <summary>等待响应头的最长时间；不是整个文件的下载时限。</summary>
    public TimeSpan ResponseHeadersTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>连续多久没有收到任何数据就认为连接已停滞。</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>达到此大小的文件会尝试分段并行下载。</summary>
    public long SegmentedDownloadThreshold { get; init; } = 12L * 1024 * 1024;

    /// <summary>分段下载时每段的最小大小。</summary>
    public long MinSegmentSize { get; init; } = 2L * 1024 * 1024;

    /// <summary>单个文件最多分成几段。</summary>
    public int MaxSegments { get; init; } = 6;
}

public sealed class Downloader
{
    private const int BufferSize = 256 * 1024;
    private const int MaxRedirects = 10;
    private const int IdleResetIntervalMs = 1000;
    private const int ConnectTimeoutSeconds = 8;

    private readonly HttpClient _httpClient;
    private readonly DownloaderOptions _options;
    private readonly SemaphoreSlim _segmentGate;
    private long _httpRequests;

    public int MaxConcurrency { get; }

    /// <summary>
    /// 资源对象阶段使用的并发数。资源对象通常只有几十 KB，
    /// 提高并发可以显著减少大量小文件的请求等待时间。
    /// </summary>
    public int AssetConcurrency { get; }

    public long HttpRequests => Interlocked.Read(ref _httpRequests);

    public Downloader(
        HttpClient httpClient,
        int maxConcurrency = 16,
        DownloaderOptions? options = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options ?? new DownloaderOptions();
        MaxConcurrency = Math.Clamp(maxConcurrency, 1, 64);
        AssetConcurrency = Math.Clamp(MaxConcurrency * 2, MaxConcurrency, 64);
        _segmentGate = new SemaphoreSlim(Math.Clamp(MaxConcurrency, 4, 16));

        if (!_httpClient.DefaultRequestHeaders.Contains("User-Agent"))
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BuildInfo.UserAgent);
    }

    public static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 64,
            EnableMultipleHttp2Connections = true,
            ConnectCallback = ConnectAsync,
        };

        return new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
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
                            forceHttp11: attempt > 1 ||
                                         item.Kind == RepairItemKind.AssetObject ||
                                         (item.Size is { } size && size >= 4L * 1024 * 1024),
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
        bool forceHttp11,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(item.Path));
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var tempPath = item.Path + ".beacon-" + Guid.NewGuid().ToString("N")[..8] + ".part";

        try
        {
            if (item.Size is { } size &&
                size >= _options.SegmentedDownloadThreshold &&
                size >= _options.MinSegmentSize * 2)
            {
                var segmented = await TrySegmentedDownloadAsync(
                        item,
                        uri,
                        size,
                        tempPath,
                        onBytes,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (segmented is { } bytes)
                    return bytes;

                // 服务器不支持 Range 或者分段请求失败时退回单连接下载。
            }

            using var timeout = CreateRequestTimeout(cancellationToken);
            using var response = await SendAsync(
                    uri,
                    range: null,
                    timeout.Token,
                    forceHttp11)
                .ConfigureAwait(false);
            EnsureSuccess(response);
            timeout.CancelAfter(_options.IdleTimeout);

            return await ReadToFileAsync(
                    response,
                    tempPath,
                    item,
                    timeout,
                    onBytes,
                    cancellationToken)
                .ConfigureAwait(false);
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

    /// <summary>
    /// 先请求第一段来判断服务器是否支持 Range。如果服务器忽略了 Range
    /// 并返回 200，就直接复用这个响应完成整文件下载，不浪费一次请求。
    /// </summary>
    private async Task<long?> TrySegmentedDownloadAsync(
        RepairItem item,
        Uri uri,
        long size,
        string tempPath,
        Action<long>? onBytes,
        CancellationToken cancellationToken)
    {
        var segments = BuildSegments(size, _options.MaxSegments, _options.MinSegmentSize);
        if (segments.Length < 2)
            return null;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var firstTimeout = CreateRequestTimeout(cancellationToken);

        HttpResponseMessage first;
        try
        {
            first = await SendAsync(
                    uri,
                    (segments[0].Start, segments[0].End),
                    firstTimeout.Token,
                    forceHttp11: true)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // 分段只是优化；首次探测失败时退回单连接，不阻断下载。
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or DownloadFailedException)
        {
            return null;
        }

        using (first)
        {
            if (first.StatusCode == HttpStatusCode.OK)
            {
                // Range 被忽略，服务器已经开始返回完整内容。
                firstTimeout.CancelAfter(_options.IdleTimeout);
                return await ReadToFileAsync(
                        first,
                        tempPath,
                        item,
                        firstTimeout,
                        onBytes,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!first.IsSuccessStatusCode)
                return null;

            if (first.StatusCode != HttpStatusCode.PartialContent ||
                !MatchesContentRange(first, segments[0], size))
            {
                return null;
            }

            await using var file = new FileStream(tempPath, new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
                Share = FileShare.Read,
                BufferSize = 0,
                Options = FileOptions.Asynchronous | FileOptions.RandomAccess,
            });
            file.SetLength(size);

            using var firstBodyTimeout = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
            firstBodyTimeout.CancelAfter(_options.IdleTimeout);

            var tasks = new List<Task>(segments.Length)
            {
                CopySegmentAsync(
                    first,
                    file.SafeFileHandle,
                    segments[0],
                    firstBodyTimeout,
                    onBytes,
                    linked.Token),
            };

            for (var index = 1; index < segments.Length; index++)
            {
                tasks.Add(DownloadSegmentAsync(
                    uri,
                    segments[index],
                    file.SafeFileHandle,
                    size,
                    onBytes,
                    linked.Token));
            }

            try
            {
                await WaitForSegmentsAsync(tasks, linked).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // 任意一段失败都退回单连接；Range 请求本身可能不被所有镜像支持。
                return null;
            }

            await file.FlushAsync(cancellationToken).ConfigureAwait(false);
            await file.DisposeAsync().ConfigureAwait(false);

            if (item.Size is { } expectedSize && new FileInfo(tempPath).Length != expectedSize)
            {
                throw new TransientDownloadException(
                    $"分段下载大小 {new FileInfo(tempPath).Length} 与预期 {expectedSize} 不一致");
            }

            if (!string.IsNullOrWhiteSpace(item.Sha1) &&
                !await FileIntegrity
                    .MatchesAsync(tempPath, size, item.Sha1, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new TransientDownloadException("分段下载 SHA1 校验失败");
            }

            File.Move(tempPath, item.Path, overwrite: true);
            return size;
        }
    }

    private async Task DownloadSegmentAsync(
        Uri uri,
        Segment segment,
        SafeFileHandle handle,
        long totalSize,
        Action<long>? onBytes,
        CancellationToken cancellationToken)
    {
        await _segmentGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    using var timeout = CreateRequestTimeout(cancellationToken);
                    using var response = await SendAsync(
                            uri,
                            (segment.Start, segment.End),
                            timeout.Token,
                            forceHttp11: true)
                        .ConfigureAwait(false);

                    if (response.StatusCode == HttpStatusCode.OK)
                        throw new SegmentFallbackException("服务器不支持分段下载");

                    if (response.StatusCode != HttpStatusCode.PartialContent)
                    {
                        EnsureSuccess(response);
                        throw new SegmentFallbackException(
                            $"HTTP {(int)response.StatusCode}");
                    }

                    if (!MatchesContentRange(response, segment, totalSize))
                        throw new SegmentFallbackException("Content-Range 不匹配");

                    timeout.CancelAfter(_options.IdleTimeout);
                    await CopySegmentAsync(
                            response,
                            handle,
                            segment,
                            timeout,
                            onBytes,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (SegmentFallbackException)
                {
                    throw;
                }
                catch (OperationCanceledException ex)
                {
                    if (attempt >= _options.MaxAttempts)
                        throw new SegmentFallbackException("分段下载超时", ex);
                }
                catch (TransientDownloadException ex)
                {
                    if (attempt >= _options.MaxAttempts)
                        throw new SegmentFallbackException(ex.Message, ex);
                }
                catch (DownloadFailedException ex)
                {
                    throw new SegmentFallbackException(ex.Message, ex);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException)
                {
                    if (attempt >= _options.MaxAttempts)
                        throw new SegmentFallbackException(ex.Message, ex);
                }

                await DelayBeforeRetryAsync(attempt, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _segmentGate.Release();
        }
    }

    private async Task CopySegmentAsync(
        HttpResponseMessage response,
        SafeFileHandle handle,
        Segment segment,
        CancellationTokenSource timeout,
        Action<long>? onBytes,
        CancellationToken cancellationToken)
    {
        await _segmentGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            await using var source = await response.Content
                .ReadAsStreamAsync(timeout.Token)
                .ConfigureAwait(false);

            long received = 0;
            var lastReset = Environment.TickCount64;

            while (received < segment.Length)
            {
                var want = (int)Math.Min(BufferSize, segment.Length - received);
                var read = await source
                    .ReadAsync(buffer.AsMemory(0, want), timeout.Token)
                    .ConfigureAwait(false);
                if (read == 0)
                    break;

                await RandomAccess
                    .WriteAsync(
                        handle,
                        buffer.AsMemory(0, read),
                        segment.Start + received,
                        timeout.Token)
                    .ConfigureAwait(false);

                received += read;
                onBytes?.Invoke(read);
                lastReset = ResetIdleTimeout(timeout, lastReset);
            }

            if (received != segment.Length)
            {
                throw new TransientDownloadException(
                    $"分段 {segment.Start}-{segment.End} 只收到 {received} 字节");
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            _segmentGate.Release();
        }
    }

    private async Task<long> ReadToFileAsync(
        HttpResponseMessage response,
        string tempPath,
        RepairItem item,
        CancellationTokenSource timeout,
        Action<long>? onBytes,
        CancellationToken cancellationToken)
    {
        var contentLength = response.Content.Headers.ContentLength;
        if (item.Size is not null && contentLength is not null && contentLength.Value != item.Size.Value)
        {
            throw new TransientDownloadException(
                $"服务器文件大小 {contentLength} 与预期 {item.Size} 不一致");
        }

        long total = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);

        try
        {
            await using var source = await response.Content
                .ReadAsStreamAsync(timeout.Token)
                .ConfigureAwait(false);
            await using var destination = new FileStream(tempPath, new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
                Share = FileShare.None,
                BufferSize = 0,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
            });

            if (item.Size is { } expectedSize)
                destination.SetLength(expectedSize);

            var lastReset = Environment.TickCount64;
            while (true)
            {
                // 某些镜像在发完 Content-Length 指定的字节后仍保持连接，
                // 不发送 EOF；不能一直等到空闲超时。
                if (contentLength is { } expectedLength && total >= expectedLength)
                    break;

                var want = contentLength is { } length
                    ? (int)Math.Min(BufferSize, length - total)
                    : BufferSize;
                if (want <= 0)
                    break;

                var read = await source
                    .ReadAsync(buffer.AsMemory(0, want), timeout.Token)
                    .ConfigureAwait(false);
                if (read == 0)
                    break;

                await destination
                    .WriteAsync(buffer.AsMemory(0, read), timeout.Token)
                    .ConfigureAwait(false);

                hash.AppendData(buffer, 0, read);
                total += read;
                onBytes?.Invoke(read);
                lastReset = ResetIdleTimeout(timeout, lastReset);
            }

            await destination.FlushAsync(timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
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

    private long ResetIdleTimeout(CancellationTokenSource timeout, long lastReset)
    {
        var now = Environment.TickCount64;
        if (now - lastReset < IdleResetIntervalMs)
            return lastReset;

        timeout.CancelAfter(_options.IdleTimeout);
        return now;
    }

    private async Task<HttpResponseMessage> SendAsync(
        Uri initialUri,
        (long Start, long End)? range,
        CancellationToken cancellationToken,
        bool forceHttp11 = false)
    {
        var currentUri = initialUri;
        for (var redirectCount = 0; ; redirectCount++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            if (range is { } value)
            {
                request.Headers.Range = new RangeHeaderValue(value.Start, value.End);

                // 分段请求固定走 HTTP/1.1：每段使用独立连接，避免多条
                // Range 流共用一条 HTTP/2 连接时被单连接的窗口/限速拖慢。
                request.Version = HttpVersion.Version11;
                request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
            }
            else if (forceHttp11)
            {
                // 部分镜像节点对较大的 HTTP/2 下载会长时间不推数据。
                // 大文件或重试时改用独立 HTTP/1.1 连接更稳定。
                request.Version = HttpVersion.Version11;
                request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
            }

            Interlocked.Increment(ref _httpRequests);
            var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!IsRedirect(response.StatusCode))
                return response;

            using (response)
            {
                if (redirectCount >= MaxRedirects)
                    throw new DownloadFailedException($"重定向次数过多：{initialUri}");

                var location = response.Headers.Location
                    ?? throw new DownloadFailedException($"重定向缺少 Location：{currentUri}");

                var redirected = location.IsAbsoluteUri
                    ? location
                    : new Uri(currentUri, location);

                try
                {
                    currentUri = MirrorResolver.ValidateRedirect(initialUri, redirected);
                }
                catch (DownloadFailedException ex)
                {
                    throw new DownloadFailedException($"重定向地址无效：{ex.Message}");
                }
            }
        }
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;

        var status = (int)response.StatusCode;
        if (status >= 500 || status == 408)
            throw new TransientDownloadException($"HTTP {status}");

        // 429 表示当前镜像限流；继续重试同一个节点只会更慢，
        // 直接切换下一个下载源（通常是官方源）。
        throw new DownloadFailedException($"HTTP {status} {response.ReasonPhrase}");
    }

    private static async Task WaitForSegmentsAsync(
        IReadOnlyList<Task> tasks,
        CancellationTokenSource linked)
    {
        var remaining = new List<Task>(tasks);
        while (remaining.Count > 0)
        {
            var finished = await Task.WhenAny(remaining).ConfigureAwait(false);
            remaining.Remove(finished);

            if (finished.IsFaulted || finished.IsCanceled)
            {
                linked.Cancel();
                if (remaining.Count > 0)
                {
                    try
                    {
                        await Task.WhenAll(remaining).ConfigureAwait(false);
                    }
                    catch
                    {
                        // 只需要等待其余分段停止，异常由 finished 报告。
                    }
                }

                await finished.ConfigureAwait(false);
            }
        }
    }

    private static bool MatchesContentRange(
        HttpResponseMessage response,
        Segment segment,
        long totalSize)
    {
        var range = response.Content.Headers.ContentRange;
        return range is not null &&
               range.From is { } from &&
               range.To is { } to &&
               range.Length is { } length &&
               from == segment.Start &&
               to == segment.End &&
               length == totalSize;
    }

    private static Segment[] BuildSegments(long size, int maxSegments, long minSegmentSize)
    {
        if (size <= 0 || minSegmentSize <= 0 || maxSegments < 2)
            return [];

        var desired = Math.Min(maxSegments, Math.Max(2, size / minSegmentSize));
        var count = (int)desired;
        if (count < 2)
            return [];

        var baseLength = size / count;
        var remainder = size % count;
        var segments = new Segment[count];
        long start = 0;

        for (var index = 0; index < count; index++)
        {
            var length = baseLength + (index < remainder ? 1 : 0);
            if (length <= 0)
                return [];

            segments[index] = new Segment(start, start + length - 1);
            start += length;
        }

        return segments;
    }

    private CancellationTokenSource CreateRequestTimeout(CancellationToken cancellationToken)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.ResponseHeadersTimeout);
        return timeout;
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

    private readonly record struct Segment(long Start, long End)
    {
        public long Length => End - Start + 1;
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

    private sealed class SegmentFallbackException : Exception
    {
        public SegmentFallbackException(string message) : base(message)
        {
        }

        public SegmentFallbackException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}

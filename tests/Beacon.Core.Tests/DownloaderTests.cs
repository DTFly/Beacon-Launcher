using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Beacon.Core.Build;
using Beacon.Core.Files;

namespace Beacon.Core.Tests;

public sealed class DownloaderTests
{
    private const string HelloSha1 = "aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d";

    [Fact]
    public async Task Download_writes_the_file_and_sends_the_launcher_user_agent()
    {
        using var temp = new TempDirectory();
        var handler = new StubHandler((_, _) => Task.FromResult(Text("hello")));
        using var client = new HttpClient(handler);
        var downloader = CreateDownloader(client);
        var item = CreateItem(temp, "libraries", "https://piston-data.mojang.com/v1/objects/x/a.jar", HelloSha1, 5);

        var outcome = await downloader.DownloadAsync(
            item,
            MirrorMode.Official,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(outcome.Downloaded);
        Assert.Equal(1, outcome.HttpRequests);
        Assert.Equal("hello", File.ReadAllText(item.Path));
        Assert.Equal(BuildInfo.UserAgent, handler.LastUserAgent);
    }

    [Fact]
    public async Task Download_skips_a_valid_file_without_any_http_request()
    {
        using var temp = new TempDirectory();
        var destination = Path.Combine(temp.Path, "libraries", "a.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await File.WriteAllTextAsync(
            destination,
            "hello",
            new UTF8Encoding(false),
            TestContext.Current.CancellationToken);

        var handler = new StubHandler((_, _) =>
            Task.FromResult(Text("should not be requested")));
        using var client = new HttpClient(handler);
        var downloader = CreateDownloader(client);
        var item = new RepairItem(
            destination,
            RepairItemKind.Library,
            "https://piston-data.mojang.com/v1/objects/x/a.jar",
            HelloSha1,
            5,
            "a.jar");

        var outcome = await downloader.DownloadAsync(
            item,
            MirrorMode.Official,
            null,
            TestContext.Current.CancellationToken);

        Assert.False(outcome.Downloaded);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public async Task Download_retries_server_errors_with_exponential_backoff()
    {
        using var temp = new TempDirectory();
        var handler = new StubHandler((_, attempt) => Task.FromResult(
            attempt < 3 ? Text("busy", HttpStatusCode.InternalServerError) : Text("hello")));
        using var client = new HttpClient(handler);
        var downloader = CreateDownloader(client);
        var item = CreateItem(temp, "libraries", "https://piston-data.mojang.com/v1/objects/x/a.jar", HelloSha1, 5);

        var outcome = await downloader.DownloadAsync(
            item,
            MirrorMode.Official,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(outcome.Downloaded);
        Assert.Equal(3, handler.Requests);
        Assert.Equal("hello", File.ReadAllText(item.Path));
    }

    [Fact]
    public async Task Download_does_not_retry_404_and_leaves_no_partial_file()
    {
        using var temp = new TempDirectory();
        var handler = new StubHandler((_, _) => Task.FromResult(Text("missing", HttpStatusCode.NotFound)));
        using var client = new HttpClient(handler);
        var downloader = CreateDownloader(client);
        var item = CreateItem(temp, "libraries", "https://piston-data.mojang.com/v1/objects/x/a.jar", HelloSha1, 5);

        var error = await Assert.ThrowsAsync<DownloadFailedException>(() =>
            downloader.DownloadAsync(
                item,
                MirrorMode.Official,
                null,
                TestContext.Current.CancellationToken));

        Assert.Contains("404", error.Message);
        Assert.Equal(1, handler.Requests);
        Assert.False(File.Exists(item.Path));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(item.Path)!, "*.part"));
    }

    [Fact]
    public async Task Download_rejects_a_hash_mismatch_and_cleans_up()
    {
        using var temp = new TempDirectory();
        var handler = new StubHandler((_, _) => Task.FromResult(Text("HELLO")));
        using var client = new HttpClient(handler);
        var downloader = CreateDownloader(client);
        var item = CreateItem(temp, "libraries", "https://piston-data.mojang.com/v1/objects/x/a.jar", HelloSha1, 5);

        var error = await Assert.ThrowsAsync<DownloadFailedException>(() =>
            downloader.DownloadAsync(
                item,
                MirrorMode.Official,
                null,
                TestContext.Current.CancellationToken));

        Assert.Contains("SHA1", error.Message);
        Assert.Equal(3, handler.Requests);
        Assert.False(File.Exists(item.Path));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(item.Path)!, "*.part"));
    }

    [Fact]
    public async Task Download_assembles_a_large_file_from_parallel_range_requests()
    {
        using var temp = new TempDirectory();
        var payload = CreatePayload(1024 * 1024);
        var handler = new RangeHandler(payload);
        using var client = new HttpClient(handler);
        var downloader = CreateSegmentedDownloader(client);
        var item = CreateLargeItem(temp, payload);

        var outcome = await downloader.DownloadAsync(
            item,
            MirrorMode.Official,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(outcome.Downloaded);
        Assert.Equal(payload.Length, outcome.BytesDownloaded);
        Assert.Equal(4, handler.RangeRequests);
        Assert.True(handler.UsesHttp11ForRanges);
        Assert.Equal(payload, await File.ReadAllBytesAsync(item.Path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Download_reuses_the_full_response_when_a_server_ignores_range()
    {
        using var temp = new TempDirectory();
        var payload = CreatePayload(1024 * 1024);
        var handler = new StubHandler((_, _) => Task.FromResult(Binary(payload)));
        using var client = new HttpClient(handler);
        var downloader = CreateSegmentedDownloader(client);
        var item = CreateLargeItem(temp, payload);

        var outcome = await downloader.DownloadAsync(
            item,
            MirrorMode.Official,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(outcome.Downloaded);
        Assert.Equal(1, handler.Requests);
        Assert.Equal(payload, await File.ReadAllBytesAsync(item.Path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Auto_mode_falls_back_to_official_after_a_mirror_404()
    {
        using var temp = new TempDirectory();
        var handler = new StubHandler((request, _) => Task.FromResult(
            request.RequestUri!.Host.Equals("bmclapi2.bangbang93.com", StringComparison.OrdinalIgnoreCase)
                ? Text("missing", HttpStatusCode.NotFound)
                : Text("hello")));
        using var client = new HttpClient(handler);
        var downloader = CreateDownloader(client);
        var item = CreateItem(
            temp,
            "libraries",
            "https://libraries.minecraft.net/com/example/a.jar",
            HelloSha1,
            5);

        var outcome = await downloader.DownloadAsync(
            item,
            MirrorMode.Auto,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(outcome.Downloaded);
        Assert.Equal(2, handler.Requests);
        Assert.Equal("libraries.minecraft.net", handler.LastHost);
        Assert.Equal("hello", File.ReadAllText(item.Path));
    }

    [Fact]
    public async Task Download_follows_an_allowlisted_redirect()
    {
        using var temp = new TempDirectory();
        var handler = new StubHandler((request, _) =>
        {
            if (request.RequestUri!.Host.Equals("libraries.minecraft.net", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(Redirect("https://piston-data.mojang.com/v1/objects/x/a.jar"));

            return Task.FromResult(Text("hello"));
        });
        using var client = new HttpClient(handler);
        var downloader = CreateDownloader(client);
        var item = CreateItem(
            temp,
            "libraries",
            "https://libraries.minecraft.net/com/example/a.jar",
            HelloSha1,
            5);

        var outcome = await downloader.DownloadAsync(
            item,
            MirrorMode.Official,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(outcome.Downloaded);
        Assert.Equal(1, outcome.HttpRequests);
        Assert.Equal(2, handler.Requests);
        Assert.Equal("piston-data.mojang.com", handler.LastHost);
        Assert.Equal("hello", File.ReadAllText(item.Path));
    }

    [Fact]
    public async Task Download_rejects_a_redirect_outside_the_allowlist()
    {
        using var temp = new TempDirectory();
        var handler = new StubHandler((_, _) =>
            Task.FromResult(Redirect("https://example.com/a.jar")));
        using var client = new HttpClient(handler);
        var downloader = CreateDownloader(client);
        var item = CreateItem(
            temp,
            "libraries",
            "https://piston-data.mojang.com/v1/objects/x/a.jar",
            HelloSha1,
            5);

        var error = await Assert.ThrowsAsync<DownloadFailedException>(() =>
            downloader.DownloadAsync(
                item,
                MirrorMode.Official,
                null,
                TestContext.Current.CancellationToken));

        Assert.Contains("白名单", error.Message);
        Assert.Equal(1, handler.Requests);
        Assert.False(File.Exists(item.Path));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(item.Path)!, "*.part"));
    }

    private static Downloader CreateDownloader(HttpClient client) =>
        new(
            client,
            maxConcurrency: 4,
            new DownloaderOptions
            {
                MaxAttempts = 3,
                BaseRetryDelay = TimeSpan.Zero,
                ResponseHeadersTimeout = TimeSpan.FromSeconds(20),
                IdleTimeout = TimeSpan.FromSeconds(20),
            });

    private static RepairItem CreateItem(
        TempDirectory temp,
        string subdirectory,
        string url,
        string sha1,
        long size) =>
        new(
            Path.Combine(temp.Path, subdirectory, "a.jar"),
            RepairItemKind.Library,
            url,
            sha1,
            size,
            "a.jar");

    private static Downloader CreateSegmentedDownloader(HttpClient client) =>
        new(
            client,
            maxConcurrency: 4,
            new DownloaderOptions
            {
                MaxAttempts = 2,
                BaseRetryDelay = TimeSpan.Zero,
                ResponseHeadersTimeout = TimeSpan.FromSeconds(10),
                IdleTimeout = TimeSpan.FromSeconds(10),
                SegmentedDownloadThreshold = 256 * 1024,
                MinSegmentSize = 64 * 1024,
                MaxSegments = 4,
            });

    private static RepairItem CreateLargeItem(TempDirectory temp, byte[] payload) =>
        new(
            Path.Combine(temp.Path, "libraries", "large.bin"),
            RepairItemKind.Library,
            "https://piston-data.mojang.com/v1/objects/x/large.bin",
            Convert.ToHexString(SHA1.HashData(payload)).ToLowerInvariant(),
            payload.Length,
            "large.bin");

    private static byte[] CreatePayload(int size)
    {
        var payload = new byte[size];
        new Random(42).NextBytes(payload);
        return payload;
    }

    private static HttpResponseMessage Text(
        string text,
        HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(text)),
        };

    private static HttpResponseMessage Binary(byte[] payload) =>
        new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload),
        };

    private static HttpResponseMessage Redirect(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Redirect);
        response.Headers.Location = new Uri(location);
        return response;
    }

    private sealed class RangeHandler : HttpMessageHandler
    {
        private readonly byte[] _payload;
        private int _requests;
        private int _rangeRequests;
        private int _nonHttp11Ranges;

        public RangeHandler(byte[] payload)
        {
            _payload = payload;
        }

        public int Requests => Volatile.Read(ref _requests);

        public int RangeRequests => Volatile.Read(ref _rangeRequests);

        public bool UsesHttp11ForRanges => Volatile.Read(ref _nonHttp11Ranges) == 0;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);

            var range = request.Headers.Range?.Ranges.FirstOrDefault();
            if (range?.From is not { } from)
                return Task.FromResult(Binary(_payload));

            var to = Math.Min(range.To ?? _payload.Length - 1, _payload.Length - 1);
            if (from < 0 || from >= _payload.Length || to < from)
            {
                return Task.FromResult(new HttpResponseMessage(
                    HttpStatusCode.RequestedRangeNotSatisfiable));
            }

            if (request.Version != HttpVersion.Version11)
                Interlocked.Increment(ref _nonHttp11Ranges);

            Interlocked.Increment(ref _rangeRequests);
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(_payload[(int)from..(int)(to + 1)]),
            };
            response.Content.Headers.ContentRange =
                new ContentRangeHeaderValue(from, to, _payload.Length);
            return Task.FromResult(response);
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, int, Task<HttpResponseMessage>> _responder;
        private int _requests;

        public StubHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        public int Requests => Volatile.Read(ref _requests);

        public string? LastUserAgent { get; private set; }

        public string? LastHost { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var attempt = Interlocked.Increment(ref _requests);
            LastUserAgent = request.Headers.UserAgent.ToString();
            LastHost = request.RequestUri?.Host;
            return _responder(request, attempt);
        }
    }
}

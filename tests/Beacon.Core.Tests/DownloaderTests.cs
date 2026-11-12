using System.Net;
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
                AttemptTimeout = TimeSpan.FromSeconds(20),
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

    private static HttpResponseMessage Text(
        string text,
        HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(text)),
        };

    private static HttpResponseMessage Redirect(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Redirect);
        response.Headers.Location = new Uri(location);
        return response;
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

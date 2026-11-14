using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Beacon.Core.Configuration;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Versions;

namespace Beacon.Core.Tests;

public sealed class RepairServiceTests
{
    private const string ClientText = "client";
    private const string LibraryText = "library";
    private const string LoggingText = "logging";
    private const string AssetText = "asset";

    [Fact]
    public async Task Repair_downloads_the_index_missing_libraries_and_asset_objects()
    {
        using var fixture = CreateFixture(out var indexBytes);
        var planner = fixture.CreatePlanner();
        var plan = planner.CreatePlan("current", Fixture.VersionName);

        Assert.Equal(3, plan.Items.Count);
        Assert.NotNull(plan.AssetIndexItem);
        Assert.NotNull(plan.AssetIndex);

        var handler = new ServeHandler(indexBytes);
        using var client = new HttpClient(handler);
        var downloader = new Downloader(
            client,
            maxConcurrency: 4,
            new DownloaderOptions
            {
                MaxAttempts = 2,
                BaseRetryDelay = TimeSpan.Zero,
                ResponseHeadersTimeout = TimeSpan.FromSeconds(20),
            IdleTimeout = TimeSpan.FromSeconds(20),
            });
        var service = new RepairService(planner, downloader);

        var result = await service.RepairAsync(
            plan,
            MirrorMode.Official,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(5, result.Checked);
        Assert.Equal(5, result.Downloaded);
        Assert.Equal(0, result.Skipped);
        Assert.Equal(5, handler.Requests);

        Assert.Equal(ClientText, File.ReadAllText(Path.Combine(fixture.GameRoot, "versions", Fixture.VersionName, Fixture.VersionName + ".jar")));
        Assert.Equal(LibraryText, File.ReadAllText(Path.Combine(fixture.GameRoot, "libraries", "example", "lib", "1.0", "lib-1.0.jar")));
        Assert.Equal(LoggingText, File.ReadAllText(Path.Combine(fixture.GameRoot, "assets", "log_configs", "client.xml")));
        Assert.Equal(AssetText, File.ReadAllText(Path.Combine(fixture.GameRoot, "assets", "objects", Hash(AssetText)[..2], Hash(AssetText))));
        Assert.Equal(indexBytes.Length, new FileInfo(Path.Combine(fixture.GameRoot, "assets", "indexes", "1.json")).Length);
    }

    [Fact]
    public async Task Repair_does_not_request_anything_when_all_files_are_valid()
    {
        using var fixture = CreateFixture(out var indexBytes);
        var planner = fixture.CreatePlanner();

        var firstHandler = new ServeHandler(indexBytes);
        using (var firstClient = new HttpClient(firstHandler))
        {
            var firstDownloader = new Downloader(firstClient, 4, FastOptions());
            var firstService = new RepairService(planner, firstDownloader);
            var first = await firstService.RepairAsync(
                planner.CreatePlan("current", Fixture.VersionName),
                MirrorMode.Official,
                null,
                TestContext.Current.CancellationToken);
            Assert.True(first.Succeeded);
        }

        var secondPlan = planner.CreatePlan("current", Fixture.VersionName);
        Assert.Null(secondPlan.AssetIndexItem);
        Assert.Equal(3, secondPlan.Items.Count);

        var secondHandler = new ServeHandler(indexBytes);
        using var secondClient = new HttpClient(secondHandler);
        var secondDownloader = new Downloader(secondClient, 4, FastOptions());
        var secondService = new RepairService(planner, secondDownloader);

        var result = await secondService.RepairAsync(
            secondPlan,
            MirrorMode.Official,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(0, result.Downloaded);
        Assert.Equal(4, result.Skipped);
        Assert.Equal(0, secondHandler.Requests);
    }

    private static DownloaderOptions FastOptions() =>
        new()
        {
            MaxAttempts = 2,
            BaseRetryDelay = TimeSpan.Zero,
            ResponseHeadersTimeout = TimeSpan.FromSeconds(20),
            IdleTimeout = TimeSpan.FromSeconds(20),
        };

    private static string Hash(string text) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static Fixture CreateFixture(out byte[] indexBytes)
    {
        var temp = new TempDirectory();
        var launcherDirectory = Path.Combine(temp.Path, "launcher");
        var gameRoot = Path.Combine(launcherDirectory, ".minecraft");
        Directory.CreateDirectory(gameRoot);

        var assetHash = Hash(AssetText);
        var indexJson = JsonSerializer.Serialize(new
        {
            objects = new Dictionary<string, object>
            {
                ["minecraft/test.txt"] = new { hash = assetHash, size = Encoding.UTF8.GetByteCount(AssetText) },
            },
        });
        indexBytes = Encoding.UTF8.GetBytes(indexJson);
        var indexSha1 = Convert.ToHexString(SHA1.HashData(indexBytes)).ToLowerInvariant();
        var indexSize = indexBytes.Length;

        var versionDirectory = Path.Combine(gameRoot, "versions", Fixture.VersionName);
        Directory.CreateDirectory(versionDirectory);

        var versionJson = $$"""
        {
          "id": "{{Fixture.VersionName}}",
          "mainClass": "example.Main",
          "assetIndex": {
            "id": "1",
            "url": "https://piston-meta.mojang.com/v1/packages/{{indexSha1}}/1.json",
            "sha1": "{{indexSha1}}",
            "size": {{indexSize}}
          },
          "downloads": {
            "client": {
              "url": "https://piston-data.mojang.com/v1/objects/client/client.jar",
              "sha1": "{{Hash(ClientText)}}",
              "size": {{Encoding.UTF8.GetByteCount(ClientText)}}
            }
          },
          "logging": {
            "client": {
              "argument": "-Dlog4j.configurationFile=${path}",
              "file": {
                "id": "client.xml",
                "url": "https://piston-data.mojang.com/v1/objects/log/client.xml",
                "sha1": "{{Hash(LoggingText)}}",
                "size": {{Encoding.UTF8.GetByteCount(LoggingText)}}
              }
            }
          },
          "libraries": [
            {
              "name": "example:lib:1.0",
              "downloads": {
                "artifact": {
                  "path": "example/lib/1.0/lib-1.0.jar",
                  "url": "https://libraries.minecraft.net/example/lib/1.0/lib-1.0.jar",
                  "sha1": "{{Hash(LibraryText)}}",
                  "size": {{Encoding.UTF8.GetByteCount(LibraryText)}}
                }
              }
            }
          ]
        }
        """;

        File.WriteAllText(
            Path.Combine(versionDirectory, Fixture.VersionName + ".json"),
            versionJson,
            new UTF8Encoding(false));

        var paths = new BlPaths(Path.Combine(temp.Path, "data"));
        var configService = new ConfigService(paths);
        new GlobalSettingsService(configService).Save(new GlobalSettings
        {
            MinMemoryMb = 1024,
            MaxMemoryMb = 2048,
            IsolationMode = "on",
            Mirror = "official",
        });

        var folders = new GameFolderService(
            paths,
            configService,
            launcherDirectory,
            Path.Combine(temp.Path, "official"));
        var scanner = new VersionScanner(new IsolationStore(paths.IsolationFile));

        return new Fixture(temp, gameRoot, folders, scanner, configService);
    }

    private sealed record Fixture(
        TempDirectory Temp,
        string GameRoot,
        GameFolderService Folders,
        VersionScanner Scanner,
        ConfigService Config) : IDisposable
    {
        public const string VersionName = "Test Version";

        public RepairPlanner CreatePlanner() => new(Folders, Scanner, Config);

        public void Dispose() => Temp.Dispose();
    }

    private sealed class ServeHandler : HttpMessageHandler
    {
        private readonly byte[] _indexBytes;
        private int _requests;

        public ServeHandler(byte[] indexBytes)
        {
            _indexBytes = indexBytes;
        }

        public int Requests => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            var path = request.RequestUri!.AbsolutePath;

            if (path.EndsWith("/1.json", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(Binary(_indexBytes));

            if (path.EndsWith("/client.jar", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(Text(ClientText));

            if (path.EndsWith("/lib-1.0.jar", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(Text(LibraryText));

            if (path.EndsWith("/client.xml", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(Text(LoggingText));

            if (path.EndsWith("/" + Hash(AssetText), StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(Text(AssetText));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Text(string text) =>
            Binary(Encoding.UTF8.GetBytes(text));

        private static HttpResponseMessage Binary(byte[] bytes) =>
            new(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(bytes),
            };
    }
}

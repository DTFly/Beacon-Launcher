using System.Net;
using System.Security.Cryptography;
using System.Text;
using Beacon.Core.Configuration;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Install;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Tests;

public sealed class InstallServiceTests
{
    private const string VersionId = "1.0-test";

    [Fact]
    public async Task Installs_a_minimal_vanilla_version_and_reuses_the_repair_engine()
    {
        var responses = CreateResponses();
        using var context = new Context(responses, IsolationPolicy.Always);

        var result = await context.Installer.InstallAsync(
            context.FolderService.CurrentPath,
            VersionId,
            MirrorMode.Official,
            progress: null,
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(VersionId, result.VersionId);
        Assert.True(File.Exists(Path.Combine(result.VersionDirectory, VersionId + ".json")));

        var clientJar = Path.Combine(result.VersionDirectory, VersionId + ".jar");
        Assert.True(File.Exists(clientJar));
        Assert.Equal("CLIENT", File.ReadAllText(clientJar));

        var library = Path.Combine(
            context.FolderService.CurrentPath,
            "libraries",
            "com",
            "example",
            "lib",
            "1.0",
            "lib-1.0.jar");
        Assert.True(File.Exists(library));
        Assert.Equal("LIB", File.ReadAllText(library));

        Assert.Equal(0, result.Repair.Failed);
        Assert.True(result.Repair.Downloaded >= 2);

        var folder = context.FolderService.GetSelectedFolder();
        Assert.NotNull(folder);
        var installed = Assert.Single(
            new VersionScanner(context.IsolationStore)
                .Scan(folder)
                .Versions);
        Assert.True(installed.Isolated);
        Assert.Equal(result.VersionDirectory, installed.GameDirectory);
        Assert.Equal(IsolationStore.On, context.IsolationStore.Get(folder.Id, VersionId));
    }

    [Fact]
    public async Task Modded_default_keeps_a_new_vanilla_instance_shared()
    {
        var responses = CreateResponses();
        using var context = new Context(responses);

        var result = await context.Installer.InstallAsync(
            context.FolderService.CurrentPath,
            VersionId,
            MirrorMode.Official,
            progress: null,
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        var folder = context.FolderService.GetSelectedFolder();
        Assert.NotNull(folder);
        var installed = Assert.Single(
            new VersionScanner(context.IsolationStore)
                .Scan(folder)
                .Versions);
        Assert.False(installed.Isolated);
        Assert.Equal(IsolationStore.Off, context.IsolationStore.Get(folder.Id, VersionId));
    }

    [Fact]
    public async Task Refuses_to_overwrite_a_different_existing_version_json()
    {
        var responses = CreateResponses();
        using var context = new Context(responses);

        var versionDirectory = Path.Combine(
            context.FolderService.CurrentPath,
            "versions",
            VersionId);
        Directory.CreateDirectory(versionDirectory);
        var existingJson = Path.Combine(versionDirectory, VersionId + ".json");
        await File.WriteAllTextAsync(
            existingJson,
            "{\"id\":\"custom\",\"mainClass\":\"custom.Main\"}",
            new UTF8Encoding(false),
            TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<InstallException>(() =>
            context.Installer.InstallAsync(
                context.FolderService.CurrentPath,
                VersionId,
                MirrorMode.Official,
                progress: null,
                TestContext.Current.CancellationToken));

        Assert.Contains("避免覆盖", error.Message);
        Assert.Equal(
            "{\"id\":\"custom\",\"mainClass\":\"custom.Main\"}",
            await File.ReadAllTextAsync(existingJson, TestContext.Current.CancellationToken));
    }

    private static Dictionary<string, byte[]> CreateResponses()
    {
        var clientBytes = Encoding.UTF8.GetBytes("CLIENT");
        var libraryBytes = Encoding.UTF8.GetBytes("LIB");
        var clientSha1 = Sha1(clientBytes);
        var librarySha1 = Sha1(libraryBytes);

        var clientUrl =
            $"https://piston-data.mojang.com/v1/objects/{clientSha1}/client.jar";
        var libraryUrl =
            "https://libraries.minecraft.net/com/example/lib/1.0/lib-1.0.jar";
        var versionJsonUrl =
            "https://piston-meta.mojang.com/v1/packages/test/1.0-test.json";

        var versionJson = $$"""
            {
              "id": "{{VersionId}}",
              "type": "release",
              "mainClass": "net.minecraft.client.main.Main",
              "downloads": {
                "client": {
                  "url": "{{clientUrl}}",
                  "sha1": "{{clientSha1}}",
                  "size": {{clientBytes.Length}}
                }
              },
              "libraries": [
                {
                  "name": "com.example:lib:1.0",
                  "downloads": {
                    "artifact": {
                      "path": "com/example/lib/1.0/lib-1.0.jar",
                      "url": "{{libraryUrl}}",
                      "sha1": "{{librarySha1}}",
                      "size": {{libraryBytes.Length}}
                    }
                  }
                }
              ]
            }
            """;
        var versionJsonBytes = Encoding.UTF8.GetBytes(versionJson);
        var versionJsonSha1 = Sha1(versionJsonBytes);

        var manifest = $$"""
            {
              "latest": { "release": "{{VersionId}}", "snapshot": "{{VersionId}}" },
              "versions": [
                {
                  "id": "{{VersionId}}",
                  "type": "release",
                  "url": "{{versionJsonUrl}}",
                  "sha1": "{{versionJsonSha1}}",
                  "releaseTime": "2026-01-01T00:00:00Z"
                }
              ]
            }
            """;

        return new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            [VersionManifestClient.ManifestUrl] = Encoding.UTF8.GetBytes(manifest),
            [versionJsonUrl] = versionJsonBytes,
            [clientUrl] = clientBytes,
            [libraryUrl] = libraryBytes,
        };
    }

    private static string Sha1(byte[] bytes) =>
        Convert.ToHexString(SHA1.HashData(bytes));

    private sealed class Context : IDisposable
    {
        private readonly HttpClient _client;

        public Context(
            IReadOnlyDictionary<string, byte[]> responses,
            string isolationMode = IsolationPolicy.Modded)
        {
            Temp = new TempDirectory();
            var paths = new BlPaths(Path.Combine(Temp.Path, "bl"));
            paths.EnsureCreated();

            var configService = new ConfigService(paths);
            var settingsService = new GlobalSettingsService(configService);
            settingsService.Save(new GlobalSettings { IsolationMode = isolationMode });

            var launcherDirectory = Path.Combine(Temp.Path, "launcher");
            Directory.CreateDirectory(launcherDirectory);

            FolderService = new GameFolderService(
                paths,
                configService,
                launcherDirectory);
            IsolationStore = new IsolationStore(paths.IsolationFile);
            var scanner = new VersionScanner(IsolationStore);
            var planner = new RepairPlanner(FolderService, scanner, configService);

            _client = new HttpClient(new StubHandler(responses));
            var downloader = new Downloader(
                _client,
                maxConcurrency: 2,
                new DownloaderOptions
                {
                    MaxAttempts = 2,
                    BaseRetryDelay = TimeSpan.Zero,
                    AttemptTimeout = TimeSpan.FromSeconds(10),
                });
            var repairService = new RepairService(planner, downloader);

            Installer = new VanillaInstallService(
                FolderService,
                new VersionManifestClient(_client),
                planner,
                repairService,
                downloader,
                IsolationStore,
                settingsService);
        }

        public TempDirectory Temp { get; }

        public GameFolderService FolderService { get; }

        public IsolationStore IsolationStore { get; }

        public VanillaInstallService Installer { get; }

        public void Dispose()
        {
            _client.Dispose();
            Temp.Dispose();
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly IReadOnlyDictionary<string, byte[]> _responses;

        public StubHandler(IReadOnlyDictionary<string, byte[]> responses)
        {
            _responses = responses;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.AbsoluteUri ?? string.Empty;
            if (_responses.TryGetValue(url, out var bytes))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(bytes),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("missing"),
            });
        }
    }
}

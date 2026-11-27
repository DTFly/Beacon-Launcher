using System.Net;
using System.Text;
using System.Text.Json;
using Beacon.Core.Files;
using Beacon.Core.Install;

namespace Beacon.Core.Tests;

public sealed class MojangVersionServiceTests
{
    [Fact]
    public async Task Missing_manifest_size_does_not_break_version_json_download()
    {
        using var temp = new TempDirectory();
        var versionJson = """{"id":"26.3","type":"release"}""";
        using var http = new HttpClient(new StubHandler(
            """
            {
              "versions": [
                {
                  "id": "26.3",
                  "type": "release",
                  "url": "https://piston-meta.mojang.com/v1/packages/hash/26.3.json",
                  "releaseTime": "2026-09-15T11:23:02+00:00"
                }
              ]
            }
            """,
            versionJson));
        var downloader = new Downloader(http);
        var metadata = new MetadataClient(http, downloader, temp.Path);
        var service = new MojangVersionService(metadata);

        var versions = await service.GetVersionsAsync(
            includeSnapshots: false,
            MirrorMode.Official,
            TestContext.Current.CancellationToken);
        var version = Assert.Single(versions);
        Assert.Null(version.Size);

        var json = await service.GetVersionJsonAsync(
            version,
            MirrorMode.Official,
            TestContext.Current.CancellationToken);

        Assert.Equal("26.3", json["id"]?.GetValue<string>());
    }

    [Fact]
    public void ParseVersions_keeps_missing_manifest_size_as_unknown()
    {
        using var document = JsonDocument.Parse(
            """
            {
              "versions": [
                {
                  "id": "26.3",
                  "type": "release",
                  "url": "https://piston-meta.mojang.com/v1/packages/hash/26.3.json",
                  "sha1": "9f67e10ed013deeaad20ac3c800652765d493408",
                  "releaseTime": "2026-09-15T11:23:02+00:00"
                },
                {
                  "id": "1.21.9",
                  "type": "release",
                  "url": "https://piston-meta.mojang.com/v1/packages/hash/1.21.9.json",
                  "sha1": "0000000000000000000000000000000000000000",
                  "size": 12345
                },
                {
                  "id": "26.4-snapshot",
                  "type": "snapshot",
                  "url": "https://piston-meta.mojang.com/v1/packages/hash/snapshot.json"
                }
              ]
            }
            """);

        var versions = MojangVersionService.ParseVersions(
            document.RootElement,
            includeSnapshots: false);

        Assert.Equal(2, versions.Count);
        Assert.Equal("26.3", versions[0].Id);
        Assert.Null(versions[0].Size);
        Assert.Equal(12345, versions[1].Size);
    }

    [Theory]
    [InlineData("1.21.8", "release", "2025-07-17T12:00:00+00:00", MinecraftVersionKind.Release)]
    [InlineData("25w21a", "snapshot", "2025-05-20T12:00:00+00:00", MinecraftVersionKind.Snapshot)]
    [InlineData("1.RV-Pre1", "snapshot", "2016-03-31T16:18:53+00:00", MinecraftVersionKind.AprilFools)]
    [InlineData("b1.7.3", "old_beta", "2011-07-08T12:00:00+00:00", MinecraftVersionKind.OldBeta)]
    [InlineData("a1.2.6", "old_alpha", "2010-12-03T12:00:00+00:00", MinecraftVersionKind.OldAlpha)]
    [InlineData("custom", "unknown", "2026-01-01T00:00:00+00:00", MinecraftVersionKind.Unknown)]
    public void Kind_classifies_manifest_versions(
        string id,
        string type,
        string releaseTime,
        MinecraftVersionKind expected)
    {
        var version = new MinecraftVersionInfo(
            id,
            type,
            "https://example.invalid/version.json",
            Sha1: null,
            Size: null,
            DateTimeOffset.Parse(releaseTime));

        Assert.Equal(expected, version.Kind);
    }

    private sealed class StubHandler(string manifestJson, string versionJson) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            var body = path.EndsWith("version_manifest_v2.json", StringComparison.Ordinal)
                ? manifestJson
                : versionJson;

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(response);
        }
    }
}

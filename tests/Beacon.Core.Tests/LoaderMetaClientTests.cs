using System.Net;
using System.Text;
using Beacon.Core.Install;
using Beacon.Core.Versions;

namespace Beacon.Core.Tests;

public sealed class LoaderMetaClientTests
{
    [Fact]
    public async Task Reads_fabric_loader_versions_and_stable_flags()
    {
        var client = CreateClient(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["https://meta.fabricmc.net/v2/versions/loader/1.21.1"] = """
                [
                  { "loader": { "version": "0.20.1", "stable": true } },
                  { "loader": { "version": "0.20.0-beta.9", "stable": false } }
                ]
                """,
        });

        var versions = await client.GetLoaderVersionsAsync(
            LoaderKind.Fabric,
            "1.21.1",
            TestContext.Current.CancellationToken);

        Assert.Equal(2, versions.Count);
        Assert.Equal("0.20.1", versions[0].Version);
        Assert.True(versions[0].Stable);
        Assert.False(versions[1].Stable);
    }

    [Fact]
    public async Task Reads_quilt_versions_and_infers_beta_stability()
    {
        var client = CreateClient(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["https://meta.quiltmc.org/v3/versions/loader/26.3"] = """
                [
                  { "loader": { "version": "0.20.0-beta.9" } },
                  { "loader": { "version": "0.19.5" } }
                ]
                """,
        });

        var versions = await client.GetLoaderVersionsAsync(
            LoaderKind.Quilt,
            "26.3",
            TestContext.Current.CancellationToken);

        Assert.Equal(2, versions.Count);
        Assert.False(versions[0].Stable);
        Assert.True(versions[1].Stable);
    }

    [Fact]
    public async Task Fetches_a_profile_and_validates_required_fields()
    {
        const string profileUrl =
            "https://meta.fabricmc.net/v2/versions/loader/26.3/0.20.1/profile/json";
        var client = CreateClient(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [profileUrl] = """
                { "id": "fabric-loader-0.20.1-26.3", "inheritsFrom": "26.3" }
                """,
        });

        var json = await client.GetProfileJsonAsync(
            LoaderKind.Fabric,
            "26.3",
            "0.20.1",
            TestContext.Current.CancellationToken);

        Assert.Contains("fabric-loader-0.20.1-26.3", json);
    }

    [Fact]
    public async Task Rejects_a_profile_without_inherits_from()
    {
        var client = CreateClient(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["https://meta.fabricmc.net/v2/versions/loader/26.3/0.20.1/profile/json"] =
                """{ "id": "broken" }""",
        });

        var error = await Assert.ThrowsAsync<InstallException>(() =>
            client.GetProfileJsonAsync(
                LoaderKind.Fabric,
                "26.3",
                "0.20.1",
                TestContext.Current.CancellationToken));

        Assert.Contains("id/inheritsFrom", error.Message);
    }

    private static LoaderMetaClient CreateClient(IReadOnlyDictionary<string, string> responses) =>
        new(new HttpClient(new StubHandler(responses)));

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly IReadOnlyDictionary<string, string> _responses;

        public StubHandler(IReadOnlyDictionary<string, string> responses)
        {
            _responses = responses;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.AbsoluteUri ?? string.Empty;
            if (_responses.TryGetValue(url, out var body))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}

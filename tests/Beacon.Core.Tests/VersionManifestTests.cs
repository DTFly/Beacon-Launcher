using Beacon.Core.Install;

namespace Beacon.Core.Tests;

public sealed class VersionManifestTests
{
    private const string Sample = """
        {
          "latest": { "release": "1.21.1", "snapshot": "24w40a" },
          "versions": [
            {
              "id": "1.21.1",
              "type": "release",
              "url": "https://piston-meta.mojang.com/v1/packages/aaa/1.21.1.json",
              "sha1": "0123456789abcdef0123456789abcdef01234567",
              "releaseTime": "2024-08-08T14:05:00+00:00"
            },
            {
              "id": "24w40a",
              "type": "snapshot",
              "url": "https://piston-meta.mojang.com/v1/packages/bbb/24w40a.json",
              "sha1": "89abcdef0123456789abcdef0123456789abcdef",
              "releaseTime": "2024-10-02T10:00:00Z"
            },
            { "id": "missing-url", "type": "release" },
            { "id": "empty-url", "url": "" }
          ]
        }
        """;

    [Fact]
    public void Parses_versions_and_latest_ids()
    {
        var manifest = VersionManifest.Parse(Sample);

        Assert.Equal("1.21.1", manifest.LatestRelease);
        Assert.Equal("24w40a", manifest.LatestSnapshot);
        Assert.Equal(2, manifest.Versions.Count);

        var release = manifest.Find("1.21.1");
        Assert.NotNull(release);
        Assert.Equal("release", release.Type);
        Assert.Equal(
            "https://piston-meta.mojang.com/v1/packages/aaa/1.21.1.json",
            release.Url);
        Assert.Equal("0123456789abcdef0123456789abcdef01234567", release.Sha1);
        Assert.NotNull(release.ReleaseTime);

        Assert.Equal("24w40a", manifest.Find("24W40A")?.Id);
        Assert.Null(manifest.Find("1.0"));
    }

    [Fact]
    public void Rejects_a_non_object_root()
    {
        Assert.Throws<InstallException>(() => VersionManifest.Parse("[]"));
    }

    [Fact]
    public void Rejects_invalid_json()
    {
        Assert.Throws<InstallException>(() => VersionManifest.Parse("{"));
    }
}

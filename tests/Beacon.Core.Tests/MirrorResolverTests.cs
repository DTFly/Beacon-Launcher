using Beacon.Core.Files;

namespace Beacon.Core.Tests;

public sealed class MirrorResolverTests
{
    [Fact]
    public void Auto_prefers_bmclapi_for_libraries_and_keeps_official_as_fallback()
    {
        var candidates = MirrorResolver.GetCandidates(
            "https://libraries.minecraft.net/com/example/lib/1.0/lib-1.0.jar",
            MirrorMode.Auto);

        Assert.Equal(2, candidates.Count);
        Assert.Equal(
            "https://bmclapi2.bangbang93.com/maven/com/example/lib/1.0/lib-1.0.jar",
            candidates[0].AbsoluteUri);
        Assert.Equal(
            "https://libraries.minecraft.net/com/example/lib/1.0/lib-1.0.jar",
            candidates[1].AbsoluteUri);
    }

    [Fact]
    public void Auto_maps_asset_objects_to_the_bmclapi_assets_prefix()
    {
        var candidates = MirrorResolver.GetCandidates(
            "https://resources.download.minecraft.net/ab/abcdef",
            MirrorMode.Auto);

        Assert.Equal(
            "https://bmclapi2.bangbang93.com/assets/ab/abcdef",
            candidates[0].AbsoluteUri);
    }

    [Fact]
    public void Auto_keeps_the_path_for_piston_meta_files()
    {
        var candidates = MirrorResolver.GetCandidates(
            "https://piston-meta.mojang.com/v1/packages/hash/30.json",
            MirrorMode.Auto);

        Assert.Equal(
            "https://bmclapi2.bangbang93.com/v1/packages/hash/30.json",
            candidates[0].AbsoluteUri);
    }

    [Fact]
    public void Official_mode_never_rewrites_the_url()
    {
        var candidates = MirrorResolver.GetCandidates(
            "https://libraries.minecraft.net/com/example/lib/1.0/lib-1.0.jar",
            MirrorMode.Official);

        var single = Assert.Single(candidates);
        Assert.Equal("libraries.minecraft.net", single.Host);
    }

    [Fact]
    public void Bmclapi_mode_only_uses_the_original_when_no_mirror_exists()
    {
        var candidates = MirrorResolver.GetCandidates(
            "https://files.minecraftforge.net/maven/net/minecraftforge/forge/1.20.1-47.4.13/forge-1.20.1-47.4.13-installer.jar",
            MirrorMode.Bmclapi);

        var single = Assert.Single(candidates);
        Assert.Equal("files.minecraftforge.net", single.Host);
    }

    [Fact]
    public void Auto_maps_piston_data_objects_through_bmclapi()
    {
        var candidates = MirrorResolver.GetCandidates(
            "https://piston-data.mojang.com/v1/objects/hash/client.jar",
            MirrorMode.Auto);

        Assert.Equal(2, candidates.Count);
        Assert.Equal(
            "https://bmclapi2.bangbang93.com/v1/objects/hash/client.jar",
            candidates[0].AbsoluteUri);
        Assert.Equal(
            "https://piston-data.mojang.com/v1/objects/hash/client.jar",
            candidates[1].AbsoluteUri);
    }

    [Fact]
    public void Auto_maps_forge_and_neoforge_maven_urls_through_bmclapi_maven()
    {
        var forge = MirrorResolver.GetCandidates(
            "https://maven.minecraftforge.net/net/minecraftforge/fmlloader/1.20.1-47.4.13/fmlloader-1.20.1-47.4.13.jar",
            MirrorMode.Auto);
        var neoforge = MirrorResolver.GetCandidates(
            "https://maven.neoforged.net/releases/net/neoforged/fancymodloader/loader/4.0.43/loader-4.0.43.jar",
            MirrorMode.Auto);
        var fabric = MirrorResolver.GetCandidates(
            "https://maven.fabricmc.net/net/fabricmc/fabric-loader/0.20.0/fabric-loader-0.20.0.jar",
            MirrorMode.Auto);

        Assert.Equal(
            "https://bmclapi2.bangbang93.com/maven/net/minecraftforge/fmlloader/1.20.1-47.4.13/fmlloader-1.20.1-47.4.13.jar",
            forge[0].AbsoluteUri);
        Assert.Equal(
            "https://bmclapi2.bangbang93.com/maven/net/neoforged/fancymodloader/loader/4.0.43/loader-4.0.43.jar",
            neoforge[0].AbsoluteUri);
        Assert.Equal(
            "https://bmclapi2.bangbang93.com/maven/net/fabricmc/fabric-loader/0.20.0/fabric-loader-0.20.0.jar",
            fabric[0].AbsoluteUri);
    }

    [Fact]
    public void Auto_keeps_unmapped_maven_urls_unchanged()
    {
        var candidates = MirrorResolver.GetCandidates(
            "https://maven.quiltmc.org/repository/release/org/quiltmc/quilt-loader/0.27.0/quilt-loader-0.27.0.jar",
            MirrorMode.Auto);

        var single = Assert.Single(candidates);
        Assert.Equal("maven.quiltmc.org", single.Host);
    }

    [Fact]
    public void Redirects_from_bmclapi_may_follow_its_bmclapi_mirror_chain()
    {
        var origin = new Uri(
            "https://bmclapi2.bangbang93.com/maven/net/neoforged/neoforge/21.1.209/neoforge-21.1.209-installer.jar");
        var first = new Uri(
            "https://mirrors.cernet.edu.cn/bmclapi/net/neoforged/neoforge/21.1.209/neoforge-21.1.209-installer.jar");
        var second = new Uri(
            "https://mirror.nyist.edu.cn/bmclapi/net/neoforged/neoforge/21.1.209/neoforge-21.1.209-installer.jar");

        var signed = new Uri(
            "https://bmclapi2.sakura.sld.tw/download/hash?name=file.zip&s=signature&e=expiry");

        Assert.Same(first, MirrorResolver.ValidateRedirect(origin, first));
        Assert.Same(second, MirrorResolver.ValidateRedirect(origin, second));
        Assert.Same(signed, MirrorResolver.ValidateRedirect(origin, signed));
    }

    [Theory]
    [InlineData("bmcl-eo.moiu.cn")]
    [InlineData("bmcl-cn.moiu.cn")]
    public void Redirects_from_bmclapi_may_follow_its_cdn_nodes(string host)
    {
        var origin = new Uri("https://bmclapi2.bangbang93.com/v1/packages/hash/26.3.json");
        var redirected = new Uri($"https://{host}/v1/packages/hash/26.3.json");

        Assert.Same(redirected, MirrorResolver.ValidateRedirect(origin, redirected));
    }

    [Fact]
    public void Redirects_from_other_hosts_still_require_the_allowlist()
    {
        var origin = new Uri("https://libraries.minecraft.net/file.jar");
        var redirected = new Uri("https://example.invalid/file.jar");

        var error = Assert.Throws<DownloadFailedException>(() =>
            MirrorResolver.ValidateRedirect(origin, redirected));

        Assert.Contains("白名单", error.Message);
    }

    [Fact]
    public void Bmclapi_redirects_must_stay_on_the_bmclapi_path()
    {
        var origin = new Uri("https://bmclapi2.bangbang93.com/maven/file.jar");
        var redirected = new Uri("https://example.invalid/file.jar");

        Assert.Throws<DownloadFailedException>(() =>
            MirrorResolver.ValidateRedirect(origin, redirected));
    }

    [Fact]
    public void Unknown_hosts_are_rejected()
    {
        var error = Assert.Throws<DownloadFailedException>(() =>
            MirrorResolver.GetCandidates(
                "https://example.invalid/file.jar",
                MirrorMode.Auto));

        Assert.Contains("白名单", error.Message);
    }

    [Fact]
    public void Non_https_urls_are_rejected()
    {
        var error = Assert.Throws<DownloadFailedException>(() =>
            MirrorResolver.GetCandidates(
                "http://libraries.minecraft.net/file.jar",
                MirrorMode.Auto));

        Assert.Contains("HTTPS", error.Message);
    }

    [Theory]
    [InlineData("auto", MirrorMode.Auto)]
    [InlineData("official", MirrorMode.Official)]
    [InlineData("bmclapi", MirrorMode.Bmclapi)]
    [InlineData("BMCL", MirrorMode.Bmclapi)]
    [InlineData("nonsense", MirrorMode.Auto)]
    [InlineData(null, MirrorMode.Auto)]
    public void Parse_normalizes_mirror_names(string? value, MirrorMode expected)
    {
        Assert.Equal(expected, MirrorResolver.Parse(value));
    }
}

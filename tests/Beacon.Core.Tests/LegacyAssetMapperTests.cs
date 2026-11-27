using System.Security.Cryptography;
using System.Text;
using Beacon.Core.Files;

namespace Beacon.Core.Tests;

public sealed class LegacyAssetMapperTests
{
    [Fact]
    public void ReadLayout_leaves_modern_index_unmapped()
    {
        using var temp = new TempDirectory();
        var assets = Path.Combine(temp.Path, "assets");
        Directory.CreateDirectory(Path.Combine(assets, "indexes"));
        var indexPath = Path.Combine(assets, "indexes", "17.json");
        File.WriteAllText(indexPath, """{"objects":{}}""", new UTF8Encoding(false));

        var layout = LegacyAssetMapper.ReadLayout(
            indexPath,
            assets,
            Path.Combine(temp.Path, "game"),
            "17");

        Assert.False(layout.RequiresMapping);
        Assert.Null(layout.VirtualDirectory);
        Assert.Null(layout.ResourcesDirectory);
        Assert.Empty(layout.Entries);
    }

    [Fact]
    public void Materialize_copies_virtual_assets_and_skips_existing_files()
    {
        using var temp = new TempDirectory();
        var assets = Path.Combine(temp.Path, "assets");
        var indexes = Path.Combine(assets, "indexes");
        Directory.CreateDirectory(indexes);
        var (langHash, langSize) = WriteObject(assets, "lang-content");
        var (iconHash, iconSize) = WriteObject(assets, "icon-content");

        var indexPath = Path.Combine(indexes, "legacy.json");
        File.WriteAllText(
            indexPath,
            $$"""
            {
              "virtual": true,
              "objects": {
                "lang/en_US.lang": { "hash": "{{langHash}}", "size": {{langSize}} },
                "icons/icon.png": { "hash": "{{iconHash}}", "size": {{iconSize}} }
              }
            }
            """,
            new UTF8Encoding(false));

        var layout = LegacyAssetMapper.ReadLayout(
            indexPath,
            assets,
            Path.Combine(temp.Path, "game"),
            "legacy");

        Assert.True(layout.RequiresMapping);
        Assert.NotNull(layout.VirtualDirectory);
        Assert.Null(layout.ResourcesDirectory);
        Assert.Equal(2, layout.Entries.Count);

        var first = LegacyAssetMapper.Materialize(layout, TestContext.Current.CancellationToken);
        Assert.True(first.Succeeded);
        Assert.Equal(2, first.Copied);
        Assert.Equal(0, first.Existing);
        Assert.Equal(
            "lang-content",
            File.ReadAllText(Path.Combine(layout.VirtualDirectory!, "lang", "en_US.lang")));
        Assert.Equal(
            "icon-content",
            File.ReadAllText(Path.Combine(layout.VirtualDirectory!, "icons", "icon.png")));

        var second = LegacyAssetMapper.Materialize(layout, TestContext.Current.CancellationToken);
        Assert.True(second.Succeeded);
        Assert.Equal(0, second.Copied);
        Assert.Equal(2, second.Existing);
    }

    [Fact]
    public void Materialize_copies_map_to_resources_into_the_game_directory()
    {
        using var temp = new TempDirectory();
        var assets = Path.Combine(temp.Path, "assets");
        var indexes = Path.Combine(assets, "indexes");
        Directory.CreateDirectory(indexes);
        var (hash, size) = WriteObject(assets, "sound-data");
        var game = Path.Combine(temp.Path, "game");

        var indexPath = Path.Combine(indexes, "pre-1.6.json");
        File.WriteAllText(
            indexPath,
            $$"""
            {
              "map_to_resources": true,
              "objects": {
                "sound/click.ogg": { "hash": "{{hash}}", "size": {{size}} }
              }
            }
            """,
            new UTF8Encoding(false));

        var layout = LegacyAssetMapper.ReadLayout(indexPath, assets, game, "pre-1.6");

        Assert.True(layout.RequiresMapping);
        Assert.Null(layout.VirtualDirectory);
        Assert.Equal(Path.Combine(game, "resources"), layout.ResourcesDirectory);

        var result = LegacyAssetMapper.Materialize(layout, TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded);
        Assert.Equal(1, result.Copied);
        Assert.Equal(
            "sound-data",
            File.ReadAllText(Path.Combine(game, "resources", "sound", "click.ogg")));
    }

    [Fact]
    public void Materialize_skips_asset_names_that_escape_the_target_directory()
    {
        using var temp = new TempDirectory();
        var assets = Path.Combine(temp.Path, "assets");
        var indexes = Path.Combine(assets, "indexes");
        Directory.CreateDirectory(indexes);
        var (hash, size) = WriteObject(assets, "outside");

        var indexPath = Path.Combine(indexes, "legacy.json");
        File.WriteAllText(
            indexPath,
            $$"""
            {
              "virtual": true,
              "objects": {
                "../outside.txt": { "hash": "{{hash}}", "size": {{size}} }
              }
            }
            """,
            new UTF8Encoding(false));

        var layout = LegacyAssetMapper.ReadLayout(
            indexPath,
            assets,
            Path.Combine(temp.Path, "game"),
            "legacy");

        var result = LegacyAssetMapper.Materialize(layout, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.Copied);
        Assert.False(File.Exists(Path.Combine(assets, "virtual", "outside.txt")));
        Assert.Contains(result.Warnings, warning => warning.Contains("无效"));
    }

    [Fact]
    public void Materialize_reports_missing_source_objects()
    {
        using var temp = new TempDirectory();
        var assets = Path.Combine(temp.Path, "assets");
        var indexes = Path.Combine(assets, "indexes");
        Directory.CreateDirectory(indexes);

        var indexPath = Path.Combine(indexes, "legacy.json");
        File.WriteAllText(
            indexPath,
            """
            {
              "virtual": true,
              "objects": {
                "missing.txt": {
                  "hash": "0000000000000000000000000000000000000000",
                  "size": 1
                }
              }
            }
            """,
            new UTF8Encoding(false));

        var layout = LegacyAssetMapper.ReadLayout(
            indexPath,
            assets,
            Path.Combine(temp.Path, "game"),
            "legacy");

        var result = LegacyAssetMapper.Materialize(layout, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.MissingSources);
        Assert.False(result.Succeeded);
        Assert.Contains(result.Warnings, warning => warning.Contains("不存在"));
    }

    [Fact]
    public void Materialize_repairs_same_size_corrupted_virtual_files_when_verifying()
    {
        using var temp = new TempDirectory();
        var assets = Path.Combine(temp.Path, "assets");
        var indexes = Path.Combine(assets, "indexes");
        Directory.CreateDirectory(indexes);
        var (hash, size) = WriteObject(assets, "good");

        var indexPath = Path.Combine(indexes, "legacy.json");
        File.WriteAllText(
            indexPath,
            $$"""
            {
              "virtual": true,
              "objects": {
                "lang/en_US.lang": { "hash": "{{hash}}", "size": {{size}} }
              }
            }
            """,
            new UTF8Encoding(false));

        var layout = LegacyAssetMapper.ReadLayout(
            indexPath,
            assets,
            Path.Combine(temp.Path, "game"),
            "legacy");
        var destination = Path.Combine(layout.VirtualDirectory!, "lang", "en_US.lang");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllText(destination, "bad!", new UTF8Encoding(false));

        var result = LegacyAssetMapper.Materialize(
            layout,
            TestContext.Current.CancellationToken,
            verifyExistingContent: true);

        Assert.Equal(1, result.Copied);
        Assert.Equal("good", File.ReadAllText(destination));
    }

    private static (string Hash, long Size) WriteObject(string assets, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        var hash = Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant();
        var path = Path.Combine(assets, "objects", hash[..2], hash);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return (hash, bytes.Length);
    }
}

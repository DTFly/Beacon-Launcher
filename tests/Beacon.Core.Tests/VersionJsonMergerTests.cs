using System.Text.Json.Nodes;
using Beacon.Core.Install;

namespace Beacon.Core.Tests;

public sealed class VersionJsonMergerTests
{
    [Fact]
    public void Merge_produces_standalone_json_and_replaces_library_version()
    {
        var vanilla = Parse("""
        {
          "id": "1.20.1",
          "mainClass": "net.minecraft.client.main.Main",
          "assets": "5",
          "assetIndex": { "id": "5", "url": "https://example.test/5.json" },
          "downloads": {
            "client": {
              "url": "https://example.test/client.jar",
              "sha1": "0123456789abcdef0123456789abcdef01234567",
              "size": 10
            }
          },
          "javaVersion": { "majorVersion": 17 },
          "libraries": [
            {
              "name": "org.ow2.asm:asm:9.6",
              "downloads": { "artifact": { "path": "org/ow2/asm/asm/9.6/asm-9.6.jar" } }
            },
            { "name": "example:keep:1.0" }
          ],
          "arguments": {
            "game": [ "--username", "${auth_player_name}" ],
            "jvm": [ "-Dvanilla=1" ]
          }
        }
        """);

        var loader = Parse("""
        {
          "id": "fabric-loader-0.16.0-1.20.1",
          "inheritsFrom": "1.20.1",
          "mainClass": "net.fabricmc.loader.impl.launch.knot.KnotClient",
          "libraries": [
            {
              "name": "org.ow2.asm:asm:9.7",
              "downloads": { "artifact": { "path": "org/ow2/asm/asm/9.7/asm-9.7.jar" } }
            },
            { "name": "net.fabricmc:fabric-loader:0.16.0" }
          ],
          "arguments": {
            "game": [],
            "jvm": [ "-DFabricMcEmu= net.minecraft.client.main.Main " ]
          },
          "downloads": {
            "client": { "url": "https://example.test/should-not-win.jar" }
          }
        }
        """);

        var merged = VersionJsonMerger.Merge(vanilla, loader, "1.20.1-Fabric", "1.20.1");

        Assert.Equal("1.20.1-Fabric", merged["id"]!.GetValue<string>());
        Assert.Equal("1.20.1", merged["clientVersion"]!.GetValue<string>());
        Assert.Null(merged["inheritsFrom"]);
        Assert.Null(merged["jar"]);
        Assert.Null(merged["patches"]);
        Assert.Equal(
            "net.fabricmc.loader.impl.launch.knot.KnotClient",
            merged["mainClass"]!.GetValue<string>());

        var libraries = merged["libraries"]!.AsArray();
        Assert.Equal(3, libraries.Count);
        Assert.DoesNotContain(
            libraries,
            item => item?["name"]?.GetValue<string>() == "org.ow2.asm:asm:9.6");
        Assert.Contains(
            libraries,
            item => item?["name"]?.GetValue<string>() == "org.ow2.asm:asm:9.7");
        Assert.Contains(
            libraries,
            item => item?["name"]?.GetValue<string>() == "example:keep:1.0");
        Assert.Contains(
            libraries,
            item => item?["name"]?.GetValue<string>() == "net.fabricmc:fabric-loader:0.16.0");

        var gameArguments = merged["arguments"]!["game"]!.AsArray()
            .Select(item => item!.GetValue<string>())
            .ToList();
        Assert.Contains("--username", gameArguments);
        Assert.Contains("${auth_player_name}", gameArguments);

        var jvmArguments = merged["arguments"]!["jvm"]!.AsArray()
            .Select(item => item!.GetValue<string>())
            .ToList();
        Assert.Contains("-Dvanilla=1", jvmArguments);
        Assert.Contains("-DFabricMcEmu= net.minecraft.client.main.Main ", jvmArguments);

        Assert.Equal(
            "https://example.test/client.jar",
            merged["downloads"]!["client"]!["url"]!.GetValue<string>());
        Assert.Equal("5", merged["assetIndex"]!["id"]!.GetValue<string>());
    }

    [Fact]
    public void Merge_uses_legacy_minecraft_arguments_from_loader()
    {
        var vanilla = Parse("""
        {
          "id": "1.12.2",
          "mainClass": "net.minecraft.client.main.Main",
          "minecraftArguments": "--username ${auth_player_name}",
          "libraries": []
        }
        """);

        var loader = Parse("""
        {
          "id": "1.12.2-forge-14.23.5.2860",
          "inheritsFrom": "1.12.2",
          "mainClass": "net.minecraft.launchwrapper.Launch",
          "minecraftArguments": "--username ${auth_player_name} --tweakClass net.minecraftforge.fml.common.launcher.FMLTweaker",
          "libraries": [
            { "name": "net.minecraftforge:forge:1.12.2-14.23.5.2860" }
          ]
        }
        """);

        var merged = VersionJsonMerger.Merge(vanilla, loader, "1.12.2-Forge", "1.12.2");

        Assert.Null(merged["arguments"]);
        Assert.Equal(
            "--username ${auth_player_name} --tweakClass net.minecraftforge.fml.common.launcher.FMLTweaker",
            merged["minecraftArguments"]!.GetValue<string>());
        Assert.Equal("net.minecraft.launchwrapper.Launch", merged["mainClass"]!.GetValue<string>());
        Assert.Null(merged["inheritsFrom"]);
    }

    [Fact]
    public void Merge_without_loader_keeps_only_one_version_identity()
    {
        var vanilla = Parse("""
        {
          "id": "1.21.1",
          "mainClass": "net.minecraft.client.main.Main",
          "inheritsFrom": "parent",
          "jar": "parent",
          "libraries": []
        }
        """);

        var merged = VersionJsonMerger.Merge(vanilla, null, "My Instance", "1.21.1");

        Assert.Equal("My Instance", merged["id"]!.GetValue<string>());
        Assert.Equal("1.21.1", merged["clientVersion"]!.GetValue<string>());
        Assert.Null(merged["inheritsFrom"]);
        Assert.Null(merged["jar"]);
    }

    [Theory]
    [InlineData("21.1.209", "1.21.1")]
    [InlineData("21.4.123", "1.21.4")]
    [InlineData("21.0.167", "1.21")]
    [InlineData("20.4.237", "1.20.4")]
    [InlineData("20.2.88", "1.20.2")]
    [InlineData("20.6.119", "1.20.6")]
    [InlineData("26.1.266", "26.1")]
    [InlineData("26.1.0.0-alpha.1+snapshot-1", "26.1")]
    public void NeoForge_version_maps_to_minecraft_version(
        string neoForgeVersion,
        string expectedMinecraftVersion)
    {
        Assert.Equal(
            expectedMinecraftVersion,
            LoaderCatalog.GetNeoForgeMinecraftVersion(neoForgeVersion));
    }

    private static JsonObject Parse(string json) =>
        JsonNode.Parse(json) as JsonObject
        ?? throw new InvalidOperationException("JSON root must be an object.");
}

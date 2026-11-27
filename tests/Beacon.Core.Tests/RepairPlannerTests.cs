using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Beacon.Core.Configuration;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Tests;

public sealed class RepairPlannerTests
{
    [Fact]
    public void BuildAssetItems_dedupes_hashes_and_rejects_invalid_entries()
    {
        using var temp = new TempDirectory();
        var assets = Path.Combine(temp.Path, "assets");
        var indexes = Path.Combine(assets, "indexes");
        Directory.CreateDirectory(indexes);
        var indexPath = Path.Combine(indexes, "1.json");

        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes("asset")))
            .ToLowerInvariant();
        File.WriteAllText(
            indexPath,
            $$"""
            {
              "objects": {
                "minecraft/a.txt": { "hash": "{{hash}}", "size": 5 },
                "minecraft/b.txt": { "hash": "{{hash}}", "size": 5 },
                "minecraft/evil.txt": { "hash": "../escape", "size": 1 }
              }
            }
            """,
            new UTF8Encoding(false));

        var plan = new RepairPlan(
            FolderId: "current",
            FolderName: "当前文件夹",
            FolderPath: temp.Path,
            GameDirectory: temp.Path,
            VersionName: "Test",
            AssetsDirectory: assets,
            LibrariesDirectory: Path.Combine(temp.Path, "libraries"),
            DefaultMirror: MirrorMode.Official,
            AssetIndex: new AssetIndexInfo("1", indexPath, null, null, null),
            AssetIndexItem: null,
            Items: [],
            Issues: [],
            Warnings: []);

        var planner = CreatePlanner(temp);
        var assetPlan = planner.BuildAssetItems(plan);

        var item = Assert.Single(assetPlan.Items);
        Assert.Equal(hash, item.Sha1);
        Assert.Equal(5, item.Size);
        Assert.Contains(assetPlan.Warnings, warning => warning.Contains("SHA1"));
    }

    [Fact]
    public void LibraryResolver_skips_a_path_that_escapes_the_libraries_directory()
    {
        using var temp = new TempDirectory();
        using var document = JsonDocument.Parse("""
        {
          "libraries": [
            {
              "name": "example:evil:1.0",
              "downloads": {
                "artifact": {
                  "path": "../../outside.jar"
                }
              }
            }
          ]
        }
        """);

        var definition = VersionDefinition.Parse(document.RootElement);
        var warnings = new List<string>();
        var libraries = LibraryResolver.Resolve(
            definition,
            Path.Combine(temp.Path, "libraries"),
            new RuleContext(hasCustomResolution: true),
            warnings.Add);

        Assert.Empty(libraries);
        Assert.Contains(warnings, warning => warning.Contains("无效"));
        Assert.False(File.Exists(Path.Combine(temp.Path, "outside.jar")));
    }

    [Fact]
    public void Forge_versions_include_implicit_fmlcore_and_language_libraries()
    {
        using var temp = new TempDirectory();
        WriteForgeVersion(temp, "Forge Test");

        var planner = CreatePlanner(temp);
        var plan = planner.CreatePlan("current", "Forge Test");

        Assert.Contains(plan.Items, item =>
            item.Path.EndsWith(
                Path.Combine("net", "minecraftforge", "fmlcore", "1.20.1-47.4.13", "fmlcore-1.20.1-47.4.13.jar"),
                StringComparison.OrdinalIgnoreCase));
        Assert.Contains(plan.Items, item =>
            item.Path.EndsWith(
                Path.Combine("net", "minecraftforge", "forge", "1.20.1-47.4.13", "forge-1.20.1-47.4.13-universal.jar"),
                StringComparison.OrdinalIgnoreCase));
        Assert.Contains(plan.Items, item =>
            item.Path.EndsWith(
                Path.Combine("net", "minecraftforge", "mclanguage", "1.20.1-47.4.13", "mclanguage-1.20.1-47.4.13.jar"),
                StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Legacy_forge_does_not_add_split_libraries_that_do_not_exist()
    {
        using var temp = new TempDirectory();
        WriteVersion(temp, "Legacy Forge", """
        {
          "id": "Legacy Forge",
          "clientVersion": "1.12.2",
          "mainClass": "net.minecraft.launchwrapper.Launch",
          "libraries": [
            {
              "name": "net.minecraftforge:forge:1.12.2-14.23.5.2860",
              "downloads": {
                "artifact": {
                  "path": "net/minecraftforge/forge/1.12.2-14.23.5.2860/forge-1.12.2-14.23.5.2860.jar",
                  "url": ""
                }
              }
            }
          ]
        }
        """);

        var planner = CreatePlanner(temp);
        var plan = planner.CreatePlan("current", "Legacy Forge");

        Assert.DoesNotContain(plan.Items, item =>
            item.Path.Contains(
                Path.Combine("net", "minecraftforge", "fmlcore"),
                StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(plan.Items, item =>
            item.Path.Contains(
                Path.Combine("net", "minecraftforge", "mclanguage"),
                StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(plan.Issues, issue =>
            issue.Message.Contains("client jar", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(plan.Items, item =>
            item.Path.EndsWith(
                Path.Combine("forge", "1.12.2-14.23.5.2860", "forge-1.12.2-14.23.5.2860.jar"),
                StringComparison.OrdinalIgnoreCase) &&
            item.Url ==
            "https://maven.minecraftforge.net/net/minecraftforge/forge/1.12.2-14.23.5.2860/" +
            "forge-1.12.2-14.23.5.2860.jar");
    }

    [Fact]
    public void Forge_planner_reuses_a_compatible_client_jar()
    {
        using var temp = new TempDirectory();
        WriteForgeVersion(temp, "Forge Test");

        var sourceDirectory = Path.Combine(
            temp.Path,
            ".minecraft",
            "libraries",
            "net",
            "minecraftforge",
            "forge",
            "1.20.1-47.4.12");
        Directory.CreateDirectory(sourceDirectory);
        var source = Path.Combine(sourceDirectory, "forge-1.20.1-47.4.12-client.jar");
        using (var archive = ZipFile.Open(source, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("test.txt");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write("client");
        }

        var planner = CreatePlanner(temp);
        var plan = planner.CreatePlan("current", "Forge Test");

        var target = Path.Combine(
            temp.Path,
            ".minecraft",
            "libraries",
            "net",
            "minecraftforge",
            "forge",
            "1.20.1-47.4.13",
            "forge-1.20.1-47.4.13-client.jar");
        Assert.True(File.Exists(target));
        Assert.Contains(plan.Warnings, warning => warning.Contains("复用"));
    }

    [Fact]
    public void NeoForge_versions_include_the_implicit_universal_jar()
    {
        using var temp = new TempDirectory();
        WriteVersion(temp, "Neo Test", """
        {
          "id": "Neo Test",
          "clientVersion": "1.21.1",
          "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
          "javaVersion": { "majorVersion": 21 },
          "libraries": [
            {
              "name": "net.neoforged.fancymodloader:loader:4.0.43",
              "downloads": {
                "artifact": {
                  "path": "net/neoforged/fancymodloader/loader/4.0.43/loader-4.0.43.jar",
                  "url": "https://maven.neoforged.net/releases/net/neoforged/fancymodloader/loader/4.0.43/loader-4.0.43.jar"
                }
              }
            }
          ],
          "arguments": {
            "game": [ "--fml.neoForgeVersion", "21.1.248" ]
          }
        }
        """);

        var planner = CreatePlanner(temp);
        var plan = planner.CreatePlan("current", "Neo Test");

        Assert.Contains(plan.Items, item =>
            item.Path.EndsWith(
                Path.Combine("net", "neoforged", "neoforge", "21.1.248", "neoforge-21.1.248-universal.jar"),
                StringComparison.OrdinalIgnoreCase));
    }

    private static void WriteForgeVersion(TempDirectory temp, string name) =>
        WriteVersion(temp, name, """
        {
          "id": "Forge Test",
          "clientVersion": "1.20.1",
          "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
          "javaVersion": { "majorVersion": 17 },
          "libraries": [
            {
              "name": "net.minecraftforge:fmlloader:1.20.1-47.4.13",
              "downloads": {
                "artifact": {
                  "path": "net/minecraftforge/fmlloader/1.20.1-47.4.13/fmlloader-1.20.1-47.4.13.jar",
                  "url": "https://maven.minecraftforge.net/net/minecraftforge/fmlloader/1.20.1-47.4.13/fmlloader-1.20.1-47.4.13.jar"
                }
              }
            }
          ]
        }
        """);

    private static void WriteVersion(TempDirectory temp, string name, string json)
    {
        var directory = Path.Combine(temp.Path, ".minecraft", "versions", name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, name + ".json"),
            json,
            new UTF8Encoding(false));
    }

    private static RepairPlanner CreatePlanner(TempDirectory temp)
    {
        var paths = new BlPaths(Path.Combine(temp.Path, "data"));
        var config = new ConfigService(paths);
        var folders = new GameFolderService(
            paths,
            config,
            temp.Path,
            Path.Combine(temp.Path, "official"));
        var scanner = new VersionScanner(new IsolationStore(paths.IsolationFile));
        return new RepairPlanner(folders, scanner, config);
    }
}

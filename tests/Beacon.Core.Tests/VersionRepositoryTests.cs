using System.Text;
using System.Text.Json;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Tests;

public sealed class VersionRepositoryTests
{
    [Fact]
    public void InheritsFrom_merges_parent_then_child_and_child_overrides_scalars()
    {
        using var temp = new TempDirectory();
        var game = Path.Combine(temp.Path, "game");
        CreateVersion(game, "parent", """
        {
          "id": "parent",
          "mainClass": "parent.Main",
          "javaVersion": { "majorVersion": 17 },
          "assetIndex": { "id": "17" },
          "libraries": [
            {
              "name": "example:parent:1.0",
              "downloads": { "artifact": { "path": "example/parent/1.0/parent-1.0.jar" } }
            }
          ],
          "arguments": {
            "jvm": [ "-Dparent=1" ],
            "game": [ "--parent" ]
          }
        }
        """);
        var childJson = CreateVersion(game, "child", """
        {
          "id": "child",
          "inheritsFrom": "parent",
          "mainClass": "child.Main",
          "libraries": [
            {
              "name": "example:child:1.0",
              "downloads": { "artifact": { "path": "example/child/1.0/child-1.0.jar" } }
            }
          ],
          "arguments": { "game": [ "--child" ] }
        }
        """);

        var definition = new VersionRepository(game).Load(Summary(childJson, "child"));

        Assert.Equal("child", definition.Id);
        Assert.Equal("child.Main", definition.MainClass);
        Assert.Equal(17, definition.JavaMajor);
        Assert.Equal("17", definition.AssetIndexId);
        Assert.Equal(2, definition.Libraries.Count);
        Assert.Equal("example:parent:1.0", GetName(definition.Libraries[0]));
        Assert.Equal("example:child:1.0", GetName(definition.Libraries[1]));
        Assert.Equal(["--parent", "--child"], GetStrings(definition.GameArguments));
        Assert.Equal(["-Dparent=1"], GetStrings(definition.JvmArguments));
    }

    [Fact]
    public void Composite_patches_are_merged_by_priority_and_top_level_overrides_lists()
    {
        using var temp = new TempDirectory();
        var game = Path.Combine(temp.Path, "game");
        var json = CreateVersion(game, "composite", """
        {
          "id": "composite",
          "root": true,
          "mainClass": "top.Main",
          "javaVersion": { "majorVersion": 21 },
          "patches": [
            {
              "id": "game",
              "version": "1.21.1",
              "priority": 0,
              "libraries": [
                { "name": "example:game:1.0", "downloads": { "artifact": { "path": "example/game/1.0/game-1.0.jar" } } }
              ],
              "arguments": { "game": [ "--game" ] }
            },
            {
              "id": "neoforge",
              "version": "21.1.0",
              "priority": 30000,
              "libraries": [
                { "name": "example:neo:1.0", "downloads": { "artifact": { "path": "example/neo/1.0/neo-1.0.jar" } } }
              ],
              "arguments": { "game": [ "--neo" ] }
            }
          ],
          "libraries": [
            { "name": "example:top:1.0", "downloads": { "artifact": { "path": "example/top/1.0/top-1.0.jar" } } }
          ],
          "arguments": { "game": [ "--top" ] }
        }
        """);

        var definition = new VersionRepository(game).Load(Summary(json, "composite"));

        Assert.Equal("composite", definition.Id);
        Assert.Equal("top.Main", definition.MainClass);
        Assert.Single(definition.Libraries);
        Assert.Equal("example:top:1.0", GetName(definition.Libraries[0]));
        Assert.Equal(["--top"], GetStrings(definition.GameArguments));
        Assert.True(definition.Root);
    }

    [Fact]
    public void Missing_parent_is_reported()
    {
        using var temp = new TempDirectory();
        var game = Path.Combine(temp.Path, "game");
        var json = CreateVersion(game, "orphan", """
        {
          "id": "orphan",
          "inheritsFrom": "does-not-exist",
          "mainClass": "orphan.Main"
        }
        """);

        var error = Assert.Throws<LaunchPlanException>(() =>
            new VersionRepository(game).Load(Summary(json, "orphan")));

        Assert.Contains("does-not-exist", error.Message);
    }

    [Fact]
    public void Inheritance_cycle_is_reported()
    {
        using var temp = new TempDirectory();
        var game = Path.Combine(temp.Path, "game");
        var childJson = CreateVersion(game, "child", """
        {
          "id": "child",
          "inheritsFrom": "parent",
          "mainClass": "child.Main"
        }
        """);
        CreateVersion(game, "parent", """
        {
          "id": "parent",
          "inheritsFrom": "child",
          "mainClass": "parent.Main"
        }
        """);

        var error = Assert.Throws<LaunchPlanException>(() =>
            new VersionRepository(game).Load(Summary(childJson, "child")));

        Assert.Contains("循环", error.Message);
    }

    private static string CreateVersion(string gameRoot, string folder, string json)
    {
        var directory = Path.Combine(gameRoot, "versions", folder);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, folder + ".json");
        File.WriteAllText(path, json, new UTF8Encoding(false));
        return path;
    }

    private static VersionSummary Summary(string jsonPath, string folder) => new(
        FolderName: folder,
        VersionId: folder,
        BaseVersion: null,
        Loader: LoaderKind.Vanilla,
        LoaderVersion: null,
        JavaMajor: null,
        Isolated: false,
        GameDirectory: Path.GetDirectoryName(Path.GetDirectoryName(jsonPath)!)!,
        ClientJarExists: false,
        AssetIndexExists: false,
        ApplicableLibraries: 0,
        MissingLibraries: 0,
        VersionJsonPath: jsonPath);

    private static string? GetName(JsonElement library) =>
        library.TryGetProperty("name", out var name) ? name.GetString() : null;

    private static List<string> GetStrings(IEnumerable<JsonElement> entries) =>
        entries.Where(entry => entry.ValueKind == JsonValueKind.String)
            .Select(entry => entry.GetString()!)
            .ToList();
}

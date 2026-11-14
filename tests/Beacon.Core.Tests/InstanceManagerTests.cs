using System.Text.Json.Nodes;
using Beacon.Core.Configuration;
using Beacon.Core.GameFolders;
using Beacon.Core.Install;

namespace Beacon.Core.Tests;

public sealed class InstanceManagerTests
{
    [Fact]
    public void Rename_duplicate_and_delete_keep_version_directory_consistent()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(Path.Combine(temp.Path, ".bl"));
        paths.EnsureCreated();

        var game = Path.Combine(temp.Path, "game");
        var versionDirectory = Path.Combine(game, "versions", "1.20.1");
        Directory.CreateDirectory(versionDirectory);
        File.WriteAllText(
            Path.Combine(versionDirectory, "1.20.1.json"),
            """
            {
              "id": "1.20.1",
              "mainClass": "net.minecraft.client.main.Main",
              "libraries": []
            }
            """);
        File.WriteAllBytes(Path.Combine(versionDirectory, "1.20.1.jar"), [1, 2, 3]);

        var legacyMetadataDirectory = Path.Combine(versionDirectory, ".beacon");
        Directory.CreateDirectory(legacyMetadataDirectory);
        File.WriteAllText(
            Path.Combine(legacyMetadataDirectory, "instance.json"),
            """
            {
              "SchemaVersion": 1,
              "InstanceId": "1.20.1",
              "MinecraftVersion": "1.20.1",
              "Loader": "Vanilla"
            }
            """);

        var folder = new GameFolder
        {
            Id = GameFolder.CurrentId,
            Name = "当前文件夹",
            Path = game,
            Kind = GameFolderKind.Current,
            Exists = true,
        };

        var manager = new InstanceManager(paths, new ConfigService(paths));

        manager.Rename(folder, "1.20.1", "Renamed");
        Assert.False(Directory.Exists(versionDirectory));
        Assert.True(Directory.Exists(Path.Combine(game, "versions", "Renamed")));
        Assert.True(File.Exists(Path.Combine(game, "versions", "Renamed", "Renamed.json")));
        Assert.True(File.Exists(Path.Combine(game, "versions", "Renamed", "Renamed.jar")));
        Assert.Equal(
            "Renamed",
            ReadId(Path.Combine(game, "versions", "Renamed", "Renamed.json")));

        var metadataDirectory = Path.Combine(
            paths.InstanceMetadataDirectory,
            GameFolder.CurrentId);
        var renamedMetadata = Path.Combine(metadataDirectory, "Renamed.json");
        Assert.True(File.Exists(renamedMetadata));
        Assert.False(File.Exists(Path.Combine(metadataDirectory, "1.20.1.json")));
        Assert.False(Directory.Exists(Path.Combine(game, "versions", "Renamed", ".beacon")));
        Assert.Equal("Renamed", ReadField(renamedMetadata, "InstanceId"));

        manager.Duplicate(folder, "Renamed", "Copy");
        Assert.True(File.Exists(Path.Combine(game, "versions", "Copy", "Copy.json")));
        Assert.True(File.Exists(Path.Combine(game, "versions", "Copy", "Copy.jar")));
        Assert.Equal("Copy", ReadId(Path.Combine(game, "versions", "Copy", "Copy.json")));
        var copyMetadata = Path.Combine(metadataDirectory, "Copy.json");
        Assert.True(File.Exists(copyMetadata));
        Assert.Equal("Copy", ReadField(copyMetadata, "InstanceId"));
        Assert.True(File.Exists(renamedMetadata));

        manager.Delete(folder, "Copy");
        Assert.False(Directory.Exists(Path.Combine(game, "versions", "Copy")));
        Assert.True(Directory.Exists(Path.Combine(game, "versions", "Renamed")));
        Assert.False(File.Exists(copyMetadata));
        Assert.True(File.Exists(renamedMetadata));
    }

    private static string? ReadId(string path) =>
        JsonNode.Parse(File.ReadAllText(path))?["id"]?.GetValue<string>();

    private static string? ReadField(string path, string name) =>
        JsonNode.Parse(File.ReadAllText(path))?[name]?.GetValue<string>();
}

using System.Text;
using Beacon.Core.Configuration;
using Beacon.Core.GameFolders;
using Beacon.Core.Versions;

namespace Beacon.Core.Tests;

public sealed class VersionScannerTests
{
    [Fact]
    public void Scan_detects_fabric_and_counts_only_windows_libraries()
    {
        using var temp = new TempDirectory();
        var root = CreateGameRoot(temp);
        const string name = "Test Fabric";
        var json = $$"""
        {
          "id": "{{name}}",
          "clientVersion": "1.21.1",
          "mainClass": "net.fabricmc.loader.impl.launch.knot.KnotClient",
          "javaVersion": { "majorVersion": 21 },
          "assetIndex": { "id": "17" },
          "libraries": [
            {
              "name": "net.fabricmc:fabric-loader:0.16.0",
              "downloads": { "artifact": { "path": "net/fabricmc/fabric-loader/0.16.0/fabric-loader-0.16.0.jar" } }
            },
            {
              "name": "org.lwjgl:lwjgl:3.3.3",
              "downloads": { "artifact": { "path": "org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3.jar" } }
            },
            {
              "name": "bad:linux-only:1.0",
              "rules": [ { "action": "allow", "os": { "name": "linux" } } ],
              "downloads": { "artifact": { "path": "bad/linux-only/1.0/linux-only-1.0.jar" } }
            }
          ]
        }
        """;

        AddVersion(root, name, json);
        CreateFile(root, "libraries/net/fabricmc/fabric-loader/0.16.0/fabric-loader-0.16.0.jar");
        CreateFile(root, "libraries/org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3.jar");
        CreateFile(root, "assets/indexes/17.json");
        CreateFile(root, $"versions/{name}/{name}.jar");
        CreateFile(root, $"versions/{name}/mods/example.jar");

        var result = CreateScanner().Scan(Folder(root));

        var version = Assert.Single(result.Versions);
        Assert.Empty(result.Errors);
        Assert.Equal(LoaderKind.Fabric, version.Loader);
        Assert.Equal("0.16.0", version.LoaderVersion);
        Assert.Equal("1.21.1", version.BaseVersion);
        Assert.Equal(21, version.JavaMajor);
        Assert.True(version.Isolated);
        Assert.True(version.ClientJarExists);
        Assert.True(version.AssetIndexExists);
        Assert.Equal(2, version.ApplicableLibraries);
        Assert.Equal(0, version.MissingLibraries);
    }

    [Fact]
    public void Scan_ignores_unrelated_root_files_and_folders()
    {
        using var temp = new TempDirectory();
        var root = CreateGameRoot(temp);
        const string name = "Vanilla";
        AddVersion(root, name, """
        {
          "id": "Vanilla",
          "clientVersion": "1.20.1",
          "mainClass": "net.minecraft.client.main.Main",
          "javaVersion": { "majorVersion": 17 }
        }
        """);
        CreateFile(root, $"versions/{name}/{name}.jar");
        CreateFile(root, "cache/settings.ini");
        CreateFile(root, "backups/instance-settings.json");
        CreateFile(root, "notes.ini");

        var result = CreateScanner().Scan(Folder(root));

        var version = Assert.Single(result.Versions);
        Assert.Equal(LoaderKind.Vanilla, version.Loader);
        Assert.False(version.Isolated);
    }

    [Fact]
    public void Scan_uses_patch_game_version_as_base_version()
    {
        using var temp = new TempDirectory();
        var root = CreateGameRoot(temp);
        const string name = "Astral Test";
        AddVersion(root, name, $$"""
        {
          "id": "{{name}}",
          "root": true,
          "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
          "javaVersion": { "majorVersion": 21 },
          "assetIndex": { "id": "17" },
          "patches": [
            { "id": "game", "version": "1.21.1" },
            { "id": "neoforge", "version": "21.1.265", "inheritsFrom": "1.21.1" }
          ],
          "libraries": [
            {
              "name": "net.neoforged:neoforge:21.1.265",
              "downloads": { "artifact": { "path": "net/neoforged/neoforge/21.1.265/neoforge-21.1.265.jar" } }
            }
          ]
        }
        """);
        CreateFile(root, "libraries/net/neoforged/neoforge/21.1.265/neoforge-21.1.265.jar");
        CreateFile(root, "assets/indexes/17.json");
        CreateFile(root, $"versions/{name}/{name}.jar");

        var result = CreateScanner().Scan(Folder(root));

        var version = Assert.Single(result.Versions);
        Assert.Equal("1.21.1", version.BaseVersion);
        Assert.Equal(LoaderKind.NeoForge, version.Loader);
        Assert.Equal("21.1.265", version.LoaderVersion);
        Assert.True(version.Isolated);
    }

    [Fact]
    public void Scan_reports_missing_client_jar_asset_index_and_library()
    {
        using var temp = new TempDirectory();
        var root = CreateGameRoot(temp);
        const string name = "Missing";
        AddVersion(root, name, """
        {
          "id": "Missing",
          "clientVersion": "1.20.1",
          "mainClass": "net.minecraft.client.main.Main",
          "javaVersion": { "majorVersion": 17 },
          "assetIndex": { "id": "30" },
          "libraries": [
            {
              "name": "example:missing:1.0",
              "downloads": { "artifact": { "path": "example/missing/1.0/missing-1.0.jar" } }
            }
          ]
        }
        """);

        var result = CreateScanner().Scan(Folder(root));

        var version = Assert.Single(result.Versions);
        Assert.False(version.ClientJarExists);
        Assert.False(version.AssetIndexExists);
        Assert.Equal(1, version.ApplicableLibraries);
        Assert.Equal(1, version.MissingLibraries);
    }

    [Fact]
    public void Isolation_store_can_override_auto_detection()
    {
        using var temp = new TempDirectory();
        var root = CreateGameRoot(temp);
        const string offName = "Vanilla Off";
        const string onName = "Vanilla On";

        AddVersion(root, offName, $$"""
        {
          "id": "{{offName}}",
          "clientVersion": "1.20.1",
          "mainClass": "net.minecraft.client.main.Main"
        }
        """);
        AddVersion(root, onName, $$"""
        {
          "id": "{{onName}}",
          "clientVersion": "1.20.1",
          "mainClass": "net.minecraft.client.main.Main"
        }
        """);
        CreateFile(root, $"versions/{offName}/{offName}.jar");
        CreateFile(root, $"versions/{onName}/{onName}.jar");
        CreateFile(root, $"versions/{offName}/mods/example.jar");

        var isolationFile = Path.Combine(temp.Path, "data", "cache", "isolation.json");
        Directory.CreateDirectory(Path.GetDirectoryName(isolationFile)!);
        File.WriteAllText(
            isolationFile,
            $$"""
            {
              "current/{{offName}}": "off",
              "current/{{onName}}": "on"
            }
            """,
            new UTF8Encoding(false));

        var result = CreateScanner(isolationFile).Scan(Folder(root));

        Assert.Equal(2, result.Versions.Count);
        Assert.False(result.Versions.Single(v => v.FolderName == offName).Isolated);
        Assert.True(result.Versions.Single(v => v.FolderName == onName).Isolated);
    }

    [Fact]
    public void Scan_treats_a_legacy_installed_marker_as_isolated()
    {
        using var temp = new TempDirectory();
        var root = CreateGameRoot(temp);
        const string name = "Installed Vanilla";
        AddVersion(root, name, $$"""
        {
          "id": "{{name}}",
          "clientVersion": "1.20.1",
          "mainClass": "net.minecraft.client.main.Main"
        }
        """);
        CreateFile(root, $"versions/{name}/{name}.jar");

        var isolationFile = Path.Combine(temp.Path, "data", "cache", "isolation.json");
        Directory.CreateDirectory(Path.GetDirectoryName(isolationFile)!);
        File.WriteAllText(
            isolationFile,
            $$"""
            {
              "current/{{name}}": "installed"
            }
            """,
            new UTF8Encoding(false));

        var version = Assert.Single(CreateScanner(isolationFile).Scan(Folder(root)).Versions);

        Assert.True(version.Isolated);
        Assert.Equal(Path.Combine(root, "versions", name), version.GameDirectory);
    }

    [Fact]
    public void Scan_supports_chinese_and_spaces_in_version_name()
    {
        using var temp = new TempDirectory();
        var root = CreateGameRoot(temp);
        const string name = "愚者 测试";
        AddVersion(root, name, $$"""
        {
          "id": "{{name}}",
          "clientVersion": "1.20.1",
          "mainClass": "net.minecraft.client.main.Main"
        }
        """);
        CreateFile(root, $"versions/{name}/{name}.jar");

        var result = CreateScanner().Scan(Folder(root));

        var version = Assert.Single(result.Versions);
        Assert.Equal(name, version.FolderName);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Malformed_version_json_is_reported_without_crashing()
    {
        using var temp = new TempDirectory();
        var root = CreateGameRoot(temp);
        const string name = "Broken";
        AddVersion(root, name, "{ this is not json");

        var result = CreateScanner().Scan(Folder(root));

        Assert.Empty(result.Versions);
        var error = Assert.Single(result.Errors);
        Assert.Contains("Broken", error.Path, StringComparison.OrdinalIgnoreCase);
    }

    private static string CreateGameRoot(TempDirectory temp)
    {
        var root = Path.Combine(temp.Path, "game");
        Directory.CreateDirectory(root);
        return root;
    }

    private static string AddVersion(string gameRoot, string name, string json)
    {
        var directory = Path.Combine(gameRoot, "versions", name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, name + ".json"), json, new UTF8Encoding(false));
        return directory;
    }

    private static void CreateFile(string root, string relativePath)
    {
        var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x", new UTF8Encoding(false));
    }

    private static GameFolder Folder(string root) => new()
    {
        Id = GameFolder.CurrentId,
        Name = "当前文件夹",
        Path = root,
        Kind = GameFolderKind.Current,
        Exists = true,
    };

    private static VersionScanner CreateScanner(string? isolationFile = null) => new(
        new IsolationStore(
            isolationFile ?? Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "isolation.json")));
}

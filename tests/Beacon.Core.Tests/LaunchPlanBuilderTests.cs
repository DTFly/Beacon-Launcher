using System.Text;
using System.Text.Json.Nodes;
using Beacon.Core.Auth;
using Beacon.Core.Configuration;
using Beacon.Core.GameFolders;
using Beacon.Core.Java;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Tests;

public sealed class LaunchPlanBuilderTests
{
    private const string VersionName = "Test Version";

    [Fact]
    public void Build_resolves_placeholders_classpath_and_isolated_game_directory()
    {
        using var temp = new TempDirectory();
        var fixture = CreateFixture(temp);
        var folder = fixture.Folders.FindFolder(GameFolder.CurrentId)!;
        var summary = Assert.Single(fixture.Scanner.Scan(folder).Versions);

        var plan = fixture.Builder.Build(folder, summary, null, Javas(temp));

        Assert.Equal(17, plan.Java.MajorVersion);
        Assert.Equal(17, plan.RequiredJavaMajor);
        Assert.Equal("auto", plan.JavaMode);
        Assert.True(plan.Isolated);
        Assert.Equal(Path.Combine(fixture.GameRoot, "versions", VersionName), plan.GameDirectory);
        Assert.True(plan.ClientJarExists);
        Assert.True(plan.AssetIndexExists);
        Assert.Equal(1024, plan.MemoryMinMb);
        Assert.Equal(3072, plan.MemoryMaxMb);
        Assert.Empty(plan.MissingFiles);
        Assert.Empty(plan.Warnings);

        Assert.Equal(2, plan.Classpath.Count);
        Assert.All(plan.Classpath, entry => Assert.True(entry.Exists));
        Assert.Equal(plan.ClientJarPath, plan.Classpath[0].Path);

        var native = Assert.Single(plan.NativeJars);
        Assert.True(native.Exists);
        Assert.Contains("natives-windows", native.Path);

        Assert.Contains("-Xms1024M", plan.JvmArguments);
        Assert.Contains("-Xmx3072M", plan.JvmArguments);
        Assert.Contains(plan.JvmArguments, arg =>
            arg.StartsWith("-Djava.library.path=", StringComparison.Ordinal));
        Assert.Contains(plan.JvmArguments, arg =>
            arg.StartsWith("-Dlog4j.configurationFile=", StringComparison.Ordinal));
        Assert.Contains("-cp", plan.JvmArguments);
        Assert.Contains(plan.Classpath.Select(entry => entry.Path).Aggregate(
            (left, right) => left + Path.PathSeparator + right), plan.JvmArguments);

        Assert.Contains("--width", plan.GameArguments);
        Assert.Contains("1280", plan.GameArguments);
        Assert.Contains("--height", plan.GameArguments);
        Assert.Contains("720", plan.GameArguments);
        Assert.Contains("5627dd98e6be3c21b8a8e92344183641", plan.GameArguments);
        Assert.DoesNotContain(plan.JvmArguments.Concat(plan.GameArguments), arg => arg.Contains("${", StringComparison.Ordinal));
        Assert.DoesNotContain(plan.Session.AccessToken, plan.CommandPreview, StringComparison.Ordinal);
        Assert.Contains("***", plan.CommandPreview, StringComparison.Ordinal);

        var formatted = LaunchPlanFormatter.Format(plan);
        Assert.DoesNotContain(plan.Session.AccessToken, formatted, StringComparison.Ordinal);
        Assert.Contains("***", formatted, StringComparison.Ordinal);

        var json = LaunchPlanFormatter.ToJson(plan);
        Assert.DoesNotContain(plan.Session.AccessToken, json, StringComparison.Ordinal);
        Assert.Contains("***", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_adds_native_jars_to_classpath_for_modern_natives_layout()
    {
        using var temp = new TempDirectory();
        var fixture = CreateFixture(temp, """
          "arguments": {
            "jvm": [
              "-Djava.library.path=${natives_directory}/java",
              "-Dorg.lwjgl.system.SharedLibraryExtractPath=${natives_directory}/lwjgl",
              "-cp",
              "${classpath}"
            ],
            "game": []
          },
        """.TrimEnd());
        var folder = fixture.Folders.FindFolder(GameFolder.CurrentId)!;
        var summary = Assert.Single(fixture.Scanner.Scan(folder).Versions);

        var plan = fixture.Builder.Build(folder, summary, null, Javas(temp));

        Assert.True(plan.ModernNatives);
        var native = Assert.Single(plan.NativeJars);
        Assert.Contains(plan.Classpath, entry =>
            entry.Kind == "native" &&
            string.Equals(entry.Path, native.Path, StringComparison.OrdinalIgnoreCase));

        var classpath = string.Join(
            Path.PathSeparator,
            plan.Classpath.Select(entry => entry.Path));
        Assert.Contains(classpath, plan.JvmArguments);
        Assert.Contains(native.Path, classpath);
    }

    [Fact]
    public void Build_reports_missing_files_instead_of_throwing()
    {
        using var temp = new TempDirectory();
        var fixture = CreateFixture(temp);
        File.Delete(Path.Combine(
            fixture.GameRoot,
            "libraries",
            "example",
            "lib",
            "1.0",
            "lib-1.0.jar"));
        File.Delete(Path.Combine(fixture.GameRoot, "assets", "indexes", "17.json"));

        var folder = fixture.Folders.FindFolder(GameFolder.CurrentId)!;
        var summary = Assert.Single(fixture.Scanner.Scan(folder).Versions);
        var plan = fixture.Builder.Build(folder, summary, null, Javas(temp));

        Assert.Contains(plan.Classpath, entry => !entry.Exists);
        Assert.Contains(plan.MissingFiles, file => file.Kind == "类路径库");
        Assert.Contains(plan.MissingFiles, file => file.Kind == "资源索引");
        Assert.NotEmpty(plan.Warnings);
    }

    [Fact]
    public void Build_points_game_assets_to_virtual_directory_for_legacy_versions()
    {
        using var temp = new TempDirectory();
        var fixture = CreateFixture(temp);

        var versionJsonPath = Path.Combine(
            fixture.GameRoot,
            "versions",
            VersionName,
            VersionName + ".json");
        var json = JsonNode.Parse(
            File.ReadAllText(versionJsonPath),
            documentOptions: new System.Text.Json.JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
            })!.AsObject();
        json.Remove("arguments");
        json["minecraftArguments"] =
            "--username ${auth_player_name} --gameDir ${game_directory} " +
            "--assetsDir ${game_assets}";
        File.WriteAllText(versionJsonPath, json.ToJsonString(), new UTF8Encoding(false));

        var indexPath = Path.Combine(fixture.GameRoot, "assets", "indexes", "17.json");
        File.WriteAllText(
            indexPath,
            """
            {
              "virtual": true,
              "objects": {
                "lang/en_US.lang": {
                  "hash": "0000000000000000000000000000000000000000",
                  "size": 1
                }
              }
            }
            """,
            new UTF8Encoding(false));

        var folder = fixture.Folders.FindFolder(GameFolder.CurrentId)!;
        var summary = Assert.Single(fixture.Scanner.Scan(folder).Versions);
        var plan = fixture.Builder.Build(folder, summary, null, Javas(temp));

        Assert.NotNull(plan.LegacyAssets);
        var expected = Path.Combine(fixture.GameRoot, "assets", "virtual", "17");
        Assert.Equal(expected, plan.LegacyAssets.VirtualDirectory);
        Assert.Contains("--assetsDir", plan.GameArguments);
        Assert.Contains(expected, plan.GameArguments);
    }

    [Fact]
    public void Build_throws_for_unknown_placeholders()
    {
        using var temp = new TempDirectory();
        var fixture = CreateFixture(temp, """
          "arguments": {
            "game": [ "${unknown_placeholder}" ]
          },
        """.TrimEnd());
        var folder = fixture.Folders.FindFolder(GameFolder.CurrentId)!;
        var summary = Assert.Single(fixture.Scanner.Scan(folder).Versions);

        var error = Assert.Throws<LaunchPlanException>(() =>
            fixture.Builder.Build(folder, summary, null, Javas(temp)));

        Assert.Contains("unknown_placeholder", error.Message);
    }

    [Fact]
    public void Build_applies_instance_overrides()
    {
        using var temp = new TempDirectory();
        var fixture = CreateFixture(temp);
        var folder = fixture.Folders.FindFolder(GameFolder.CurrentId)!;
        var summary = Assert.Single(fixture.Scanner.Scan(folder).Versions);

        new InstanceSettingsService(fixture.Config).Save(
            folder.Id,
            summary.FolderName,
            new VersionOverride
            {
                MinMemoryMb = 2048,
                MaxMemoryMb = 4096,
                JvmArgs = ["-Dinstance=true"],
                WindowWidth = 1600,
                WindowHeight = 900,
                FullScreen = true,
            });

        var plan = fixture.Builder.Build(folder, summary, null, Javas(temp));

        Assert.Equal(2048, plan.MemoryMinMb);
        Assert.Equal(4096, plan.MemoryMaxMb);
        Assert.Contains("-Dinstance=true", plan.JvmArguments);
        Assert.Contains("1600", plan.GameArguments);
        Assert.Contains("900", plan.GameArguments);
        Assert.Contains("--fullscreen", plan.GameArguments);
    }

    private static Fixture CreateFixture(TempDirectory temp, string? argumentsOverride = null)
    {
        var launcherDirectory = Path.Combine(temp.Path, "launcher");
        var gameRoot = Path.Combine(launcherDirectory, ".minecraft");
        Directory.CreateDirectory(gameRoot);

        var paths = new BlPaths(Path.Combine(temp.Path, "data"));
        var configService = new ConfigService(paths);
        new GlobalSettingsService(configService).Save(new GlobalSettings
        {
            MinMemoryMb = 1024,
            MaxMemoryMb = 3072,
            IsolationMode = "on",
            WindowWidth = 1280,
            WindowHeight = 720,
        });

        var accounts = new AccountService(paths);
        accounts.LoginOffline("Steve");

        var folders = new GameFolderService(
            paths,
            configService,
            launcherDirectory,
            Path.Combine(temp.Path, "official"));
        var scanner = new VersionScanner(new IsolationStore(paths.IsolationFile));
        var builder = new LaunchPlanBuilder(paths, folders, scanner, accounts, configService);

        var versionDirectory = Path.Combine(gameRoot, "versions", VersionName);
        Directory.CreateDirectory(versionDirectory);
        var arguments = argumentsOverride ?? """
          "arguments": {
            "jvm": [
              "-Djava.library.path=${natives_directory}",
              "-cp",
              "${classpath}"
            ],
            "game": [
              "--username", "${auth_player_name}",
              "--version", "${version_name}",
              "--gameDir", "${game_directory}",
              "--assetsDir", "${assets_root}",
              "--assetIndex", "${assets_index_name}",
              "--uuid", "${auth_uuid}",
              "--accessToken", "${auth_access_token}",
              "--userType", "${user_type}",
              "--versionType", "${version_type}",
              {
                "rules": [ { "action": "allow", "features": { "has_custom_resolution": true } } ],
                "value": [ "--width", "${resolution_width}", "--height", "${resolution_height}" ]
              }
            ]
          },
        """.TrimEnd();

        var json = $$"""
        {
          "id": "{{VersionName}}",
          "mainClass": "example.Main",
          "javaVersion": { "majorVersion": 17 },
          "assetIndex": { "id": "17", "url": "https://example.invalid/index.json" },
          "downloads": { "client": { "url": "https://example.invalid/client.jar" } },
          "logging": {
            "client": {
              "argument": "-Dlog4j.configurationFile=${path}",
              "file": { "id": "client-1.12.xml", "url": "https://example.invalid/log.xml" }
            }
          },
          "libraries": [
            {
              "name": "example:lib:1.0",
              "downloads": { "artifact": { "path": "example/lib/1.0/lib-1.0.jar" } }
            },
            {
              "name": "org.lwjgl:lwjgl:3.3.3:natives-windows",
              "downloads": { "artifact": { "path": "org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3-natives-windows.jar" } }
            },
            {
              "name": "org.lwjgl:lwjgl:3.3.3:natives-windows-arm64",
              "downloads": { "artifact": { "path": "org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3-natives-windows-arm64.jar" } }
            },
            {
              "name": "example:linux-only:1.0",
              "rules": [ { "action": "allow", "os": { "name": "linux" } } ],
              "downloads": { "artifact": { "path": "example/linux-only/1.0/linux-only-1.0.jar" } }
            }
          ],
          {{arguments}}
        }
        """;

        File.WriteAllText(
            Path.Combine(versionDirectory, VersionName + ".json"),
            json,
            new UTF8Encoding(false));
        CreateFile(versionDirectory, VersionName + ".jar");
        CreateFile(gameRoot, "libraries/example/lib/1.0/lib-1.0.jar");
        CreateFile(gameRoot, "libraries/org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3-natives-windows.jar");
        var indexPath = Path.Combine(gameRoot, "assets", "indexes", "17.json");
        Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
        File.WriteAllText(indexPath, """{"objects":{}}""", new UTF8Encoding(false));
        CreateFile(gameRoot, "assets/log_configs/client-1.12.xml");
        CreateFile(gameRoot, "versions/" + VersionName + "/mods/example.jar");

        return new Fixture(gameRoot, folders, scanner, builder, configService);
    }

    private static IReadOnlyList<JavaInfo> Javas(TempDirectory temp) =>
    [
        new JavaInfo(
            Path.Combine(temp.Path, "jdk17", "bin", "java.exe"),
            17,
            true,
            "测试",
            "17.0.12"),
    ];

    private static void CreateFile(string root, string relativePath)
    {
        var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x", new UTF8Encoding(false));
    }

    private sealed record Fixture(
        string GameRoot,
        GameFolderService Folders,
        VersionScanner Scanner,
        LaunchPlanBuilder Builder,
        ConfigService Config);
}

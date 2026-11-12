using Beacon.Core.Auth;
using Beacon.Core.Configuration;
using Beacon.Core.Java;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Tests;

public sealed class GameLauncherTests
{
    [Fact]
    public async Task Launch_refuses_a_plan_with_missing_files()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(Path.Combine(temp.Path, "data"));
        var launcher = new GameLauncher(paths);
        var plan = CreatePlan(
            temp.Path,
            Path.Combine(temp.Path, "java.exe"),
            [new MissingFile(Path.Combine(temp.Path, "missing.jar"), "类路径库", null)]);

        var error = await Assert.ThrowsAsync<GameLaunchException>(() =>
            launcher.LaunchAsync(
                plan,
                launcher.CreateLogPath(plan),
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("缺少 1 个文件", error.Message);
        Assert.Contains("M4", error.Message);
    }

    [Fact]
    public async Task Launch_refuses_when_java_does_not_exist()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(Path.Combine(temp.Path, "data"));
        var launcher = new GameLauncher(paths);
        var plan = CreatePlan(temp.Path, Path.Combine(temp.Path, "missing-java.exe"), []);

        var error = await Assert.ThrowsAsync<GameLaunchException>(() =>
            launcher.LaunchAsync(
                plan,
                launcher.CreateLogPath(plan),
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("Java 不存在", error.Message);
    }

    private static LaunchPlan CreatePlan(
        string root,
        string javaPath,
        IReadOnlyList<MissingFile> missingFiles) =>
        new(
            FolderId: "current",
            FolderName: "当前文件夹",
            FolderPath: root,
            VersionName: "Test Version",
            VersionId: "Test Version",
            BaseVersion: "1.21.1",
            Loader: LoaderKind.Vanilla,
            LoaderVersion: null,
            Isolated: true,
            GameDirectory: Path.Combine(root, "game"),
            VersionDirectory: Path.Combine(root, "game"),
            AssetsDirectory: Path.Combine(root, "assets"),
            AssetIndexId: "1.21",
            AssetIndexPath: Path.Combine(root, "assets", "indexes", "1.21.json"),
            AssetIndexExists: true,
            ClientJarPath: Path.Combine(root, "client.jar"),
            ClientJarExists: true,
            NativesDirectory: Path.Combine(root, "natives"),
            ModernNatives: false,
            MainClass: "net.minecraft.client.main.Main",
            MemoryMinMb: 1024,
            MemoryMaxMb: 2048,
            Java: new JavaInfo(javaPath, 17, true, "测试", "17.0.12"),
            RequiredJavaMajor: 17,
            JavaMode: "auto",
            JavaWarning: null,
            Session: new LaunchSession(
                "Steve",
                "5627dd98-e6be-3c21-b8a8-e92344183641",
                "token"),
            JvmArguments: [],
            GameArguments: [],
            Classpath: [],
            NativeJars: [],
            MissingFiles: missingFiles,
            Warnings: [],
            CommandPreview: "java ...");
}

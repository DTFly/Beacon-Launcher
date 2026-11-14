using System.Text;
using Beacon.Core.Configuration;

namespace Beacon.Core.Tests;

public sealed class LauncherWindowSizeStoreTests
{
    [Fact]
    public void Load_migrates_legacy_window_json_into_config_and_deletes_it()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(temp.Path);
        var configService = new ConfigService(paths);
        var store = new LauncherWindowSizeStore(paths, configService);
        var legacyPath = Path.Combine(temp.Path, "window.json");
        File.WriteAllText(
            legacyPath,
            """
            {
              "Width": 1160,
              "Height": 691
            }
            """,
            new UTF8Encoding(false));

        var size = store.Load();

        Assert.Equal((1160, 691), size);
        Assert.False(File.Exists(legacyPath));

        var config = configService.LoadOrCreate();
        Assert.Equal(1160, config.LauncherWindowWidth);
        Assert.Equal(691, config.LauncherWindowHeight);
    }

    [Fact]
    public void Load_prefers_config_and_removes_a_stale_legacy_file()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(temp.Path);
        var configService = new ConfigService(paths);
        var config = configService.LoadOrCreate();
        config.LauncherWindowWidth = 1280;
        config.LauncherWindowHeight = 720;
        configService.Save(config);

        var legacyPath = Path.Combine(temp.Path, "window.json");
        File.WriteAllText(legacyPath, """{ "Width": 900, "Height": 600 }""");

        var store = new LauncherWindowSizeStore(paths, configService);
        var size = store.Load();

        Assert.Equal((1280, 720), size);
        Assert.False(File.Exists(legacyPath));
    }

    [Fact]
    public void Save_writes_the_window_size_into_config_and_clamps_extremes()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(temp.Path);
        var configService = new ConfigService(paths);
        var store = new LauncherWindowSizeStore(paths, configService);

        store.Save(100, 100);
        var config = configService.LoadOrCreate();

        Assert.Equal(LauncherWindowSizeStore.MinWidth, config.LauncherWindowWidth);
        Assert.Equal(LauncherWindowSizeStore.MinHeight, config.LauncherWindowHeight);
        Assert.False(File.Exists(Path.Combine(temp.Path, "window.json")));
    }
}

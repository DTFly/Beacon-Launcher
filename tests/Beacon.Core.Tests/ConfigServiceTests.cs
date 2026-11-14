using System.Text;
using Beacon.Core.Configuration;

namespace Beacon.Core.Tests;

public sealed class ConfigServiceTests
{
    [Fact]
    public void LoadOrCreate_creates_default_config()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(temp.Path);
        var service = new ConfigService(paths);

        var config = service.LoadOrCreate();

        Assert.True(File.Exists(paths.ConfigFile));
        Assert.Equal(1, config.SchemaVersion);
        Assert.Empty(config.Folders);
        Assert.Equal(4096, config.Global.MaxMemoryMb);

        var json = File.ReadAllText(paths.ConfigFile);
        Assert.Contains("\"schemaVersion\": 1", json);
    }

    [Fact]
    public void Save_and_load_roundtrip()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(temp.Path);
        var service = new ConfigService(paths);
        var config = service.LoadOrCreate();

        config.SelectedFolderId = "folder-1";
        config.Global.MaxMemoryMb = 8192;
        config.Folders.Add(new GameFolderConfig
        {
            Id = Guid.NewGuid(),
            Name = "test",
            Path = temp.Path,
            Kind = GameFolderKind.Custom,
        });
        config.LastVersionByFolder["folder-1"] = "1.21.1";
        config.VersionOverrides["folder-1/1.21.1"] = new VersionOverride { MaxMemoryMb = 6144 };

        service.Save(config);
        var loaded = service.LoadOrCreate();

        Assert.Equal("folder-1", loaded.SelectedFolderId);
        Assert.Equal(8192, loaded.Global.MaxMemoryMb);
        Assert.Single(loaded.Folders);
        Assert.Equal("test", loaded.Folders[0].Name);
        Assert.Equal("1.21.1", loaded.LastVersionByFolder["folder-1"]);
        Assert.Equal(6144, loaded.VersionOverrides["folder-1/1.21.1"].MaxMemoryMb);
    }

    [Fact]
    public void Save_persists_launcher_window_size_and_removes_backups()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(temp.Path);
        var service = new ConfigService(paths);
        var config = service.LoadOrCreate();

        File.WriteAllText(paths.ConfigFile + ".bak", "old backup", Encoding.UTF8);
        config.LauncherWindowWidth = 1280;
        config.LauncherWindowHeight = 720;
        service.Save(config);

        Assert.False(File.Exists(paths.ConfigFile + ".bak"));

        File.WriteAllText(paths.ConfigFile + ".bak", "stale backup", Encoding.UTF8);
        var loaded = service.LoadOrCreate();

        Assert.Equal(1280, loaded.LauncherWindowWidth);
        Assert.Equal(720, loaded.LauncherWindowHeight);
        Assert.False(File.Exists(paths.ConfigFile + ".bak"));
    }

    [Fact]
    public void Invalid_json_throws_config_exception()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(temp.Path);
        paths.EnsureCreated();
        File.WriteAllText(paths.ConfigFile, "{not valid json", Encoding.UTF8);

        var service = new ConfigService(paths);

        var exception = Assert.Throws<ConfigException>(() => service.LoadOrCreate());
        Assert.Equal(paths.ConfigFile, exception.ConfigPath);
    }
}

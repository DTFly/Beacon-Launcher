using Beacon.Core.Configuration;
using Beacon.Core.Versions;

namespace Beacon.Core.Tests;

public sealed class InstanceSettingsTests
{
    [Fact]
    public void Resolve_applies_overrides_and_inherits_missing_values()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(Path.Combine(temp.Path, "data"));
        var config = new ConfigService(paths);
        var global = new GlobalSettings
        {
            MinMemoryMb = 1024,
            MaxMemoryMb = 4096,
            JavaMode = "auto",
            JvmArgs = ["-Dglobal=true"],
            WindowWidth = 854,
            WindowHeight = 480,
            FullScreen = false,
        };

        var service = new InstanceSettingsService(config);
        service.Save(
            "current",
            "Test",
            new VersionOverride
            {
                MinMemoryMb = 2048,
                JavaMode = "manual",
                JavaPath = @"C:\Java\bin\java.exe",
                JvmArgs = ["-Dinstance=true"],
                WindowWidth = 1280,
                FullScreen = true,
            });

        var effective = service.Resolve(global, "current", "Test");

        Assert.Equal(2048, effective.MinMemoryMb);
        Assert.Equal(4096, effective.MaxMemoryMb);
        Assert.Equal("manual", effective.JavaMode);
        Assert.Equal(@"C:\Java\bin\java.exe", effective.JavaPath);
        Assert.Equal(["-Dinstance=true"], effective.JvmArgs);
        Assert.Equal(1280, effective.WindowWidth);
        Assert.Equal(480, effective.WindowHeight);
        Assert.True(effective.FullScreen);
        Assert.True(service.HasOverride("current", "Test"));
    }

    [Fact]
    public void Save_with_an_empty_override_removes_the_instance_entry()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(Path.Combine(temp.Path, "data"));
        var service = new InstanceSettingsService(new ConfigService(paths));

        service.Save("current", "Test", new VersionOverride { MaxMemoryMb = 2048 });
        Assert.True(service.HasOverride("current", "Test"));

        service.Save("current", "Test", new VersionOverride());
        Assert.False(service.HasOverride("current", "Test"));
    }

    [Fact]
    public void IsolationStore_persists_and_removes_instance_modes()
    {
        using var temp = new TempDirectory();
        var store = new IsolationStore(Path.Combine(temp.Path, "isolation.json"));

        store.Set("current", "Test", "on");
        Assert.Equal("on", store.Get("current", "Test"));

        store.Set("current", "Test", "off");
        Assert.Equal("off", store.Get("current", "Test"));

        store.Remove("current", "Test");
        Assert.Null(store.Get("current", "Test"));
    }
}

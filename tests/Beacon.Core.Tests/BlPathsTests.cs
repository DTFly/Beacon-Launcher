using Beacon.Core.Configuration;

namespace Beacon.Core.Tests;

public sealed class BlPathsTests
{
    [Fact]
    public void Default_root_is_next_to_launcher()
    {
        var expected = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, BlPaths.DirectoryName));

        Assert.Equal(expected, new BlPaths().Root);
    }

    [Fact]
    public void EnsureCreated_creates_expected_directories()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(temp.Path);

        paths.EnsureCreated();

        Assert.True(Directory.Exists(paths.Root));
        Assert.True(Directory.Exists(paths.CacheDirectory));
        Assert.True(Directory.Exists(paths.MetadataCacheDirectory));
        Assert.True(Directory.Exists(paths.LogsDirectory));
        Assert.True(Directory.Exists(paths.RuntimeDirectory));
        Assert.True(Directory.Exists(paths.UpdateDirectory));
        Assert.Equal(Path.Combine(paths.CacheDirectory, "isolation.json"), paths.IsolationFile);
        Assert.Equal(Path.Combine(paths.Root, "tokens.bin"), paths.TokensFile);
    }

    [Fact]
    public void TryMigrateDirectory_moves_contents_and_removes_source()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "appdata", ".bl");
        var destination = Path.Combine(temp.Path, "launcher", ".bl");
        var cache = Path.Combine(source, "cache");

        Directory.CreateDirectory(cache);
        Directory.CreateDirectory(Path.Combine(source, "empty"));
        File.WriteAllText(Path.Combine(source, "config.json"), "{}");
        File.WriteAllText(Path.Combine(cache, "probe.txt"), "hello");

        Assert.True(BlPaths.TryMigrateDirectory(source, destination));

        Assert.False(Directory.Exists(source));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(destination, "config.json")));
        Assert.Equal(
            "hello",
            File.ReadAllText(Path.Combine(destination, "cache", "probe.txt")));
        Assert.True(Directory.Exists(Path.Combine(destination, "empty")));
    }

    [Fact]
    public void TryMigrateDirectory_keeps_source_when_destination_exists()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "legacy");
        var destination = Path.Combine(temp.Path, "current");

        Directory.CreateDirectory(source);
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(source, "probe.txt"), "legacy");
        File.WriteAllText(Path.Combine(destination, "probe.txt"), "current");

        Assert.False(BlPaths.TryMigrateDirectory(source, destination));

        Assert.True(Directory.Exists(source));
        Assert.Equal(
            "current",
            File.ReadAllText(Path.Combine(destination, "probe.txt")));
    }

    [Fact]
    public void TryHideDirectory_hides_only_the_target()
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, ".bl");
        var child = Path.Combine(root, "config.json");

        Directory.CreateDirectory(root);
        File.WriteAllText(child, "{}");

        try
        {
            Assert.True(BlPaths.TryHideDirectory(root));
            Assert.True((File.GetAttributes(root) & FileAttributes.Hidden) != 0);
            Assert.True((File.GetAttributes(child) & FileAttributes.Hidden) == 0);
        }
        finally
        {
            File.SetAttributes(root, File.GetAttributes(root) & ~FileAttributes.Hidden);
        }
    }
}

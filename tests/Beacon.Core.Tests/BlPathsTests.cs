using Beacon.Core.Configuration;

namespace Beacon.Core.Tests;

public sealed class BlPathsTests
{
    [Fact]
    public void Default_root_is_appdata_dot_bl()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            ".bl");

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
}

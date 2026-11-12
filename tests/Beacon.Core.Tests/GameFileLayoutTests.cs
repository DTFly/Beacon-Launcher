using Beacon.Core.Launching;

namespace Beacon.Core.Tests;

public sealed class GameFileLayoutTests
{
    [Fact]
    public void CombineUnder_rejects_paths_that_escape_the_root()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "libraries");

        Assert.Null(GameFileLayout.CombineUnder(root, "../outside.jar"));
        Assert.Null(GameFileLayout.CombineUnder(root, "sub/../../outside.jar"));
        Assert.Null(GameFileLayout.CombineUnder(root, Path.Combine(temp.Path, "absolute.jar")));

        var inside = GameFileLayout.CombineUnder(root, "sub/file.jar");
        Assert.NotNull(inside);
        Assert.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, inside);
    }

    [Theory]
    [InlineData("30", true)]
    [InlineData("client-1.12.xml", true)]
    [InlineData("..", false)]
    [InlineData("../30", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSafeFileId_only_accepts_a_single_file_name(string? value, bool expected)
    {
        Assert.Equal(expected, GameFileLayout.IsSafeFileId(value));
    }

    [Theory]
    [InlineData("1.20.1", "1.20.1")]
    [InlineData("1.20.1.jar", "1.20.1")]
    [InlineData("../1.20.1", null)]
    [InlineData("sub/1.20.1", null)]
    [InlineData("", null)]
    public void NormalizeJarName_rejects_directory_components(string? value, string? expected)
    {
        Assert.Equal(expected, GameFileLayout.NormalizeJarName(value));
    }
}

using System.Text;
using Beacon.Core.Files;

namespace Beacon.Core.Tests;

public sealed class FileIntegrityTests
{
    private const string HelloSha1 = "aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d";

    [Fact]
    public void Matches_checks_size_and_sha1()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "hello.txt");
        File.WriteAllText(path, "hello", new UTF8Encoding(false));

        Assert.True(FileIntegrity.Matches(path, 5, HelloSha1));
        Assert.True(FileIntegrity.Matches(path, null, HelloSha1));
        Assert.True(FileIntegrity.Matches(path, 5, null));
        Assert.False(FileIntegrity.Matches(path, 6, HelloSha1));
        Assert.False(FileIntegrity.Matches(path, 5, new string('0', 40)));
        Assert.False(FileIntegrity.Matches(Path.Combine(temp.Path, "missing.txt"), null, null));
    }

    [Fact]
    public async Task MatchesAsync_checks_size_and_sha1()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "hello.txt");
        await File.WriteAllTextAsync(
            path,
            "hello",
            new UTF8Encoding(false),
            TestContext.Current.CancellationToken);

        Assert.True(await FileIntegrity.MatchesAsync(
            path, 5, HelloSha1, TestContext.Current.CancellationToken));
        Assert.False(await FileIntegrity.MatchesAsync(
            path, 6, HelloSha1, TestContext.Current.CancellationToken));
        Assert.False(await FileIntegrity.MatchesAsync(
            path, 5, new string('f', 40), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d", true)]
    [InlineData("AAF4C61DDCC5E8A2DABEDE0F3B482CD9AEA9434D", true)]
    [InlineData("aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434", false)]
    [InlineData("aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434z", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSha1_validates_hex_digest(string? value, bool expected)
    {
        Assert.Equal(expected, FileIntegrity.IsSha1(value));
    }
}

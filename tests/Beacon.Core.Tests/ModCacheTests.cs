using Beacon.Core.Mods;

namespace Beacon.Core.Tests;

public sealed class ModCacheTests
{
    [Fact]
    public async Task Search_results_survive_a_new_cache_instance()
    {
        using var temp = new TempDirectory();
        var project = new ModProject(
            ModSource.Modrinth,
            "project-id",
            "test-mod",
            "Test Mod",
            "A test mod.",
            "author",
            1234,
            DateTimeOffset.UtcNow,
            new[] { "fabric" },
            "https://example.com/icon.png");
        var result = new ModSearchResult(new List<ModProject> { project }, 42);

        await new ModCache(temp.Path)
            .SetAsync(
                "search-key",
                result,
                TimeSpan.FromMinutes(1),
                TestContext.Current.CancellationToken);

        var loaded = await new ModCache(temp.Path)
            .GetAsync<ModSearchResult>(
                "search-key",
                TestContext.Current.CancellationToken);

        Assert.NotNull(loaded);
        Assert.Equal(42, loaded.TotalCount);
        var loadedProject = Assert.Single(loaded.Projects);
        Assert.Equal("Test Mod", loadedProject.Name);
        Assert.Equal("fabric", Assert.Single(loadedProject.Categories));
    }

    [Fact]
    public async Task File_pages_survive_a_new_cache_instance()
    {
        using var temp = new TempDirectory();
        var file = new ModFile(
            ModSource.CurseForge,
            "123",
            "456",
            "Test File",
            "test-file.jar",
            1,
            DateTimeOffset.UtcNow,
            2048,
            "sha1",
            new[] { "1.21.1", "Fabric" },
            new[] { "Fabric" },
            null);
        var page = new ModFilePage(new List<ModFile> { file }, 1);

        await new ModCache(temp.Path)
            .SetAsync(
                "files-key",
                page,
                TimeSpan.FromMinutes(1),
                TestContext.Current.CancellationToken);

        var loaded = await new ModCache(temp.Path)
            .GetAsync<ModFilePage>(
                "files-key",
                TestContext.Current.CancellationToken);

        Assert.NotNull(loaded);
        Assert.Equal(1, loaded.TotalCount);
        var loadedFile = Assert.Single(loaded.Files);
        Assert.Equal("test-file.jar", loadedFile.FileName);
        Assert.Equal(2, loadedFile.GameVersions.Count);
        Assert.Equal("Fabric", Assert.Single(loadedFile.Loaders));
    }
}

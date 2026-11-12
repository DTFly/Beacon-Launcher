using Beacon.Core.Configuration;
using Beacon.Core.GameFolders;

namespace Beacon.Core.Tests;

public sealed class GameFolderServiceTests
{
    [Fact]
    public void GetFolders_includes_current_and_official()
    {
        using var temp = new TempDirectory();
        var service = CreateService(temp, out _, out _, out var launcherDirectory, out var officialDirectory);

        var folders = service.GetFolders();

        Assert.Equal(2, folders.Count);
        Assert.True(Directory.Exists(Path.Combine(launcherDirectory, ".minecraft")));
        Assert.True(Directory.Exists(officialDirectory));
        Assert.Equal(GameFolder.CurrentId, folders[0].Id);
        Assert.Equal(GameFolder.OfficialId, folders[1].Id);
        Assert.All(folders, folder => Assert.True(folder.Exists));
    }

    [Fact]
    public void Add_select_and_remove_custom()
    {
        using var temp = new TempDirectory();
        var service = CreateService(temp, out var configService, out var paths, out _, out _);
        var customPath = Path.Combine(temp.Path, "custom");
        Directory.CreateDirectory(customPath);

        var added = service.AddCustom(customPath, "My Pack");
        Assert.Equal(GameFolderKind.Custom, added.Kind);
        Assert.Equal(3, service.GetFolders().Count);

        var selected = service.Select(customPath);
        Assert.Equal(added.Id, selected.Id);
        Assert.Equal(added.Id, configService.LoadOrCreate().SelectedFolderId);

        Assert.True(service.RemoveCustom(added.Id));
        Assert.Empty(configService.LoadOrCreate().Folders);
        Assert.Equal(GameFolder.CurrentId, service.GetSelectedFolder()?.Id);
        Assert.True(Directory.Exists(paths.Root));
    }

    [Fact]
    public void Duplicate_custom_folder_is_rejected()
    {
        using var temp = new TempDirectory();
        var service = CreateService(temp, out _, out _, out _, out _);
        var customPath = Path.Combine(temp.Path, "custom");
        Directory.CreateDirectory(customPath);

        service.AddCustom(customPath);

        Assert.Throws<GameFolderException>(() => service.AddCustom(customPath + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void Missing_selected_custom_falls_back()
    {
        using var temp = new TempDirectory();
        var service = CreateService(temp, out var configService, out _, out _, out _);
        var customPath = Path.Combine(temp.Path, "custom");
        Directory.CreateDirectory(customPath);
        var added = service.AddCustom(customPath);
        service.Select(added.Id);

        Directory.Delete(customPath, recursive: true);

        var folder = service.GetSelectedFolder();
        Assert.NotNull(folder);
        Assert.Equal(GameFolder.CurrentId, folder.Id);
        Assert.Equal(GameFolder.CurrentId, configService.LoadOrCreate().SelectedFolderId);
        Assert.Contains(service.GetFolders(), f => f.Id == added.Id && !f.Exists);
    }

    [Fact]
    public void Invalid_custom_path_is_rejected()
    {
        using var temp = new TempDirectory();
        var service = CreateService(temp, out _, out _, out _, out _);

        Assert.Throws<GameFolderException>(() =>
            service.AddCustom(Path.Combine(temp.Path, "does-not-exist")));
    }

    [Fact]
    public void Missing_official_folder_is_listed_but_not_selected()
    {
        using var temp = new TempDirectory();
        var missingOfficial = Path.Combine(temp.Path, "missing-official");
        var service = CreateService(temp, out var configService, out _, out _, out _, missingOfficial);

        var folders = service.GetFolders();
        var official = folders.Single(f => f.Id == GameFolder.OfficialId);
        Assert.False(official.Exists);
        Assert.Equal(GameFolder.CurrentId, service.GetSelectedFolder()?.Id);
        Assert.Equal(GameFolder.CurrentId, configService.LoadOrCreate().SelectedFolderId);
    }

    private static GameFolderService CreateService(
        TempDirectory temp,
        out ConfigService configService,
        out BlPaths paths,
        out string launcherDirectory,
        out string officialDirectory,
        string? officialOverride = null)
    {
        paths = new BlPaths(Path.Combine(temp.Path, "data"));
        configService = new ConfigService(paths);
        launcherDirectory = Path.Combine(temp.Path, "launcher");
        officialDirectory = officialOverride ?? Path.Combine(temp.Path, "official");
        Directory.CreateDirectory(launcherDirectory);
        if (officialOverride is null)
            Directory.CreateDirectory(officialDirectory);
        return new GameFolderService(paths, configService, launcherDirectory, officialDirectory);
    }
}

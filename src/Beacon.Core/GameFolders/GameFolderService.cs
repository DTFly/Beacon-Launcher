using Beacon.Core.Configuration;

namespace Beacon.Core.GameFolders;

public sealed class GameFolderService
{
    private readonly ConfigService _configService;
    private readonly string _launcherDirectory;
    private readonly string _officialDirectory;

    public GameFolderService(
        BlPaths paths,
        ConfigService configService,
        string? launcherDirectory = null,
        string? officialDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
        _launcherDirectory = PathKeys.Normalize(launcherDirectory ?? AppContext.BaseDirectory);
        _officialDirectory = ResolveOfficialDirectory(officialDirectory);
    }

    public string CurrentPath => PathKeys.Normalize(Path.Combine(_launcherDirectory, ".minecraft"));

    public IReadOnlyList<GameFolder> GetFolders()
    {
        var config = _configService.LoadOrCreate();
        var folders = new List<GameFolder>();

        var currentPath = CurrentPath;
        string? currentError = null;
        try
        {
            Directory.CreateDirectory(currentPath);
        }
        catch (Exception ex) when (IsFileSystemException(ex))
        {
            currentError = $"无法创建或访问当前文件夹：{ex.Message}";
        }

        folders.Add(new GameFolder
        {
            Id = GameFolder.CurrentId,
            Name = "当前文件夹",
            Path = currentPath,
            Kind = GameFolderKind.Current,
            Exists = currentError is null && Directory.Exists(currentPath),
            Error = currentError,
        });

        folders.Add(new GameFolder
        {
            Id = GameFolder.OfficialId,
            Name = "标准游戏文件夹",
            Path = _officialDirectory,
            Kind = GameFolderKind.Official,
            Exists = Directory.Exists(_officialDirectory),
        });

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            currentPath,
            _officialDirectory,
        };

        foreach (var custom in config.Folders.Where(f => f.Kind == GameFolderKind.Custom))
        {
            var path = PathKeys.TryNormalize(custom.Path);
            if (path is null)
            {
                folders.Add(new GameFolder
                {
                    Id = custom.Id.ToString("N"),
                    Name = string.IsNullOrWhiteSpace(custom.Name) ? custom.Path : custom.Name,
                    Path = custom.Path,
                    Kind = GameFolderKind.Custom,
                    Exists = false,
                    Error = "路径无效。",
                });
                continue;
            }

            // A custom folder pointing at the current/official folder is redundant.
            if (!seenPaths.Add(path))
                continue;

            var exists = Directory.Exists(path);
            folders.Add(new GameFolder
            {
                Id = custom.Id.ToString("N"),
                Name = string.IsNullOrWhiteSpace(custom.Name) ? GetDefaultName(path) : custom.Name,
                Path = path,
                Kind = GameFolderKind.Custom,
                Exists = exists,
                Error = exists ? null : "路径不存在或无法访问。",
            });
        }

        return folders
            .OrderBy(f => f.Kind)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public GameFolder? FindFolder(string idOrPath)
    {
        var folders = GetFolders();
        return Find(folders, idOrPath);
    }

    public GameFolder? GetSelectedFolder()
    {
        var config = _configService.LoadOrCreate();
        var folders = GetFolders();
        var selected = Find(folders, config.SelectedFolderId);
        if (selected is { Exists: true })
            return selected;

        var fallback = folders.FirstOrDefault(f => f.Exists && f.Kind == GameFolderKind.Current)
            ?? folders.FirstOrDefault(f => f.Exists && f.Kind == GameFolderKind.Official)
            ?? folders.FirstOrDefault(f => f.Exists && f.Kind == GameFolderKind.Custom);

        if (fallback is not null && !string.Equals(config.SelectedFolderId, fallback.Id, StringComparison.Ordinal))
        {
            config.SelectedFolderId = fallback.Id;
            _configService.Save(config);
        }

        return fallback;
    }

    public GameFolder Select(string idOrPath)
    {
        var folder = FindFolder(idOrPath)
            ?? throw new GameFolderException($"找不到游戏文件夹：{idOrPath}");

        if (!folder.Exists)
            throw new GameFolderException($"游戏文件夹不可用：{folder.Path}", folder.Path);

        var config = _configService.LoadOrCreate();
        config.SelectedFolderId = folder.Id;

        if (folder.Kind == GameFolderKind.Custom &&
            Guid.TryParse(folder.Id, out var folderId))
        {
            var entry = config.Folders.FirstOrDefault(f => f.Id == folderId);
            if (entry is not null)
                entry.LastUsedUtc = DateTimeOffset.UtcNow;
        }

        _configService.Save(config);
        return folder;
    }

    public GameFolder AddCustom(string path, string? name = null)
    {
        string normalized;
        try
        {
            normalized = PathKeys.Normalize(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            throw new GameFolderException($"路径无效：{path}", path, ex);
        }

        if (!Directory.Exists(normalized))
            throw new GameFolderException($"文件夹不存在：{normalized}", normalized);

        var folders = GetFolders();
        if (folders.Any(f => PathKeys.Equals(f.Path, normalized)))
            throw new GameFolderException($"这个文件夹已经在列表里：{normalized}", normalized);

        var config = _configService.LoadOrCreate();
        var entry = new GameFolderConfig
        {
            Id = Guid.NewGuid(),
            Name = string.IsNullOrWhiteSpace(name) ? GetDefaultName(normalized) : name.Trim(),
            Path = normalized,
            Kind = GameFolderKind.Custom,
            LastUsedUtc = DateTimeOffset.UtcNow,
        };

        config.Folders.Add(entry);
        _configService.Save(config);

        return new GameFolder
        {
            Id = entry.Id.ToString("N"),
            Name = entry.Name,
            Path = entry.Path,
            Kind = GameFolderKind.Custom,
            Exists = true,
        };
    }

    public bool RemoveCustom(string idOrPath)
    {
        var config = _configService.LoadOrCreate();
        var entry = config.Folders.FirstOrDefault(f =>
            f.Kind == GameFolderKind.Custom &&
            (string.Equals(f.Id.ToString("N"), idOrPath, StringComparison.OrdinalIgnoreCase) ||
             PathKeys.Equals(f.Path, idOrPath)));

        if (entry is null)
            return false;

        config.Folders.Remove(entry);

        if (string.Equals(config.SelectedFolderId, entry.Id.ToString("N"), StringComparison.OrdinalIgnoreCase))
            config.SelectedFolderId = null;

        _configService.Save(config);
        return true;
    }

    private static GameFolder? Find(IReadOnlyList<GameFolder> folders, string? idOrPath)
    {
        if (string.IsNullOrWhiteSpace(idOrPath))
            return null;

        var byId = folders.FirstOrDefault(f => string.Equals(f.Id, idOrPath, StringComparison.OrdinalIgnoreCase));
        if (byId is not null)
            return byId;

        return folders.FirstOrDefault(f => PathKeys.Equals(f.Path, idOrPath));
    }

    private static string ResolveOfficialDirectory(string? officialDirectory)
    {
        if (!string.IsNullOrWhiteSpace(officialDirectory))
            return PathKeys.Normalize(officialDirectory);

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
            throw new InvalidOperationException("无法定位 %APPDATA% 目录。");

        return PathKeys.Normalize(Path.Combine(appData, ".minecraft"));
    }

    private static string GetDefaultName(string path)
    {
        var name = new DirectoryInfo(path).Name;
        return string.IsNullOrWhiteSpace(name) ? path : name;
    }

    private static bool IsFileSystemException(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;
}

namespace Beacon.Core.Configuration;

public sealed class BlPaths
{
    public const string DirectoryName = ".bl";

    private readonly string? _legacyRoot;
    private bool _migrationAttempted;

    public string Root { get; }
    public string ConfigFile => Path.Combine(Root, "config.json");
    public string AccountsFile => Path.Combine(Root, "accounts.json");
    public string TokensFile => Path.Combine(Root, "tokens.bin");
    public string CacheDirectory => Path.Combine(Root, "cache");
    public string IsolationFile => Path.Combine(CacheDirectory, "isolation.json");
    public string MetadataCacheDirectory => Path.Combine(CacheDirectory, "metadata");
    public string ClientJarCacheDirectory => Path.Combine(CacheDirectory, "client-jars");
    public string InstanceMetadataDirectory => Path.Combine(CacheDirectory, "instances");
    public string ContentIconCacheDirectory => Path.Combine(CacheDirectory, "content-icons");
    public string ModCacheDirectory => Path.Combine(CacheDirectory, "mod-cache");
    public string TempDirectory => Path.Combine(CacheDirectory, "temp");
    public string NativesDirectory => Path.Combine(CacheDirectory, "natives");
    public string LogsDirectory => Path.Combine(Root, "logs");
    public string RuntimeDirectory => Path.Combine(Root, "runtime");
    public string UpdateDirectory => Path.Combine(Root, "update");

    public BlPaths(string? root = null)
    {
        if (!string.IsNullOrWhiteSpace(root))
        {
            Root = Path.GetFullPath(root);
            return;
        }

        var overrideRoot = Environment.GetEnvironmentVariable("BEACON_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(overrideRoot))
        {
            Root = Path.GetFullPath(overrideRoot);
            return;
        }

        Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, DirectoryName));
        _legacyRoot = GetLegacyRoot();
    }

    public static string GetDefaultRoot()
    {
        // Test/dev hook. Production stores .bl next to the launcher.
        var overrideRoot = Environment.GetEnvironmentVariable("BEACON_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(overrideRoot))
            return Path.GetFullPath(overrideRoot);

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, DirectoryName));
    }

    /// <summary>旧版本的 mod-icons 实际存的是所有下载分类的图标，迁移到 content-icons。</summary>
    private void MigrateIconCacheIfNeeded()
    {
        try
        {
            var legacy = Path.Combine(CacheDirectory, "mod-icons");
            if (!Directory.Exists(legacy) || Directory.Exists(ContentIconCacheDirectory))
                return;

            Directory.Move(legacy, ContentIconCacheDirectory);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void EnsureCreated()
    {
        MigrateLegacyDataIfNeeded();

        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(CacheDirectory);
        MigrateIconCacheIfNeeded();
        Directory.CreateDirectory(MetadataCacheDirectory);
        Directory.CreateDirectory(ClientJarCacheDirectory);
        Directory.CreateDirectory(InstanceMetadataDirectory);
        Directory.CreateDirectory(ContentIconCacheDirectory);
        Directory.CreateDirectory(ModCacheDirectory);
        Directory.CreateDirectory(TempDirectory);
        Directory.CreateDirectory(NativesDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(RuntimeDirectory);
        Directory.CreateDirectory(UpdateDirectory);

        // 只隐藏 .bl 目录本身；内部文件保持正常可见、可读写。
        if (_legacyRoot is not null)
            TryHideDirectory(Root);
    }

    private void MigrateLegacyDataIfNeeded()
    {
        if (_migrationAttempted)
            return;

        _migrationAttempted = true;

        if (_legacyRoot is null || Directory.Exists(Root))
            return;

        TryMigrateDirectory(_legacyRoot, Root);
    }

    internal static bool TryMigrateDirectory(string source, string destination)
    {
        if (string.IsNullOrWhiteSpace(source) ||
            string.IsNullOrWhiteSpace(destination))
        {
            return false;
        }

        source = Path.GetFullPath(source);
        destination = Path.GetFullPath(destination);

        if (PathsEqual(source, destination) ||
            Directory.Exists(destination) ||
            !Directory.Exists(source))
        {
            return false;
        }

        string? staging = null;
        try
        {
            var parent = Path.GetDirectoryName(destination);
            if (string.IsNullOrEmpty(parent))
                return false;

            Directory.CreateDirectory(parent);
            staging = Path.Combine(
                parent,
                DirectoryName + ".migrating-" + Guid.NewGuid().ToString("N"));

            CopyDirectory(source, staging);
            TryHideDirectory(staging);

            // Another launcher instance may have completed the migration first.
            if (Directory.Exists(destination))
                return false;

            Directory.Move(staging, destination);
            staging = null;

            // 数据已完整复制到新位置，旧目录可以清理；失败时保留旧数据。
            TryDeleteDirectory(source);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
        finally
        {
            if (staging is not null)
                TryDeleteDirectory(staging);
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var directory in Directory.EnumerateDirectories(
                     source,
                     "*",
                     SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, directory);
            Directory.CreateDirectory(Path.Combine(destination, relative));
        }

        foreach (var file in Directory.EnumerateFiles(
                     source,
                     "*",
                     SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var target = Path.Combine(destination, relative);
            var targetDirectory = Path.GetDirectoryName(target);

            if (!string.IsNullOrEmpty(targetDirectory))
                Directory.CreateDirectory(targetDirectory);

            File.Copy(file, target, overwrite: false);
        }
    }

    internal static bool TryHideDirectory(string path)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Hidden) == 0)
                File.SetAttributes(path, attributes | FileAttributes.Hidden);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 迁移完成后清理旧目录失败不影响新目录使用。
        }
    }

    private static string? GetLegacyRoot()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrWhiteSpace(appData)
            ? null
            : Path.GetFullPath(Path.Combine(appData, DirectoryName));
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(left),
            Path.TrimEndingDirectorySeparator(right),
            OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);
}

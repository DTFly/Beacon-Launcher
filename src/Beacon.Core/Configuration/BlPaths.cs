namespace Beacon.Core.Configuration;

public sealed class BlPaths
{
    public const string DirectoryName = ".bl";

    public string Root { get; }
    public string ConfigFile => Path.Combine(Root, "config.json");
    public string AccountsFile => Path.Combine(Root, "accounts.json");
    public string TokensFile => Path.Combine(Root, "tokens.bin");
    public string CacheDirectory => Path.Combine(Root, "cache");
    public string IsolationFile => Path.Combine(CacheDirectory, "isolation.json");
    public string MetadataCacheDirectory => Path.Combine(CacheDirectory, "metadata");
    public string ClientJarCacheDirectory => Path.Combine(CacheDirectory, "client-jars");
    public string InstanceMetadataDirectory => Path.Combine(CacheDirectory, "instances");
    public string ModIconCacheDirectory => Path.Combine(CacheDirectory, "mod-icons");
    public string ModCacheDirectory => Path.Combine(CacheDirectory, "mod-cache");
    public string TempDirectory => Path.Combine(CacheDirectory, "temp");
    public string NativesDirectory => Path.Combine(CacheDirectory, "natives");
    public string LogsDirectory => Path.Combine(Root, "logs");
    public string RuntimeDirectory => Path.Combine(Root, "runtime");
    public string UpdateDirectory => Path.Combine(Root, "update");

    public BlPaths(string? root = null)
    {
        Root = Path.GetFullPath(root ?? GetDefaultRoot());
    }

    public static string GetDefaultRoot()
    {
        // Test/dev hook. Production still defaults to %APPDATA%\.bl.
        var overrideRoot = Environment.GetEnvironmentVariable("BEACON_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(overrideRoot))
            return overrideRoot;

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
            throw new InvalidOperationException("无法定位 %APPDATA% 目录。");

        return Path.Combine(appData, DirectoryName);
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(CacheDirectory);
        Directory.CreateDirectory(MetadataCacheDirectory);
        Directory.CreateDirectory(ClientJarCacheDirectory);
        Directory.CreateDirectory(InstanceMetadataDirectory);
        Directory.CreateDirectory(ModIconCacheDirectory);
        Directory.CreateDirectory(ModCacheDirectory);
        Directory.CreateDirectory(TempDirectory);
        Directory.CreateDirectory(NativesDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(RuntimeDirectory);
        Directory.CreateDirectory(UpdateDirectory);
    }
}

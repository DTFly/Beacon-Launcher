namespace Beacon.Core.Configuration;

public sealed class LauncherConfig
{
    public int SchemaVersion { get; set; } = 1;
    public List<GameFolderConfig> Folders { get; set; } = [];
    public string? SelectedFolderId { get; set; }
    public Dictionary<string, string> LastVersionByFolder { get; set; } = new(StringComparer.Ordinal);
    public GlobalSettings Global { get; set; } = new();
    public Dictionary<string, VersionOverride> VersionOverrides { get; set; } = new(StringComparer.Ordinal);

    /// <summary>启动器主窗口宽度；0 表示尚未保存过。</summary>
    public double LauncherWindowWidth { get; set; }

    /// <summary>启动器主窗口高度；0 表示尚未保存过。</summary>
    public double LauncherWindowHeight { get; set; }
}

public enum GameFolderKind
{
    Current,
    Official,
    Custom,
}

public sealed class GameFolderConfig
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public GameFolderKind Kind { get; set; }
    public DateTimeOffset LastUsedUtc { get; set; }
}

public sealed class GlobalSettings
{
    public int MinMemoryMb { get; set; } = 512;
    public int MaxMemoryMb { get; set; } = 4096;
    public string JavaMode { get; set; } = "auto";
    public string? JavaPath { get; set; }
    public List<string> JvmArgs { get; set; } = [];
    public string IsolationMode { get; set; } = IsolationPolicy.Modded;
    public int WindowWidth { get; set; } = 854;
    public int WindowHeight { get; set; } = 480;
    public bool FullScreen { get; set; }
    public string Mirror { get; set; } = "auto";
}

public sealed class VersionOverride
{
    public int? MinMemoryMb { get; set; }
    public int? MaxMemoryMb { get; set; }
    public string? JavaMode { get; set; }
    public string? JavaPath { get; set; }
    public List<string>? JvmArgs { get; set; }
    public int? WindowWidth { get; set; }
    public int? WindowHeight { get; set; }
    public bool? FullScreen { get; set; }
}

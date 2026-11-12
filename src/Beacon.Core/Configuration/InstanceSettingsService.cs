namespace Beacon.Core.Configuration;

public sealed class InstanceSettingsService
{
    private readonly ConfigService _configService;

    public InstanceSettingsService(ConfigService configService)
    {
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
    }

    public static string Key(string folderId, string versionName) =>
        $"{folderId}/{versionName}";

    public VersionOverride? Get(string folderId, string versionName)
    {
        var config = _configService.LoadOrCreate();
        return config.VersionOverrides.TryGetValue(Key(folderId, versionName), out var settings)
            ? settings
            : null;
    }

    public bool HasOverride(string folderId, string versionName)
    {
        var settings = Get(folderId, versionName);
        return settings is not null && !IsEmpty(settings);
    }

    public void Save(string folderId, string versionName, VersionOverride? settings)
    {
        var config = _configService.LoadOrCreate();
        var key = Key(folderId, versionName);

        if (settings is null || IsEmpty(settings))
            config.VersionOverrides.Remove(key);
        else
            config.VersionOverrides[key] = settings;

        _configService.Save(config);
    }

    public GlobalSettings Resolve(GlobalSettings global, string folderId, string versionName)
    {
        ArgumentNullException.ThrowIfNull(global);

        var effective = new GlobalSettings
        {
            MinMemoryMb = global.MinMemoryMb,
            MaxMemoryMb = global.MaxMemoryMb,
            JavaMode = global.JavaMode,
            JavaPath = global.JavaPath,
            JvmArgs = global.JvmArgs.ToList(),
            IsolationMode = global.IsolationMode,
            WindowWidth = global.WindowWidth,
            WindowHeight = global.WindowHeight,
            FullScreen = global.FullScreen,
            Mirror = global.Mirror,
        };

        var settings = Get(folderId, versionName);
        if (settings is null)
            return effective;

        if (settings.MinMemoryMb is { } min)
            effective.MinMemoryMb = min;

        if (settings.MaxMemoryMb is { } max)
            effective.MaxMemoryMb = max;

        if (!string.IsNullOrWhiteSpace(settings.JavaMode))
            effective.JavaMode = GlobalSettingsService.NormalizeJavaMode(settings.JavaMode);

        if (!string.IsNullOrWhiteSpace(settings.JavaPath))
            effective.JavaPath = settings.JavaPath;

        if (settings.JvmArgs is { } jvmArgs)
            effective.JvmArgs = jvmArgs.ToList();

        if (settings.WindowWidth is { } width)
            effective.WindowWidth = width;

        if (settings.WindowHeight is { } height)
            effective.WindowHeight = height;

        if (settings.FullScreen is { } fullScreen)
            effective.FullScreen = fullScreen;

        return effective;
    }

    private static bool IsEmpty(VersionOverride settings) =>
        settings.MinMemoryMb is null &&
        settings.MaxMemoryMb is null &&
        string.IsNullOrWhiteSpace(settings.JavaMode) &&
        string.IsNullOrWhiteSpace(settings.JavaPath) &&
        settings.JvmArgs is null &&
        settings.WindowWidth is null &&
        settings.WindowHeight is null &&
        settings.FullScreen is null;
}

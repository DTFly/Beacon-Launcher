namespace Beacon.Core.Configuration;

public sealed class SettingsException : Exception
{
    public SettingsException(string message) : base(message)
    {
    }
}

public sealed class GlobalSettingsService
{
    private readonly ConfigService _configService;

    public GlobalSettingsService(ConfigService configService)
    {
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
    }

    public GlobalSettings Get() => _configService.LoadOrCreate().Global;

    public void Save(GlobalSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Normalize(settings);
        Validate(settings);

        var config = _configService.LoadOrCreate();
        config.Global = settings;
        _configService.Save(config);
    }

    public static void Normalize(GlobalSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        settings.JavaMode = NormalizeJavaMode(settings.JavaMode);
        settings.IsolationMode = NormalizeIsolationMode(settings.IsolationMode);
        settings.Mirror = NormalizeMirror(settings.Mirror);

        if (!string.IsNullOrWhiteSpace(settings.JavaPath))
        {
            var normalized = Java.JavaScanner.NormalizeJavaExecutable(settings.JavaPath);
            if (normalized is not null)
                settings.JavaPath = normalized;
            else
                settings.JavaPath = settings.JavaPath.Trim();
        }

        settings.JvmArgs = settings.JvmArgs
            .Where(arg => !string.IsNullOrWhiteSpace(arg))
            .Select(arg => arg.Trim())
            .ToList();
    }

    public static void Validate(GlobalSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.MinMemoryMb < 256 || settings.MinMemoryMb > 65536)
            throw new SettingsException("最小内存必须在 256 到 65536 MB 之间。");

        if (settings.MaxMemoryMb < 256 || settings.MaxMemoryMb > 65536)
            throw new SettingsException("最大内存必须在 256 到 65536 MB 之间。");

        if (settings.MinMemoryMb > settings.MaxMemoryMb)
            throw new SettingsException("最小内存不能大于最大内存。");

        if (settings.WindowWidth < 320 || settings.WindowWidth > 7680)
            throw new SettingsException("窗口宽度必须在 320 到 7680 之间。");

        if (settings.WindowHeight < 240 || settings.WindowHeight > 4320)
            throw new SettingsException("窗口高度必须在 240 到 4320 之间。");

        if (NormalizeJavaMode(settings.JavaMode) == "manual")
        {
            if (string.IsNullOrWhiteSpace(settings.JavaPath))
                throw new SettingsException("手动 Java 模式需要填写 java.exe 路径。");

            if (Java.JavaScanner.NormalizeJavaExecutable(settings.JavaPath) is null)
                throw new SettingsException($"找不到可用的 java.exe：{settings.JavaPath}");
        }

        if (settings.IsolationMode is not (
                IsolationPolicy.Always or
                IsolationPolicy.Modded or
                IsolationPolicy.Never))
        {
            throw new SettingsException($"未知的默认隔离策略：{settings.IsolationMode}");
        }

        if (settings.Mirror is not ("auto" or "official" or "bmclapi"))
            throw new SettingsException($"未知的下载镜像：{settings.Mirror}");
    }

    public static string NormalizeJavaMode(string? mode) =>
        string.Equals(mode?.Trim(), "manual", StringComparison.OrdinalIgnoreCase) ? "manual" : "auto";

    public static string NormalizeIsolationMode(string? mode) => IsolationPolicy.Normalize(mode);

    public static string NormalizeMirror(string? mirror)
    {
        var normalized = mirror?.Trim().ToLowerInvariant() ?? "auto";
        return normalized switch
        {
            "official" => "official",
            "bmcl" or "bmclapi" => "bmclapi",
            _ => "auto",
        };
    }
}

using System.Text.Json;

namespace Beacon.Core.Configuration;

internal sealed class WindowSizeSettings
{
    public double Width { get; set; }

    public double Height { get; set; }
}

/// <summary>
/// 启动器主窗口尺寸。尺寸保存在 config.json 中，不再单独维护 window.json；
/// 旧版本留下的 window.json 会在第一次读取时迁移并删除。
/// </summary>
public sealed class LauncherWindowSizeStore
{
    public const double MinWidth = 800;
    public const double MinHeight = 520;
    public const double MaxWidth = 7680;
    public const double MaxHeight = 4320;

    private static readonly JsonSerializerOptions LegacyJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly ConfigService _configService;
    private readonly string _legacyPath;

    public LauncherWindowSizeStore(BlPaths paths, ConfigService configService)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
        _legacyPath = Path.Combine(paths.Root, "window.json");
    }

    public (double Width, double Height)? Load()
    {
        try
        {
            var config = _configService.LoadOrCreate();
            var width = config.LauncherWindowWidth;
            var height = config.LauncherWindowHeight;

            if ((!IsValid(width) || !IsValid(height)) &&
                TryReadLegacy(out var legacyWidth, out var legacyHeight))
            {
                width = Normalize(legacyWidth, MinWidth, MaxWidth);
                height = Normalize(legacyHeight, MinHeight, MaxHeight);
                config.LauncherWindowWidth = width;
                config.LauncherWindowHeight = height;
                _configService.Save(config);
            }

            DeleteLegacy();

            if (!IsValid(width) || !IsValid(height))
                return null;

            return (
                Normalize(width, MinWidth, MaxWidth),
                Normalize(height, MinHeight, MaxHeight));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       ConfigException or JsonException)
        {
            return null;
        }
    }

    public void Save(double width, double height)
    {
        if (!IsValid(width) || !IsValid(height))
            return;

        try
        {
            var normalizedWidth = Normalize(width, MinWidth, MaxWidth);
            var normalizedHeight = Normalize(height, MinHeight, MaxHeight);
            var config = _configService.LoadOrCreate();
            if (config.LauncherWindowWidth == normalizedWidth &&
                config.LauncherWindowHeight == normalizedHeight)
            {
                return;
            }

            config.LauncherWindowWidth = normalizedWidth;
            config.LauncherWindowHeight = normalizedHeight;
            _configService.Save(config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       ConfigException or JsonException)
        {
            // 窗口尺寸持久化不能阻止关闭窗口。
        }
    }

    private bool TryReadLegacy(out double width, out double height)
    {
        width = 0;
        height = 0;

        if (!File.Exists(_legacyPath))
            return false;

        try
        {
            var json = File.ReadAllText(_legacyPath);
            var settings = JsonSerializer.Deserialize<WindowSizeSettings>(json, LegacyJsonOptions);
            if (settings is null || !IsValid(settings.Width) || !IsValid(settings.Height))
                return false;

            width = settings.Width;
            height = settings.Height;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private void DeleteLegacy()
    {
        try
        {
            if (File.Exists(_legacyPath))
                File.Delete(_legacyPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理失败不影响窗口尺寸读取。
        }
    }

    private static bool IsValid(double value) => double.IsFinite(value) && value > 0;

    private static double Normalize(double value, double min, double max) =>
        Math.Round(Math.Clamp(value, min, max), MidpointRounding.AwayFromZero);
}

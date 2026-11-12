using System.Text.Json;
using Beacon.Core.Configuration;

namespace Beacon.App.Services;

public sealed class WindowSizeSettings
{
    public double Width { get; set; }

    public double Height { get; set; }
}

public sealed class WindowSizeStore
{
    public const double MinWidth = 800;
    public const double MinHeight = 520;
    public const double MaxWidth = 7680;
    public const double MaxHeight = 4320;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string? _path;

    public WindowSizeStore()
    {
        try
        {
            _path = Path.Combine(new BlPaths().Root, "window.json");
        }
        catch (InvalidOperationException)
        {
            _path = null;
        }
    }

    public (double Width, double Height)? Load()
    {
        if (_path is null)
            return null;

        try
        {
            if (!File.Exists(_path))
                return null;

            var settings = JsonSerializer.Deserialize<WindowSizeSettings>(File.ReadAllText(_path));
            if (settings is null ||
                !double.IsFinite(settings.Width) ||
                !double.IsFinite(settings.Height) ||
                settings.Width <= 0 ||
                settings.Height <= 0)
            {
                return null;
            }

            return (
                Normalize(settings.Width, MinWidth, MaxWidth),
                Normalize(settings.Height, MinHeight, MaxHeight));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Save(double width, double height)
    {
        if (_path is null || !double.IsFinite(width) || !double.IsFinite(height))
            return;

        var tempPath = _path + ".tmp";
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var settings = new WindowSizeSettings
            {
                Width = Normalize(width, MinWidth, MaxWidth),
                Height = Normalize(height, MinHeight, MaxHeight),
            };

            File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(tempPath, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Window-size persistence must never prevent closing.
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static double Normalize(double value, double min, double max) =>
        Math.Round(Math.Clamp(value, min, max), MidpointRounding.AwayFromZero);
}

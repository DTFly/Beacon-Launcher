using System.Text;
using System.Text.Json;

namespace Beacon.Core.Configuration;

public sealed class ConfigService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly BlPaths _paths;

    public ConfigService(BlPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public LauncherConfig LoadOrCreate()
    {
        _paths.EnsureCreated();

        if (!File.Exists(_paths.ConfigFile))
        {
            var created = new LauncherConfig();
            Save(created);
            return created;
        }

        try
        {
            var json = File.ReadAllText(_paths.ConfigFile, Encoding.UTF8);
            var config = JsonSerializer.Deserialize(json, ConfigJsonContext.Default.LauncherConfig)
                ?? throw new ConfigException(_paths.ConfigFile, "配置文件为空或格式无效。");

            if (config.SchemaVersion != 1)
                throw new ConfigException(_paths.ConfigFile, $"不支持的配置版本：{config.SchemaVersion}。");

            return config;
        }
        catch (JsonException ex)
        {
            throw new ConfigException(_paths.ConfigFile, $"配置文件损坏：{_paths.ConfigFile}", ex);
        }
    }

    public void Save(LauncherConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _paths.EnsureCreated();

        var json = JsonSerializer.Serialize(config, ConfigJsonContext.Default.LauncherConfig);
        var tempFile = _paths.ConfigFile + ".tmp";

        try
        {
            File.WriteAllText(tempFile, json, Utf8NoBom);

            if (File.Exists(_paths.ConfigFile))
                File.Copy(_paths.ConfigFile, _paths.ConfigFile + ".bak", overwrite: true);

            File.Move(tempFile, _paths.ConfigFile, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    public string Serialize(LauncherConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return JsonSerializer.Serialize(config, ConfigJsonContext.Default.LauncherConfig);
    }

    public LauncherConfig Deserialize(string json)
    {
        return JsonSerializer.Deserialize(json, ConfigJsonContext.Default.LauncherConfig)
            ?? throw new ConfigException(_paths.ConfigFile, "配置 JSON 无效。");
    }
}

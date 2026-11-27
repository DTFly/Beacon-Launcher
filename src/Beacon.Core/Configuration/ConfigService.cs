using System.Text;
using System.Text.Json;
using Beacon.Core.Utilities;

namespace Beacon.Core.Configuration;

public sealed class ConfigService
{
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

            // 旧版本落盘时产生的备份文件，读取成功后清理。
            TryDelete(_paths.ConfigFile + ".bak");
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
        AtomicFile.WriteAllText(_paths.ConfigFile, json);
        TryDelete(_paths.ConfigFile + ".bak");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理失败不应影响配置读写。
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

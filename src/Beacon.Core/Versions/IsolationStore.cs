using System.Text;
using System.Text.Json;

namespace Beacon.Core.Versions;

public sealed class IsolationStore
{
    public const string On = "on";
    public const string Off = "off";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _file;

    public IsolationStore(string file)
    {
        _file = file ?? throw new ArgumentNullException(nameof(file));
    }

    public string FilePath => _file;

    public static string Key(string folderId, string versionName) =>
        $"{folderId}/{versionName}";

    public string? Get(string folderId, string versionName)
    {
        var all = Load();
        return all.TryGetValue(Key(folderId, versionName), out var mode) ? mode : null;
    }

    public void Set(string folderId, string versionName, string mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mode);
        var normalized = mode.Trim().ToLowerInvariant();
        if (normalized is not (On or Off))
            throw new ArgumentException("隔离设置只能是 on 或 off。", nameof(mode));

        var all = new Dictionary<string, string>(Load(), StringComparer.OrdinalIgnoreCase)
        {
            [Key(folderId, versionName)] = normalized,
        };
        Save(all);
    }

    public void SetIsolated(string folderId, string versionName, bool isolated) =>
        Set(folderId, versionName, isolated ? On : Off);

    public void Remove(string folderId, string versionName)
    {
        var all = new Dictionary<string, string>(Load(), StringComparer.OrdinalIgnoreCase);
        if (all.Remove(Key(folderId, versionName)))
            Save(all);
    }

    public IReadOnlyDictionary<string, string> Load()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(_file))
            return result;

        var json = File.ReadAllText(_file, Encoding.UTF8);
        using var document = JsonDocument.Parse(
            json,
            new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new FormatException("isolation.json 根节点必须是对象。");

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                var value = property.Value.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                    result[property.Name] = NormalizeMode(value);
            }
        }

        return result;
    }

    /// <summary>
    /// 兼容旧版写过的 installed/auto 等值：
    /// installed 视为开启，auto 留给扫描器沿用旧的内容判断。
    /// </summary>
    private static string NormalizeMode(string value) =>
        value.Trim().ToLowerInvariant() switch
        {
            "on" or "all" or "isolate" or "installed" => On,
            "off" or "none" or "shared" => Off,
            _ => "auto",
        };

    private void Save(IReadOnlyDictionary<string, string> values)
    {
        var directory = Path.GetDirectoryName(_file);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(
            values.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
            new JsonSerializerOptions { WriteIndented = true });

        var temp = _file + ".tmp";
        try
        {
            File.WriteAllText(temp, json, Utf8NoBom);
            File.Move(temp, _file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}

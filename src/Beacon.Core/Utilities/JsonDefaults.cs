using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Beacon.Core.Utilities;

/// <summary>项目统一的 JSON 序列化选项。</summary>
public static class JsonDefaults
{
    /// <summary>持久化到磁盘、需要给人看的 JSON：缩进且不转义中文。</summary>
    public static JsonSerializerOptions Indented { get; } = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>与 <see cref="Indented"/> 相同，但枚举写为字符串。</summary>
    public static JsonSerializerOptions IndentedWithEnums { get; } = CreateIndentedWithEnums();

    /// <summary>Web API / 缓存使用的 camelCase 选项。</summary>
    public static JsonSerializerOptions Web { get; } = new(JsonSerializerDefaults.Web);

    /// <summary>兼容旧文件时忽略属性名大小写。</summary>
    public static JsonSerializerOptions CaseInsensitive { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static JsonSerializerOptions CreateIndentedWithEnums()
    {
        var options = new JsonSerializerOptions(Indented);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

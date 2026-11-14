using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Beacon.Core.Utilities;

/// <summary>统一的 JSON 字段读取，避免每个客户端各写一套 GetString/GetInt。</summary>
public static class JsonElementReader
{
    public static string? GetString(this JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static string? GetStringOrNumber(this JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
            return null;

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    public static int GetInt(this JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt32(out var number)
            ? number
            : 0;
    }

    public static long GetLong(this JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt64(out var number)
            ? number
            : 0;
    }

    public static int? GetNullableInt(this JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt32(out var number)
            ? number
            : null;
    }

    public static long? GetNullableLong(this JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt64(out var number)
            ? number
            : null;
    }

    public static DateTimeOffset? GetDate(this JsonElement element, string property) =>
        DateTimeOffset.TryParse(
            element.GetString(property),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var value)
            ? value
            : null;

    public static IReadOnlyList<string> GetStringArray(this JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var values) ||
            values.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return values.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString())
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item!)
            .ToList();
    }

    public static bool GetBool(this JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.True;

    public static string? GetIdLike(JsonElement element, string? property = null)
    {
        if (!string.IsNullOrWhiteSpace(property))
        {
            if (!element.TryGetProperty(property, out var nested))
                return null;
            element = nested;
        }

        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Object when element.TryGetProperty("id", out var id) &&
                                      id.ValueKind == JsonValueKind.String => id.GetString(),
            _ => null,
        };
    }
}

public static class JsonObjectReader
{
    public static string? GetString(this JsonObject value, string property) =>
        value[property] is JsonValue node && node.TryGetValue<string>(out var text)
            ? text
            : null;

    public static long? GetLong(this JsonObject value, string property) =>
        value[property] is JsonValue node && node.TryGetValue<long>(out var number)
            ? number
            : null;

    public static int? GetInt(this JsonObject value, string property) =>
        value[property] is JsonValue node && node.TryGetValue<int>(out var number)
            ? number
            : null;
}

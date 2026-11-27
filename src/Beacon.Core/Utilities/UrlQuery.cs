using System.Globalization;

namespace Beacon.Core.Utilities;

/// <summary>统一的查询字符串构造：负责转义与拼接。</summary>
public sealed class UrlQuery
{
    private readonly List<string> _parts = new();

    public UrlQuery Add(string key, int value)
    {
        _parts.Add(key + "=" + value.ToString(CultureInfo.InvariantCulture));
        return this;
    }

    public UrlQuery Add(string key, string? value)
    {
        if (value is not null)
            _parts.Add(key + "=" + Uri.EscapeDataString(value));

        return this;
    }

    public UrlQuery AddIf(bool condition, string key, string? value) =>
        condition ? Add(key, value) : this;

    public string Apply(string path) =>
        _parts.Count == 0
            ? path
            : path + (path.Contains('?') ? "&" : "?") + string.Join("&", _parts);

    public override string ToString() => string.Join("&", _parts);
}

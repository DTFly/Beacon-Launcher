using System.Globalization;

namespace Beacon.Core.Updates;

/// <summary>
/// 启动器版本号。只接受 2 到 4 段数字，允许前缀 v。
/// 自动更新只处理正式版本，带 -preview 之类的后缀会被拒绝。
/// </summary>
public readonly record struct LauncherVersion(int Major, int Minor, int Build, int Revision)
    : IComparable<LauncherVersion>
{
    public static bool TryParse(string? text, out LauncherVersion version)
    {
        version = default;

        if (string.IsNullOrWhiteSpace(text))
            return false;

        var value = text.Trim();
        if (value.StartsWith('v') || value.StartsWith('V'))
            value = value[1..];

        var plus = value.IndexOf('+');
        if (plus >= 0)
            value = value[..plus];

        if (value.Length == 0 || value.Contains('-'))
            return false;

        var parts = value.Split('.');
        if (parts.Length is < 2 or > 4)
            return false;

        Span<int> numbers = stackalloc int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(
                    parts[i],
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var number) ||
                number < 0)
            {
                return false;
            }

            numbers[i] = number;
        }

        version = new LauncherVersion(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }

    public static LauncherVersion Parse(string? text) =>
        TryParse(text, out var version)
            ? version
            : throw new FormatException($"无效的启动器版本号：{text}");

    public int CompareTo(LauncherVersion other)
    {
        var result = Major.CompareTo(other.Major);
        if (result != 0)
            return result;

        result = Minor.CompareTo(other.Minor);
        if (result != 0)
            return result;

        result = Build.CompareTo(other.Build);
        return result != 0 ? result : Revision.CompareTo(other.Revision);
    }

    public static bool operator >(LauncherVersion left, LauncherVersion right) =>
        left.CompareTo(right) > 0;

    public static bool operator <(LauncherVersion left, LauncherVersion right) =>
        left.CompareTo(right) < 0;

    public static bool operator >=(LauncherVersion left, LauncherVersion right) =>
        left.CompareTo(right) >= 0;

    public static bool operator <=(LauncherVersion left, LauncherVersion right) =>
        left.CompareTo(right) <= 0;

    public override string ToString() =>
        Revision == 0
            ? $"{Major}.{Minor}.{Build}"
            : $"{Major}.{Minor}.{Build}.{Revision}";
}

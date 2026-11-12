namespace Beacon.Core.GameFolders;

internal static class PathKeys
{
    public static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("路径不能为空。", nameof(path));

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    public static string? TryNormalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            return Normalize(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return null;
        }
    }

    public static bool Equals(string left, string right)
    {
        var normalizedLeft = TryNormalize(left);
        var normalizedRight = TryNormalize(right);
        return normalizedLeft is not null &&
               normalizedRight is not null &&
               string.Equals(normalizedLeft, normalizedRight, StringComparison.OrdinalIgnoreCase);
    }
}

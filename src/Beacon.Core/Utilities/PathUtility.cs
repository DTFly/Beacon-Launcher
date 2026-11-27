using System.IO.Compression;

namespace Beacon.Core.Utilities;

/// <summary>文件路径和临时目录的通用处理。</summary>
public static class PathUtility
{
    public static string SanitizeFileName(
        string? value,
        string fallback,
        bool trimTrailingDots = false,
        int maxLength = 0)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = (value ?? string.Empty)
            .Trim()
            .Select(ch => invalid.Contains(ch) ? '_' : ch)
            .ToArray();
        var result = new string(chars);
        if (trimTrailingDots)
            result = result.TrimEnd('.');
        if (maxLength > 0 && result.Length > maxLength)
            result = result[..maxLength];
        return string.IsNullOrWhiteSpace(result) || result is "." or ".."
            ? fallback
            : result;
    }

    public static string SafeCacheName(string value) =>
        SanitizeFileName(value, "value");

    /// <summary>
    /// 把相对路径安全地组合到根目录下；包含 ..、绝对路径或超出根目录时返回 null。
    /// </summary>
    public static string? CombineUnder(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            return null;

        try
        {
            var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            var combined = Path.GetFullPath(
                Path.Combine(fullRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));

            return combined.StartsWith(
                fullRoot + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase)
                ? combined
                : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    public static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }

    public static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }

    public static bool IsZipArchive(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static string StripMavenExtension(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var at = value.IndexOf('@');
        return at >= 0 ? value[..at] : value;
    }
}

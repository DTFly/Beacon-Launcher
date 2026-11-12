using System.Security.Cryptography;

namespace Beacon.Core.Files;

public static class FileIntegrity
{
    public static bool Matches(string path, long? size, string? sha1)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return false;

            if (size is not null && info.Length != size.Value)
                return false;

            if (string.IsNullOrWhiteSpace(sha1))
                return true;

            using var stream = info.OpenRead();
            var actual = Convert.ToHexString(SHA1.HashData(stream));
            return actual.Equals(sha1, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static async Task<bool> MatchesAsync(
        string path,
        long? size,
        string? sha1,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return false;

            if (size is not null && info.Length != size.Value)
                return false;

            if (string.IsNullOrWhiteSpace(sha1))
                return true;

            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                useAsync: true);
            var hash = await SHA1.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
            return Convert.ToHexString(hash).Equals(sha1, StringComparison.OrdinalIgnoreCase);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static bool IsSha1(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 40)
            return false;

        foreach (var c in value)
        {
            if (!Uri.IsHexDigit(c))
                return false;
        }

        return true;
    }
}

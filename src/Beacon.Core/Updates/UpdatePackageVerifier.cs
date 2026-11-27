using System.Security.Cryptography;

namespace Beacon.Core.Updates;

/// <summary>更新包的完整性与大小校验。</summary>
public static class UpdatePackageVerifier
{
    public static async Task<bool> VerifyAsync(
        string path,
        long expectedSize,
        string expectedSha256,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            expectedSize <= 0 ||
            !UpdateManifestParser.IsSha256(expectedSha256))
        {
            return false;
        }

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != expectedSize)
                return false;

            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 128 * 1024,
                useAsync: true);

            var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
            var actual = Convert.ToHexString(hash);
            return actual.Equals(expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase);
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
}

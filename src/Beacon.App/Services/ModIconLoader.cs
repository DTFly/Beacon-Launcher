using System.Security.Cryptography;
using System.Text;
using Avalonia.Labs.AnimatedImage;
using Beacon.Core.Build;

namespace Beacon.App.Services;

/// <summary>
/// 下载并缓存 Mod 图标。GIF/动态 WebP 交给 Avalonia.Labs.AnimatedImage 解码播放。
/// </summary>
public sealed class ModIconLoader
{
    private const long MaxIconBytes = 8 * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly string _cacheDirectory;
    private readonly SemaphoreSlim _gate = new(6, 6);

    public ModIconLoader(HttpClient http, string cacheDirectory)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        _cacheDirectory = Path.GetFullPath(cacheDirectory);
        Directory.CreateDirectory(_cacheDirectory);
    }

    public async Task<IAnimatedBitmap?> LoadAsync(
        string? url,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUri(url, out var uri))
            return null;

        string path;
        try
        {
            path = await GetCachedPathAsync(uri, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }

        try
        {
            var stream = File.OpenRead(path);
            return IAnimatedBitmap.Load(stream, disposeStream: true);
        }
        catch
        {
            try
            {
                File.Delete(path);
            }
            catch
            {
            }

            return null;
        }
    }

    private async Task<string> GetCachedPathAsync(Uri uri, CancellationToken cancellationToken)
    {
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
        var extension = Path.GetExtension(uri.AbsolutePath);
        if (extension is not (".gif" or ".webp" or ".png" or ".jpg" or ".jpeg"))
            extension = ".img";

        var path = Path.Combine(_cacheDirectory, key + extension);
        if (File.Exists(path) && new FileInfo(path).Length > 0)
            return path;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length > 0)
                return path;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("User-Agent", BuildInfo.UserAgent);
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)response.StatusCode}");

            if (response.Content.Headers.ContentLength is > MaxIconBytes)
                throw new IOException("图标文件过大。");

            var temp = path + ".tmp";
            try
            {
                await using (var source = await response.Content
                                 .ReadAsStreamAsync(timeout.Token)
                                 .ConfigureAwait(false))
                await using (var destination = new FileStream(
                                 temp,
                                 FileMode.Create,
                                 FileAccess.Write,
                                 FileShare.None,
                                 81920,
                                 FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await source.CopyToAsync(destination, timeout.Token).ConfigureAwait(false);
                }

                if (new FileInfo(temp).Length > MaxIconBytes)
                    throw new IOException("图标文件过大。");

                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                try
                {
                    if (File.Exists(temp))
                        File.Delete(temp);
                }
                catch
                {
                }
            }

            return path;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool TryGetUri(string? url, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var parsed) ||
            !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        uri = parsed;
        return true;
    }
}

using System.Net.Http;
using System.Security.Cryptography;

namespace Beacon.Core.Updates;

public sealed record UpdateDownloadProgress(long BytesReceived, long TotalBytes)
{
    public double Fraction => TotalBytes <= 0
        ? 0
        : Math.Clamp((double)BytesReceived / TotalBytes, 0, 1);
}

/// <summary>
/// 下载完整更新包。按清单中的地址顺序尝试，下载完成后核对大小与 SHA-256，
/// 任一步失败都会删除临时文件，不会留下半成品。
/// </summary>
public sealed class UpdateDownloader
{
    private const int BufferSize = 128 * 1024;
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;

    public UpdateDownloader(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<string> DownloadAsync(
        UpdateAsset asset,
        string destinationPath,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        if (await UpdatePackageVerifier
                .VerifyAsync(destinationPath, asset.Size, asset.Sha256, cancellationToken)
                .ConfigureAwait(false))
        {
            return destinationPath;
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var errors = new List<string>();

        foreach (var uri in asset.Urls)
        {
            var tempPath = destinationPath + ".part";
            TryDelete(tempPath);

            try
            {
                await DownloadOneAsync(uri, tempPath, asset, progress, cancellationToken)
                    .ConfigureAwait(false);

                File.Move(tempPath, destinationPath, overwrite: true);
                return destinationPath;
            }
            catch (OperationCanceledException)
            {
                TryDelete(tempPath);
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or
                                           UnauthorizedAccessException or UpdateException or
                                           TaskCanceledException)
            {
                TryDelete(tempPath);
                errors.Add($"{uri.Host}: {ex.Message}");
            }
        }

        var detail = errors.Count == 0
            ? "没有可用的下载地址。"
            : string.Join(Environment.NewLine, errors.TakeLast(4));
        throw new UpdateException($"更新包下载失败。{Environment.NewLine}{detail}");
    }

    private async Task DownloadOneAsync(
        Uri uri,
        string tempPath,
        UpdateAsset asset,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        idle.CancelAfter(IdleTimeout);

        try
        {
            using var response = await _http.GetAsync(
                    uri,
                    HttpCompletionOption.ResponseHeadersRead,
                    idle.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                throw new UpdateException($"更新包请求返回 HTTP {(int)response.StatusCode}。");

            var total = response.Content.Headers.ContentLength ?? asset.Size;
            await using var input = await response.Content
                .ReadAsStreamAsync(idle.Token)
                .ConfigureAwait(false);
            await using var output = new FileStream(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[BufferSize];
            long received = 0;
            progress?.Report(new UpdateDownloadProgress(0, total));

            int read;
            while ((read = await input.ReadAsync(buffer, idle.Token).ConfigureAwait(false)) > 0)
            {
                idle.CancelAfter(IdleTimeout);
                received += read;

                if (received > asset.Size)
                    throw new UpdateException("更新包大小与清单不一致。");

                hash.AppendData(buffer, 0, read);
                await output
                    .WriteAsync(buffer.AsMemory(0, read), idle.Token)
                    .ConfigureAwait(false);
                progress?.Report(new UpdateDownloadProgress(received, total));
            }

            await output.FlushAsync(idle.Token).ConfigureAwait(false);

            if (received != asset.Size)
                throw new UpdateException("更新包大小与清单不一致。");

            var actual = Convert.ToHexString(hash.GetHashAndReset());
            if (!actual.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException("更新包 SHA-256 校验失败。");

            progress?.Report(new UpdateDownloadProgress(received, total));
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UpdateException("更新包下载超时。", ex);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 临时文件清理失败不应覆盖真正的下载错误。
        }
    }
}

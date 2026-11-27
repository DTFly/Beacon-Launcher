using System.Net;
using System.Net.Http;

namespace Beacon.Core.Updates;

public enum UpdateCheckStatus
{
    UpToDate,
    Available,
    NoCompatibleAsset,
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    LauncherVersion CurrentVersion,
    LauncherVersion LatestVersion,
    string? Notes,
    UpdateAsset? Asset)
{
    public bool IsUpdateAvailable => Status == UpdateCheckStatus.Available;
}

/// <summary>
/// 拉取并验证更新清单。顺序固定为：取清单 → 取分离签名 → 验证原始字节 → 解析 → 比较版本。
/// 未通过签名校验的内容不会被反序列化。
/// </summary>
public sealed class UpdateService
{
    public const string CurrentRuntimeId = "win-x64";

    private const int MaxManifestBytes = 512 * 1024;
    private const int MaxSignatureBytes = 16 * 1024;

    private readonly HttpClient _http;
    private readonly Uri _manifestUri;
    private readonly string _publicKeyBase64;
    private readonly string _currentVersion;
    private readonly TimeSpan _requestTimeout;

    public UpdateService(
        HttpClient http,
        Uri manifestUri,
        string publicKeyBase64,
        string currentVersion,
        TimeSpan? requestTimeout = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _manifestUri = manifestUri ?? throw new ArgumentNullException(nameof(manifestUri));
        _publicKeyBase64 = publicKeyBase64 ??
            throw new ArgumentNullException(nameof(publicKeyBase64));
        _currentVersion = currentVersion ??
            throw new ArgumentNullException(nameof(currentVersion));
        _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(30);
    }

    public async Task<UpdateCheckResult> CheckAsync(
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_requestTimeout);

        try
        {
            var manifestBytes = await GetBytesAsync(
                    _manifestUri,
                    MaxManifestBytes,
                    timeout.Token)
                .ConfigureAwait(false);
            var signatureBytes = await GetBytesAsync(
                    GetSignatureUri(_manifestUri),
                    MaxSignatureBytes,
                    timeout.Token)
                .ConfigureAwait(false);

            if (!UpdateSignatureVerifier.Verify(manifestBytes, signatureBytes, _publicKeyBase64))
                throw new UpdateException("更新清单签名校验失败。");

            var release = UpdateManifestParser.Parse(manifestBytes);
            var current = LauncherVersion.Parse(_currentVersion);
            var asset = UpdateManifestParser.SelectAsset(release, CurrentRuntimeId);

            if (release.Version.CompareTo(current) <= 0)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.UpToDate,
                    current,
                    release.Version,
                    release.Notes,
                    null);
            }

            if (asset is null)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.NoCompatibleAsset,
                    current,
                    release.Version,
                    release.Notes,
                    null);
            }

            return new UpdateCheckResult(
                UpdateCheckStatus.Available,
                current,
                release.Version,
                release.Notes,
                asset);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UpdateException("检查更新超时。", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateException($"无法连接更新服务器：{ex.Message}", ex);
        }
    }

    internal static Uri GetSignatureUri(Uri manifestUri)
    {
        var builder = new UriBuilder(manifestUri);
        builder.Path += ".sig";
        return builder.Uri;
    }

    private async Task<byte[]> GetBytesAsync(
        Uri uri,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(
                uri,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.NonAuthoritativeInformation))
            throw new UpdateException($"更新服务器返回 HTTP {(int)response.StatusCode}。");

        var contentLength = response.Content.Headers.ContentLength;
        if (contentLength is > 0 && contentLength > maxBytes)
            throw new UpdateException("更新服务器返回的内容过大。");

        await using var stream = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);

        using var buffer = new MemoryStream(
            contentLength is > 0 and <= int.MaxValue ? (int)contentLength.Value : 0);
        var chunk = new byte[16 * 1024];
        var total = 0;
        int read;

        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBytes)
                throw new UpdateException("更新服务器返回的内容过大。");

            buffer.Write(chunk, 0, read);
        }

        if (total == 0)
            throw new UpdateException("更新服务器返回了空内容。");

        return buffer.ToArray();
    }
}

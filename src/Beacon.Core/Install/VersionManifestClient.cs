using Beacon.Core.Files;

namespace Beacon.Core.Install;

public sealed class VersionManifestClient
{
    public const string ManifestUrl =
        "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(400);

    private readonly HttpClient _httpClient;
    private readonly TimeSpan _timeout;

    public VersionManifestClient(HttpClient httpClient, TimeSpan? timeout = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _timeout = timeout ?? DefaultTimeout;
    }

    public async Task<VersionManifest> GetAsync(
        MirrorMode mirror,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();

        foreach (var candidate in MirrorResolver.GetCandidates(ManifestUrl, mirror))
        {
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(_timeout);

                    using var response = await _httpClient
                        .GetAsync(candidate, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                        .ConfigureAwait(false);

                    if (!response.IsSuccessStatusCode)
                    {
                        var status = (int)response.StatusCode;
                        errors.Add($"{candidate.Host}: HTTP {status}");

                        if (status is >= 500 or 408 or 429)
                        {
                            if (attempt < 2)
                                await DelayAsync(attempt, cancellationToken).ConfigureAwait(false);
                            continue;
                        }

                        break;
                    }

                    var json = await response.Content
                        .ReadAsStringAsync(timeout.Token)
                        .ConfigureAwait(false);
                    return VersionManifest.Parse(json);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    errors.Add($"{candidate.Host}: 请求超时");
                    if (attempt < 2)
                        await DelayAsync(attempt, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException ex)
                {
                    errors.Add($"{candidate.Host}: {ex.Message}");
                    if (attempt < 2)
                        await DelayAsync(attempt, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException ex)
                {
                    errors.Add($"{candidate.Host}: {ex.Message}");
                    if (attempt < 2)
                        await DelayAsync(attempt, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        var detail = errors.Count == 0
            ? "没有可用的下载地址。"
            : string.Join(Environment.NewLine, errors.TakeLast(6));

        throw new InstallException(
            $"无法获取 Minecraft 版本清单。{Environment.NewLine}{detail}");
    }

    private static Task DelayAsync(int attempt, CancellationToken cancellationToken) =>
        Task.Delay(RetryDelay * attempt, cancellationToken);
}

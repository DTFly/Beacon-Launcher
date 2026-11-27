using System.Text;
using Avalonia.Labs.AnimatedImage;
using Avalonia.Media.Imaging;
using Beacon.Core.Utilities;
using SkiaSharp;

namespace Beacon.App.Services.Icons;

/// <summary>
/// 下载并缓存资源图标（模组、整合包、资源包、光影、数据包、地图）。
/// 静态图直接解码；动图先降采样并限制帧数，
/// 避免列表里的每个条目都解码整段原尺寸动图。
/// </summary>
public sealed class ContentIconLoader
{
    private const long MaxIconBytes = 8 * 1024 * 1024;
    private const long AnimatedByteBudget = 3 * 1024 * 1024;
    private const int AnimatedMinFrames = 24;

    private readonly HttpClient _http;
    private readonly string _cacheDirectory;
    private readonly SemaphoreSlim _gate = new(6, 6);

    public ContentIconLoader(HttpClient http, string cacheDirectory)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        _cacheDirectory = Path.GetFullPath(cacheDirectory);
        Directory.CreateDirectory(_cacheDirectory);
    }

    /// <summary>
    /// 加载静态缩略图（动图只取第一帧）。列表/详情用静态图可避免解码整段动图。
    /// </summary>
    public async Task<Bitmap?> LoadStaticAsync(
        string? url,
        int decodeWidth,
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
            using var stream = File.OpenRead(path);
            return Bitmap.DecodeToWidth(
                stream,
                decodeWidth,
                BitmapInterpolationMode.HighQuality);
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

    /// <summary>
    /// 加载动图缩略图：按帧数自适应选择尺寸和保留帧数，
    /// 并把被跳过帧的时长合并到相邻保留帧，保持循环时长基本不变。
    /// </summary>
    public async Task<IAnimatedBitmap?> LoadAnimatedThumbnailAsync(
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
            return await Task.Run(
                    () => DecodeAnimatedThumbnail(path, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static IAnimatedBitmap? DecodeAnimatedThumbnail(
        string path,
        CancellationToken cancellationToken)
    {
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream);
        if (codec is null || codec.FrameCount <= 1)
            return null;

        var frameCount = codec.FrameCount;
        var frameInfo = codec.FrameInfo;

        // 帧数少时保留 96px；帧数多时缩小单帧，给帧数腾出内存预算。
        var frameSize = frameCount switch
        {
            <= 32 => 96,
            <= 80 => 80,
            _ => 64,
        };
        var maxFrames = (int)Math.Min(
            frameCount,
            Math.Max(
                AnimatedMinFrames,
                AnimatedByteBudget / (frameSize * frameSize * 4L)));
        var indices = SelectFrameIndices(frameCount, maxFrames);
        var info = new SKImageInfo(
            codec.Info.Width,
            codec.Info.Height,
            SKColorType.Bgra8888,
            SKAlphaType.Premul);

        var frames = new List<Bitmap>(indices.Count);
        var delays = new List<int>(indices.Count);

        try
        {
            for (var k = 0; k < indices.Count; k++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var index = indices[k];
                var end = k + 1 < indices.Count ? indices[k + 1] : frameCount;
                var delay = 0;
                for (var i = index; i < end; i++)
                    delay += FrameDuration(frameInfo, i);

                using var source = new SKBitmap(info);
                var result = codec.GetPixels(
                    info,
                    source.GetPixels(),
                    new SKCodecOptions(index));
                if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                    continue;

                var frame = CreateScaledFrame(source, frameSize);
                if (frame is null)
                    continue;

                frames.Add(frame);
                delays.Add(Math.Clamp(delay, 30, 2000));
            }
        }
        catch
        {
            foreach (var frame in frames)
                frame.Dispose();
            throw;
        }

        if (frames.Count < 2)
        {
            foreach (var frame in frames)
                frame.Dispose();
            return null;
        }

        return IAnimatedBitmap.Load(frames, delays);
    }

    private static List<int> SelectFrameIndices(int frameCount, int maxFrames)
    {
        if (frameCount <= maxFrames)
            return Enumerable.Range(0, frameCount).ToList();

        var result = new List<int>(maxFrames);
        for (var k = 0; k < maxFrames; k++)
        {
            result.Add((int)((long)k * (frameCount - 1) / (maxFrames - 1)));
        }

        result[0] = 0;
        result[^1] = frameCount - 1;
        return result.Distinct().ToList();
    }

    private static int FrameDuration(SKCodecFrameInfo[] frameInfo, int index)
    {
        var duration = index < frameInfo.Length ? frameInfo[index].Duration : 0;
        return duration > 0 ? duration : 100;
    }

    private static Bitmap? CreateScaledFrame(SKBitmap source, int size)
    {
        if (source.Width <= 0 || source.Height <= 0)
            return null;

        var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var target = new SKBitmap(info);
        using (var canvas = new SKCanvas(target))
        {
            canvas.Clear(SKColors.Transparent);
            var scale = Math.Min(
                (float)size / source.Width,
                (float)size / source.Height);
            var width = source.Width * scale;
            var height = source.Height * scale;
            var destination = new SKRect(
                (size - width) / 2,
                (size - height) / 2,
                (size + width) / 2,
                (size + height) / 2);

            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(
                image,
                destination,
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }

        using var targetImage = SKImage.FromBitmap(target);
        using var data = targetImage.Encode(SKEncodedImageFormat.Png, 100);
        if (data is null)
            return null;

        using var png = data.AsStream();
        return new Bitmap(png);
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
        var key = Hashing.Sha1Hex(uri.AbsoluteUri);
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
            HttpClients.ApplyUserAgent(request);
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
